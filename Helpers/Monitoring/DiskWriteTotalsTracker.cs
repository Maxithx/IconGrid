using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace IconGrid.Helpers.Monitoring;

internal readonly record struct DiskWriteTotal(
    string ProcessName,
    long TotalBytes,
    long SessionBytes,
    double PeakBytesPerSec,
    DateTime LastSeenUtc);

/// <summary>
/// Accumulates per-program bytes-written over time by diffing the cumulative
/// <c>GetProcessIoCounters</c> value between polls. Totals are persisted to
/// <c>%APPDATA%\IconGrid\disk-write-totals.json</c> so they survive restarts and keep
/// including programs that have since been closed.
///
/// Writes are only observed while IconGrid is running (the counters cannot be read while
/// IconGrid is closed), so the totals are "observed writes while IconGrid was running".
/// The JSON is flushed sparingly (every ~30 s and on stop) so the tracker itself does not
/// hammer the disk.
/// </summary>
internal sealed class DiskWriteTotalsTracker
{
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(30);

    private sealed class Entry
    {
        public long TotalBytes;
        public long SessionBytes;
        public double PeakBytesPerSec;
        public DateTime LastSeenUtc;
    }

    private sealed class PersistedEntry
    {
        public long TotalBytes { get; set; }
        public DateTime LastSeenUtc { get; set; }
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, long> _lastWriteByPid = new();
    private readonly string _filePath;

    private DateTime _lastFlushUtc = DateTime.MinValue;
    private DateTime _lastUpdateUtc = DateTime.MinValue;
    private bool _dirty;

    public DiskWriteTotalsTracker()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IconGrid");
        Directory.CreateDirectory(directory);
        _filePath = Path.Combine(directory, "disk-write-totals.json");
        Load();
    }

    /// <summary>
    /// Records the latest cumulative counters and returns every known program (including ones
    /// from earlier sessions) with its accumulated totals.
    /// </summary>
    public IReadOnlyList<DiskWriteTotal> Update(
        IReadOnlyList<ProcessWriteCounter> counters, Func<int, string> nameOf)
    {
        var now = DateTime.UtcNow;
        var elapsedSeconds = _lastUpdateUtc == DateTime.MinValue ? 0d : (now - _lastUpdateUtc).TotalSeconds;
        _lastUpdateUtc = now;

        var seen = new HashSet<int>(counters.Count);
        foreach (var counter in counters)
        {
            seen.Add(counter.Pid);
            if (counter.WriteBytes < 0)
            {
                continue;
            }

            long delta = 0;
            if (_lastWriteByPid.TryGetValue(counter.Pid, out var previous))
            {
                // A decrease means the PID was reused by a new process: reset the baseline
                // rather than miscounting the difference.
                if (counter.WriteBytes >= previous)
                {
                    delta = counter.WriteBytes - previous;
                }
            }

            _lastWriteByPid[counter.Pid] = counter.WriteBytes;

            if (delta <= 0)
            {
                continue;
            }

            var name = nameOf(counter.Pid);
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (!_entries.TryGetValue(name, out var entry))
            {
                entry = new Entry();
                _entries[name] = entry;
            }

            entry.TotalBytes += delta;
            entry.SessionBytes += delta;
            if (elapsedSeconds > 0.05)
            {
                var rate = delta / elapsedSeconds;
                if (rate > entry.PeakBytesPerSec)
                {
                    entry.PeakBytesPerSec = rate;
                }
            }

            entry.LastSeenUtc = DateTime.UtcNow;
            _dirty = true;
        }

        PruneDeadPids(seen);
        FlushIfDue();
        return Snapshot();
    }

    private void PruneDeadPids(HashSet<int> seen)
    {
        if (_lastWriteByPid.Count <= seen.Count)
        {
            return;
        }

        var dead = new List<int>();
        foreach (var pid in _lastWriteByPid.Keys)
        {
            if (!seen.Contains(pid))
            {
                dead.Add(pid);
            }
        }

        foreach (var pid in dead)
        {
            _lastWriteByPid.Remove(pid);
        }
    }

    private IReadOnlyList<DiskWriteTotal> Snapshot()
    {
        var list = new List<DiskWriteTotal>(_entries.Count);
        foreach (var pair in _entries)
        {
            if (pair.Value.TotalBytes <= 0)
            {
                continue;
            }

            list.Add(new DiskWriteTotal(
                pair.Key, pair.Value.TotalBytes, pair.Value.SessionBytes,
                pair.Value.PeakBytesPerSec, pair.Value.LastSeenUtc));
        }

        return list;
    }

    private void FlushIfDue()
    {
        if (!_dirty || DateTime.UtcNow - _lastFlushUtc < FlushInterval)
        {
            return;
        }

        Flush();
    }

    public void Flush()
    {
        if (!_dirty)
        {
            return;
        }

        try
        {
            var model = new Dictionary<string, PersistedEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in _entries)
            {
                model[pair.Key] = new PersistedEntry
                {
                    TotalBytes = pair.Value.TotalBytes,
                    LastSeenUtc = pair.Value.LastSeenUtc
                };
            }

            File.WriteAllText(_filePath, JsonConvert.SerializeObject(model, Formatting.Indented));
            _dirty = false;
            _lastFlushUtc = DateTime.UtcNow;
        }
        catch
        {
            // Persistence is best-effort; a failure must never break monitoring.
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var model = JsonConvert.DeserializeObject<Dictionary<string, PersistedEntry>>(
                File.ReadAllText(_filePath));
            if (model == null)
            {
                return;
            }

            foreach (var pair in model)
            {
                if (pair.Value.TotalBytes <= 0)
                {
                    continue;
                }

                _entries[pair.Key] = new Entry
                {
                    TotalBytes = pair.Value.TotalBytes,
                    SessionBytes = 0,
                    LastSeenUtc = pair.Value.LastSeenUtc
                };
            }
        }
        catch
        {
            // Corrupt or unreadable file: start from an empty history.
        }
    }

    /// <summary>Clears both the in-memory and the persisted totals.</summary>
    public void Reset()
    {
        _entries.Clear();
        _lastWriteByPid.Clear();
        _dirty = false;
        try
        {
            if (File.Exists(_filePath))
            {
                File.Delete(_filePath);
            }
        }
        catch
        {
        }
    }
}

