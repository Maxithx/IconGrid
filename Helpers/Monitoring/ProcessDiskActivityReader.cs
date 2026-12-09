using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;

namespace IconGrid.Helpers.Monitoring;

internal readonly record struct ProcessDiskActivity(
    int Pid,
    string ProcessName,
    double ReadBytesPerSec,
    double WriteBytesPerSec);

/// <summary>
/// Reads per-process disk throughput from the WMI performance class
/// <c>Win32_PerfFormattedData_PerfProc_Process</c>.
///
/// This is the same language-independent, no-elevation approach already used for the
/// Hardware page (<see cref="IconGrid.Helpers.Hardware.Storage.DiskActivityReader"/>):
/// <see cref="System.Diagnostics.PerformanceCounter"/> names are localized on non-English
/// Windows, while the WMI performance classes are not. The formatted class returns ready
/// B/sec values (no manual delta maths) — the same numbers the Windows Resource Monitor shows.
/// </summary>
internal sealed class ProcessDiskActivityReader
{
    public IReadOnlyList<ProcessDiskActivity> Read()
    {
        var results = new List<ProcessDiskActivity>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, IDProcess, IOReadBytesPersec, IOWriteBytesPersec " +
                "FROM Win32_PerfFormattedData_PerfProc_Process");

            foreach (ManagementObject row in searcher.Get())
            {
                try
                {
                    var pid = (int)ReadDouble(row, "IDProcess");
                    if (pid <= 0)
                    {
                        continue;
                    }

                    // Instances of the same executable are reported as "name#1"; the PID is
                    // the real identity, so strip the duplicate suffix for display.
                    var name = row["Name"]?.ToString() ?? string.Empty;
                    if (name.Length == 0 || name is "_Total" or "Idle")
                    {
                        continue;
                    }

                    var hash = name.LastIndexOf('#');
                    if (hash > 0)
                    {
                        name = name[..hash];
                    }

                    var read = ReadDouble(row, "IOReadBytesPersec");
                    var write = ReadDouble(row, "IOWriteBytesPersec");

                    results.Add(new ProcessDiskActivity(pid, name, read, write));
                }
                catch
                {
                }
                finally
                {
                    row.Dispose();
                }
            }
        }
        catch
        {
            // WMI unavailable: return whatever was collected so far (usually nothing).
        }

        return results;
    }

    private static double ReadDouble(ManagementBaseObject row, string property)
    {
        try
        {
            var value = row[property];
            return value == null ? 0d : Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return 0d;
        }
    }
}
