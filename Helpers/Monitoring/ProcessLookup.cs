using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace IconGrid.Helpers.Monitoring;

/// <summary>
/// Resolves the friendly process name and executable path for a PID.
///
/// A PID can be recycled, so entries live in a small cache that is cleared once it
/// grows past a sane bound. All calls happen on the resource-monitor refresh thread.
/// </summary>
internal static class ProcessLookup
{
    private const int MaxCacheEntries = 512;

    private static readonly Dictionary<int, (string Name, string Path)> Cache = new();

    public static (string Name, string Path) Get(int pid)
    {
        if (pid <= 0)
        {
            return (string.Empty, string.Empty);
        }

        if (Cache.TryGetValue(pid, out var cached))
        {
            return cached;
        }

        string name = string.Empty;
        string path = string.Empty;
        try
        {
            using var process = Process.GetProcessById(pid);
            name = process.ProcessName;
            try
            {
                path = process.MainModule?.FileName ?? string.Empty;
            }
            catch
            {
                // Protected / elevated process: the path is simply not available.
            }
        }
        catch
        {
            // The process exited between the table read and this lookup.
        }

        if (Cache.Count >= MaxCacheEntries)
        {
            Cache.Clear();
        }

        var entry = (name, path);
        Cache[pid] = entry;
        return entry;
    }
}
