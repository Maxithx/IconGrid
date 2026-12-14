using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using IconGrid.Helpers.Common;
using IconGrid.Helpers.Logging;
using LibreHardwareMonitor.Hardware;

namespace IconGrid.Helpers.Diagnostics;

/// <summary>
/// Builds a sanitised support bundle for troubleshooting (and for sharing sensor data from another
/// machine). Nothing is uploaded: the user saves the ZIP themselves.
/// <para>
/// Deliberately excluded: disk serial numbers, Windows user names in paths, shortcut lists
/// (items.json), config.json. Only hardware names, sensor availability/values, the live monitor
/// snapshot and a sanitised tail of the trace log are included.
/// </para>
/// </summary>
public static class DiagnosticsExporter
{
    private const int TraceTailLines = 4000;
    private static readonly Regex UserPathPattern = new(@"(?i)([A-Za-z]:\\Users\\)([^\\\s""']+)", RegexOptions.Compiled);
    private static readonly Regex SerialFieldPattern = new("\"serial\"\\s*:\\s*\"[^\"]*\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string Export(string targetZipPath, string appDataDirectory)
    {
        var directory = Path.GetDirectoryName(targetZipPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (File.Exists(targetZipPath))
        {
            File.Delete(targetZipPath);
        }

        using var zip = ZipFile.Open(targetZipPath, ZipArchiveMode.Create);

        WriteEntry(zip, "README.txt", BuildReadme(appDataDirectory));
        WriteEntry(zip, "summary.txt", BuildSummary());
        WriteEntry(zip, "gpu-sensors.txt", BuildSensorDump());
        WriteEntry(zip, "snapshot.json", BuildSanitizedSnapshot(appDataDirectory));
        WriteEntry(zip, "trace-tail.log", BuildTraceTail());

        return targetZipPath;
    }

    private static string BuildReadme(string appDataDirectory) =>
        "IconGrid diagnostics bundle\r\n" +
        "===========================\r\n\r\n" +
        "Included:\r\n" +
        "  summary.txt     - IconGrid version, Windows version, CPU/GPU names and driver versions\r\n" +
        "  gpu-sensors.txt - GPU/CPU/motherboard nodes and the sensors LibreHardwareMonitor sees\r\n" +
        "  snapshot.json   - current monitor snapshot (serial numbers removed, user paths redacted)\r\n" +
        "  trace-tail.log  - last lines of trace.log (user names in paths redacted)\r\n\r\n" +
        "Not included (on purpose):\r\n" +
        "  items.json (shortcut list), config.json, disk serial numbers, update state\r\n\r\n" +
        $"Source folder: {appDataDirectory}\r\n";

    private static string BuildSummary()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"IconGrid version : {AppVersion.InformationalVersion}");
        sb.AppendLine($"OS               : {RuntimeInformation.OSDescription}");
        sb.AppendLine($"Architecture     : {RuntimeInformation.ProcessArchitecture}");
        sb.AppendLine($"Captured (UTC)   : {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine();
        sb.AppendLine("CPU / GPU (WMI):");
        AppendWmi(sb, "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor",
            row => $"  CPU: {row["Name"]}  cores={row["NumberOfCores"]} threads={row["NumberOfLogicalProcessors"]} max={row["MaxClockSpeed"]} MHz");
        AppendWmi(sb, "SELECT Name, DriverVersion, AdapterRAM FROM Win32_VideoController",
            row => $"  GPU: {row["Name"]}  driver={row["DriverVersion"]}  vram={row["AdapterRAM"]}");
        sb.AppendLine();

        var memory = ReadTotalMemoryBytes();
        if (memory > 0)
        {
            sb.AppendLine($"RAM (total)      : {memory / (1024.0 * 1024 * 1024):F1} GB");
        }

        return sb.ToString();
    }

    private static void AppendWmi(StringBuilder sb, string query, Func<System.Management.ManagementObject, string> format)
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(query);
            foreach (System.Management.ManagementObject row in searcher.Get())
            {
                sb.AppendLine(format(row));
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"  (WMI query failed: {ex.Message})");
        }
    }

    private static double ReadTotalMemoryBytes()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                "SELECT TotalPhysicalMemory FROM Win32_ComputerSystem");
            foreach (System.Management.ManagementObject row in searcher.Get())
            {
                return Convert.ToDouble(row["TotalPhysicalMemory"]);
            }
        }
        catch
        {
        }

        return 0;
    }

    /// <summary>
    /// Lists every hardware node and sensor name LibreHardwareMonitor sees. That is what tells us
    /// whether a machine exposes fan channels, voltage, etc. Sensor VALUES may be missing when this
    /// runs in the non-elevated UI process, but the names and the node list are what matters.
    /// </summary>
    private static string BuildSensorDump()
    {
        var sb = new StringBuilder();
        Computer? computer = null;
        try
        {
            computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsMotherboardEnabled = true
            };
            computer.Open();
            computer.Accept(new DumpVisitor());

            foreach (var hardware in computer.Hardware)
            {
                AppendHardware(sb, hardware, string.Empty);
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"Sensor dump failed: {ex.Message}");
        }
        finally
        {
            try { computer?.Close(); } catch { }
        }

        return sb.ToString();
    }

    private static void AppendHardware(StringBuilder sb, IHardware hardware, string indent)
    {
        sb.AppendLine($"{indent}{hardware.Name}  [{hardware.HardwareType}]  sensors={hardware.Sensors.Length}");
        foreach (var sensor in hardware.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Name))
        {
            var value = sensor.Value.HasValue ? sensor.Value.Value.ToString("0.###") : "null";
            sb.AppendLine($"{indent}   {sensor.SensorType,-12} {sensor.Name,-40} {value}");
        }

        foreach (var sub in hardware.SubHardware)
        {
            AppendHardware(sb, sub, indent + "   ");
        }
    }

    private static string BuildSanitizedSnapshot(string appDataDirectory)
    {
        var path = Path.Combine(appDataDirectory, "monitor-state.json");
        try
        {
            if (!File.Exists(path))
            {
                return "{\"error\":\"monitor-state.json not found\"}";
            }

            var json = File.ReadAllText(path);
            json = SerialFieldPattern.Replace(json, "\"serial\":\"\"");
            json = UserPathPattern.Replace(json, "$1<user>");
            return json;
        }
        catch (Exception ex)
        {
            return $"{{\"error\":\"{ex.Message.Replace("\"", "'")}\"}}";
        }
    }

    private static string BuildTraceTail()
    {
        try
        {
            var path = AppTrace.LogPath;
            if (!File.Exists(path))
            {
                return "(trace.log not found)";
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var lines = new Queue<string>(TraceTailLines + 1);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                lines.Enqueue(UserPathPattern.Replace(line, "$1<user>"));
                if (lines.Count > TraceTailLines)
                {
                    lines.Dequeue();
                }
            }

            return string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            return $"(trace tail failed: {ex.Message})";
        }
    }

    private static void WriteEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    private sealed class DumpVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);

        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (var sub in hardware.SubHardware)
            {
                sub.Accept(this);
            }
        }

        public void VisitSensor(ISensor sensor)
        {
        }

        public void VisitParameter(IParameter parameter)
        {
        }
    }
}

