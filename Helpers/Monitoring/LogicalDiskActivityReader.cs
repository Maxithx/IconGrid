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
/// Reads per-volume throughput, busy-time and queue length — the per-drive (C:, D:, …)
/// equivalent of the queue graphs on the right side of the Windows Resource Monitor.
///
/// It deliberately uses the RAW performance class (<c>Win32_PerfRawData_PerfDisk_LogicalDisk</c>)
/// and computes the rates from two samples. The *formatted* class returns 0 for
/// <c>DiskReadBytesPerSec</c>/<c>DiskWriteBytesPerSec</c>/<c>PercentIdleTime</c> on this
/// machine (measured: every volume reported 0 B/s while the raw counters advanced by
/// ~100 KB/s), which made the whole panel show "0 B/s · 1 %". Raw + delta is also what the
/// per-process write tracker already does, and it needs no elevation.
/// </summary>
internal sealed class LogicalDiskActivityReader
{
    private sealed class Sample
    {
        public long Read;
        public long Write;
        public long BusyTime100Ns;
        public long Timestamp;
        public long Frequency;
    }

    private readonly Dictionary<string, Sample> _previous = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<LogicalDiskActivity> Read()
    {
        var results = new List<LogicalDiskActivity>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, DiskReadBytesPersec, DiskWriteBytesPersec, PercentDiskTime, " +
                "CurrentDiskQueueLength, Timestamp_PerfTime, Frequency_PerfTime " +
                "FROM Win32_PerfRawData_PerfDisk_LogicalDisk");

            foreach (ManagementObject row in searcher.Get())
            {
                try
                {
                    var name = row["Name"]?.ToString() ?? string.Empty;
                    if (string.IsNullOrEmpty(name) || name == "_Total" ||
                        name.StartsWith("HarddiskVolume", StringComparison.OrdinalIgnoreCase))
                    {
                        // Volume GUIDs duplicate the drive letters that are already listed.
                        continue;
                    }

                    var sample = new Sample
                    {
                        Read = ReadLong(row, "DiskReadBytesPersec"),
                        Write = ReadLong(row, "DiskWriteBytesPersec"),
                        BusyTime100Ns = ReadLong(row, "PercentDiskTime"),
                        Timestamp = ReadLong(row, "Timestamp_PerfTime"),
                        Frequency = ReadLong(row, "Frequency_PerfTime")
                    };

                    var queue = ReadDouble(row, "CurrentDiskQueueLength");

                    var hasPrevious = _previous.TryGetValue(name, out var previous);
                    _previous[name] = sample;

                    if (!hasPrevious || previous == null || sample.Frequency <= 0)
                    {
                        // First sighting of this volume: rates need two samples.
                        results.Add(new LogicalDiskActivity(name, 0d, 0d, 0d, queue));
                        continue;
                    }

                    var elapsedSeconds = (sample.Timestamp - previous.Timestamp) / (double)sample.Frequency;
                    if (elapsedSeconds <= 0.05)
                    {
                        results.Add(new LogicalDiskActivity(name, 0d, 0d, 0d, queue));
                        continue;
                    }

                    var read = Math.Max(0d, (sample.Read - previous.Read) / elapsedSeconds);
                    var write = Math.Max(0d, (sample.Write - previous.Write) / elapsedSeconds);

                    // PercentDiskTime raw is cumulative busy time in 100-ns units.
                    var busy100Ns = Math.Max(0L, sample.BusyTime100Ns - previous.BusyTime100Ns);
                    var activity = Math.Clamp(
                        busy100Ns / (elapsedSeconds * 10_000_000d) * 100d, 0d, 100d);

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

    private static long ReadLong(ManagementBaseObject row, string property)
    {
        try
        {
            var value = row[property];
            return value == null ? 0L : Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return 0L;
        }
    }
}
