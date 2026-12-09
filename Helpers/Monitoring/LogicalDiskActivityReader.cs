using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;

namespace IconGrid.Helpers.Monitoring;

internal readonly record struct LogicalDiskActivity(
    string Name,
    double ReadBytesPerSec,
    double WriteBytesPerSec,
    double ActivityPercent,
    double QueueLength);

/// <summary>
/// Reads per-volume I/O and queue length from the WMI performance class
/// <c>Win32_PerfFormattedData_PerfDisk_LogicalDisk</c> — the per-drive (C:, D:, …)
/// equivalent of the queue graphs on the right side of the Windows Resource Monitor.
/// Language-independent and does not require elevation.
/// </summary>
internal sealed class LogicalDiskActivityReader
{
    public IReadOnlyList<LogicalDiskActivity> Read()
    {
        var results = new List<LogicalDiskActivity>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, DiskReadBytesPerSec, DiskWriteBytesPerSec, " +
                "CurrentDiskQueueLength, PercentIdleTime " +
                "FROM Win32_PerfFormattedData_PerfDisk_LogicalDisk");

            foreach (ManagementObject row in searcher.Get())
            {
                try
                {
                    var name = row["Name"]?.ToString() ?? string.Empty;
                    if (string.IsNullOrEmpty(name) || name == "_Total")
                    {
                        continue;
                    }

                    var read = ReadDouble(row, "DiskReadBytesPerSec");
                    var write = ReadDouble(row, "DiskWriteBytesPerSec");
                    var idle = ReadDouble(row, "PercentIdleTime");
                    var queue = ReadDouble(row, "CurrentDiskQueueLength");
                    var activity = Math.Clamp(100d - idle, 0d, 100d);

                    results.Add(new LogicalDiskActivity(name, read, write, activity, queue));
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
            // WMI unavailable: return nothing rather than failing the whole refresh.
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
