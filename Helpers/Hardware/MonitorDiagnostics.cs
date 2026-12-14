using System;
using IconGrid.Helpers.Logging;

namespace IconGrid.Helpers.Hardware;

/// <summary>
/// Low-rate diagnostic trace for the monitor pipeline. Writes one line every 10 s while trace
/// logging is enabled, so a report like "the overlay shows the wrong GPU / the FPS counter
/// hangs" can be verified against the actual source values, and a stale snapshot is visible
/// from the snapshot timestamp. Off by default (AppTrace only writes with the marker file).
/// </summary>
public static class MonitorDiagnostics
{
    private static readonly object SyncRoot = new();
    private static DateTime _lastLogUtc = DateTime.MinValue;

    public static void MaybeLog(
        DateTime snapshotAtUtc,
        string gpuName,
        string gpuClock,
        string gpuTemp,
        string gpuHotspot,
        string gpuPower,
        string gpuUsage,
        string fps,
        bool inGame,
        int gpuDeviceCount,
        double cpuUsagePercent,
        double gpuUsagePercent)
    {
        lock (SyncRoot)
        {
            if (DateTime.UtcNow - _lastLogUtc < TimeSpan.FromSeconds(10))
            {
                return;
            }

            _lastLogUtc = DateTime.UtcNow;
        }

        var age = snapshotAtUtc == default
            ? "none"
            : $"{(DateTime.UtcNow - snapshotAtUtc).TotalSeconds:F1}s";

        AppTrace.Write(
            $"[Monitor] gpu={gpuName} devices={gpuDeviceCount} clock={gpuClock} temp={gpuTemp} " +
            $"hotspot={gpuHotspot} power={gpuPower} usage={gpuUsage} cpu%={cpuUsagePercent:F0} gpu%={gpuUsagePercent:F0} " +
            $"fps={fps} inGame={inGame} snapshotAge={age}");
    }
}
