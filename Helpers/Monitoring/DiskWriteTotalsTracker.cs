using System;
using System.Collections.Generic;

namespace IconGrid.Helpers.Monitoring;

internal readonly record struct DiskWriteTotal(
    string ProcessName,
    long TotalBytes,
    long SessionBytes,
    double PeakBytesPerSec,
    DateTime LastSeenUtc);

/// <summary>
/// Accumulates per-program bytes-written by diffing the cumulative
/// <c>GetProcessIoCounters</c> value between polls.
///
/// The numbers come from Windows itself: <see cref="ProcessIoReader"/> reads the documented
/// per-process cumulative counter (the same figure Task Manager and Process Explorer show as
/// "I/O writes"), so this leaderboard needs no history of its own. Everything is kept in
/// memory only — IconGrid deliberately writes no data file for this view. Totals therefore
/// cover the processes that are running (plus whatever exited while IconGrid was up), and
/// nothing survives a restart, because a private data file is exactly what the app should
/// not create just to show a ranking.
/// </summary>
internal sealed class DiskWriteTotalsTracker
{
    private sealed class Entry
    {
        public long CumulativeBytes;

        /// <summary>
        /// Value of <see cref="CumulativeBytes"/> at the last "reset history" click. The shown
        /// total is <c>CumulativeBytes - ResetOffset</c>, so the button can start the ranking
        /// over without losing the delta baseline (Windows' own lifetime counter cannot be reset,
        /// and clearing the PID baselines would make every program jump straight back to its
        /// full lifetime figure on the next tick).
        /// </summary>
        public long ResetOffset;

        public long SessionBytes;
        public double PeakBytesPerSec;
        public DateTime LastSeenUtc;

        public long VisibleBytes => Math.Max(0L, CumulativeBytes - ResetOffset);
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, long> _lastWriteByPid = new();
    private readonly Dictionary<int, string> _nameByPid = new();

    private DateTime _lastUpdateUtc = DateTime.MinValue;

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
            else
            {
                // First sighting of this PID: its whole Windows-lifetime counter is new
                // information, so the per-program total starts at the live counter value.
                delta = counter.WriteBytes;
            }

            _lastWriteByPid[counter.Pid] = counter.WriteBytes;

            if (delta <= 0)
            {
                continue;
            }

            var name = _nameByPid.TryGetValue(counter.Pid, out var cachedName)
                ? cachedName
                : nameOf(counter.Pid);
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            _nameByPid[counter.Pid] = name;

            if (!_entries.TryGetValue(name, out var entry))
            {
                entry = new Entry();
                _entries[name] = entry;
            }

            entry.CumulativeBytes += delta;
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
        }

        PruneDeadPids(seen);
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
            _nameByPid.Remove(pid);
        }
    }

    private IReadOnlyList<DiskWriteTotal> Snapshot()
    {
        var list = new List<DiskWriteTotal>(_entries.Count);
        foreach (var pair in _entries)
        {
            var visible = pair.Value.VisibleBytes;
            if (visible <= 0)
            {
                continue;
            }

            list.Add(new DiskWriteTotal(
                pair.Key, visible, pair.Value.SessionBytes,
                pair.Value.PeakBytesPerSec, pair.Value.LastSeenUtc));
        }

        return list;
    }

    /// <summary>
    /// Starts the ranking over: every program's shown total restarts at 0 and grows again from
    /// the next poll. The per-PID delta baselines are kept, so this also works with the Windows
    /// lifetime counter (which itself cannot be reset). Memory only — no file is written.
    /// </summary>
    public void Reset()
    {
        foreach (var entry in _entries.Values)
        {
            entry.ResetOffset = entry.CumulativeBytes;
            entry.SessionBytes = 0;
            entry.PeakBytesPerSec = 0;
        }

        // A fresh rate baseline, so the first tick after the click does not compute a peak.
        _lastUpdateUtc = DateTime.MinValue;
    }
}

