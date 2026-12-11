using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Threading;
using IconGrid.Helpers;
using IconGrid.Helpers.Monitoring;
using IconGrid.Helpers.Settings;

namespace IconGrid.ViewModels.Settings;

/// <summary>One process row in the disk-activity table.</summary>
public sealed class DiskActivityRow : INotifyPropertyChanged
{
    private double _readBytesPerSec;
    private double _writeBytesPerSec;

    public DiskActivityRow(int pid, string processName, string path)
    {
        Pid = pid;
        ProcessName = processName;
        Path = path;
    }

    public int Pid { get; }
    public string ProcessName { get; private set; }
    public string Path { get; private set; }

    /// <summary>
    /// Text for the second column: the PID in per-process mode, or "N processes" when the
    /// rows are grouped per program (one program can own dozens of PIDs).
    /// </summary>
    public string MetaText { get; private set; } = string.Empty;

    public void UpdateMeta(string text)
    {
        if (MetaText == text)
        {
            return;
        }

        MetaText = text;
        Raise(nameof(MetaText));
    }

    /// <summary>Last time this process showed real disk activity (used to keep idle rows on screen briefly).</summary>
    public DateTime LastActiveUtc { get; set; }

    public double ReadBytesPerSec
    {
        get => _readBytesPerSec;
        set
        {
            if (Math.Abs(_readBytesPerSec - value) < 0.5) return;
            _readBytesPerSec = value;
            Raise(nameof(ReadBytesPerSec));
            Raise(nameof(ReadText));
            Raise(nameof(TotalBytesPerSec));
            Raise(nameof(TotalText));
        }
    }

    public double WriteBytesPerSec
    {
        get => _writeBytesPerSec;
        set
        {
            if (Math.Abs(_writeBytesPerSec - value) < 0.5) return;
            _writeBytesPerSec = value;
            Raise(nameof(WriteBytesPerSec));
            Raise(nameof(WriteText));
            Raise(nameof(TotalBytesPerSec));
            Raise(nameof(TotalText));
        }
    }

    public double TotalBytesPerSec => _readBytesPerSec + _writeBytesPerSec;
    public string ReadText => ResourceMonitorViewModel.FormatRate(_readBytesPerSec);
    public string WriteText => ResourceMonitorViewModel.FormatRate(_writeBytesPerSec);
    public string TotalText => ResourceMonitorViewModel.FormatRate(TotalBytesPerSec);

    public void UpdateIdentity(string processName, string path)
    {
        if (ProcessName != processName)
        {
            ProcessName = processName;
            Raise(nameof(ProcessName));
        }

        if (Path != path)
        {
            Path = path;
            Raise(nameof(Path));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One volume row in the disk queue / throughput table.</summary>
public sealed class LogicalDiskRow : INotifyPropertyChanged
{
    private double _readBytesPerSec;
    private double _writeBytesPerSec;
    private double _activityPercent;
    private double _queueLength;

    public LogicalDiskRow(string name) => Name = name;

    public string Name { get; }

    public double ReadBytesPerSec
    {
        get => _readBytesPerSec;
        set
        {
            if (Math.Abs(_readBytesPerSec - value) < 0.5) return;
            _readBytesPerSec = value;
            Raise(nameof(ReadBytesPerSec));
            Raise(nameof(ReadText));
        }
    }

    public double WriteBytesPerSec
    {
        get => _writeBytesPerSec;
        set
        {
            if (Math.Abs(_writeBytesPerSec - value) < 0.5) return;
            _writeBytesPerSec = value;
            Raise(nameof(WriteBytesPerSec));
            Raise(nameof(WriteText));
        }
    }

    public double ActivityPercent
    {
        get => _activityPercent;
        set
        {
            if (Math.Abs(_activityPercent - value) < 0.1) return;
            _activityPercent = value;
            Raise(nameof(ActivityPercent));
            Raise(nameof(ActivityText));
        }
    }

    public double QueueLength
    {
        get => _queueLength;
        set
        {
            if (Math.Abs(_queueLength - value) < 0.05) return;
            _queueLength = value;
            Raise(nameof(QueueLength));
            Raise(nameof(QueueText));
        }
    }

    public string ReadText => ResourceMonitorViewModel.FormatRate(_readBytesPerSec);
    public string WriteText => ResourceMonitorViewModel.FormatRate(_writeBytesPerSec);
    public string ActivityText => $"{_activityPercent:0} %";
    public string QueueText => _queueLength.ToString("0.0");

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Aggregated network activity for one process (connection counts).</summary>
public sealed class NetworkProcessRow : INotifyPropertyChanged
{
    private int _connectionCount;
    private int _remoteCount;

    public NetworkProcessRow(int pid, string processName)
    {
        Pid = pid;
        ProcessName = processName;
    }

    public int Pid { get; }
    public string ProcessName { get; private set; }

    public int ConnectionCount
    {
        get => _connectionCount;
        set
        {
            if (_connectionCount == value) return;
            _connectionCount = value;
            Raise(nameof(ConnectionCount));
        }
    }

    public int RemoteCount
    {
        get => _remoteCount;
        set
        {
            if (_remoteCount == value) return;
            _remoteCount = value;
            Raise(nameof(RemoteCount));
        }
    }

    /// <summary>Last time this process had active TCP connections (used to keep idle rows briefly).</summary>
    public DateTime LastActiveUtc { get; set; }

    public void UpdateName(string processName)
    {
        if (ProcessName != processName)
        {
            ProcessName = processName;
            Raise(nameof(ProcessName));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}


/// <summary>One active TCP connection in the connections table.</summary>
public sealed class TcpConnectionRow
{
    public TcpConnectionRow(int pid, string processName, string localAddress, int localPort,
        string remoteAddress, int remotePort, string state)
    {
        Pid = pid;
        ProcessName = processName;
        LocalAddress = localAddress;
        LocalPort = localPort.ToString();
        RemoteAddress = remoteAddress;
        RemotePort = remotePort.ToString();
        State = state;
    }

    public int Pid { get; }
    public string ProcessName { get; }
    public string LocalAddress { get; }
    public string LocalPort { get; }
    public string RemoteAddress { get; }
    public string RemotePort { get; }
    public string State { get; }
}


/// <summary>One program row in the "writes the most over time" table.</summary>
public sealed class DiskWriteTotalRow : INotifyPropertyChanged
{
    private long _totalBytes;
    private long _sessionBytes;
    private double _peakBytesPerSec;
    private DateTime _lastSeenUtc;

    public DiskWriteTotalRow(string processName, long totalBytes, long sessionBytes,
        double peakBytesPerSec, DateTime lastSeenUtc)
    {
        ProcessName = processName;
        _totalBytes = totalBytes;
        _sessionBytes = sessionBytes;
        _peakBytesPerSec = peakBytesPerSec;
        _lastSeenUtc = lastSeenUtc;
    }

    public string ProcessName { get; }
    public long TotalBytes => _totalBytes;
    public string TotalText => ResourceMonitorViewModel.FormatBytes(_totalBytes);
    public string SessionText => ResourceMonitorViewModel.FormatBytes(_sessionBytes);
    public string PeakText => ResourceMonitorViewModel.FormatRate(_peakBytesPerSec);
    public string LastSeenText => _lastSeenUtc == default
        ? "-"
        : _lastSeenUtc.ToLocalTime().ToString("dd-MM HH:mm");

    public void Update(long totalBytes, long sessionBytes, double peakBytesPerSec, DateTime lastSeenUtc)
    {
        if (_totalBytes != totalBytes)
        {
            _totalBytes = totalBytes;
            Raise(nameof(TotalBytes));
            Raise(nameof(TotalText));
        }

        if (_sessionBytes != sessionBytes)
        {
            _sessionBytes = sessionBytes;
            Raise(nameof(SessionText));
        }

        if (Math.Abs(_peakBytesPerSec - peakBytesPerSec) > 1)
        {
            _peakBytesPerSec = peakBytesPerSec;
            Raise(nameof(PeakText));
        }

        if (_lastSeenUtc != lastSeenUtc)
        {
            _lastSeenUtc = lastSeenUtc;
            Raise(nameof(LastSeenText));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class ResourceMonitorViewModel : INotifyPropertyChanged
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(1500);

    /// <summary>How long an idle process row stays on screen after its last activity.</summary>
    private static readonly TimeSpan ActivityGrace = TimeSpan.FromSeconds(10);

    private readonly MainViewModel _main;
    private readonly ProcessDiskActivityReader _diskReader = new();
    private readonly LogicalDiskActivityReader _volumeReader = new();
    private readonly TcpConnectionReader _tcpReader = new();
    private readonly ProcessIoReader _ioReader = new();
    private readonly DiskWriteTotalsTracker _writeTotals = new();
    private readonly Dictionary<int, DiskActivityRow> _diskByPid = new();
    private readonly Dictionary<string, DiskActivityRow> _diskByName = new(StringComparer.OrdinalIgnoreCase);
    private bool _groupDiskByProgram = true;
    private readonly Dictionary<string, LogicalDiskRow> _volumeByName = new();
    private readonly Dictionary<int, NetworkProcessRow> _networkByPid = new();
    private readonly Dictionary<string, DiskWriteTotalRow> _writeRowsByName = new(StringComparer.OrdinalIgnoreCase);

    private DispatcherTimer? _timer;
    private bool _isRefreshing;
    private string _diskFilter = string.Empty;
    private string _networkFilter = string.Empty;
    private string _diskStatusText = string.Empty;
    private string _networkStatusText = string.Empty;
    private bool _isDiskTabSelected = true;
    private bool _isNetworkTabSelected;

    public ResourceMonitorViewModel(MainViewModel mainViewModel)
    {
        _main = mainViewModel;

        // No live sorting by rate: rows keep a stable (first-seen) order so the table does not
        // jump around every tick, like the Windows Resource Monitor.
        DiskView = CollectionViewSource.GetDefaultView(DiskProcesses);
        DiskView.Filter = item => MatchesDisk((DiskActivityRow)item);

        NetworkView = CollectionViewSource.GetDefaultView(NetworkProcesses);
        NetworkView.Filter = item => MatchesNetwork((NetworkProcessRow)item);

        ConnectionsView = CollectionViewSource.GetDefaultView(Connections);
        ConnectionsView.Filter = item => MatchesConnection((TcpConnectionRow)item);

        WriteTotalsView = CollectionViewSource.GetDefaultView(WriteTotals);
        WriteTotalsView.Filter = item => MatchesWriteTotal((DiskWriteTotalRow)item);
        WriteTotalsView.SortDescriptions.Add(
            new SortDescription(nameof(DiskWriteTotalRow.TotalBytes), ListSortDirection.Descending));
        EnableLiveSort(WriteTotalsView, nameof(DiskWriteTotalRow.TotalBytes));

        RefreshCommand = new RelayCommand(_ => _ = RefreshAsync());
        SelectDiskTabCommand = new RelayCommand(_ => SelectTab(true));
        SelectNetworkTabCommand = new RelayCommand(_ => SelectTab(false));
        ResetWriteTotalsCommand = new RelayCommand(_ => ResetWriteTotals());

        _main.PropertyChanged += MainViewModel_PropertyChanged;
    }

    public ObservableCollection<DiskActivityRow> DiskProcesses { get; } = new();
    public ObservableCollection<LogicalDiskRow> Volumes { get; } = new();
    public ObservableCollection<NetworkProcessRow> NetworkProcesses { get; } = new();
    public ObservableCollection<TcpConnectionRow> Connections { get; } = new();
    public ObservableCollection<DiskWriteTotalRow> WriteTotals { get; } = new();

    public ICollectionView DiskView { get; }
    public ICollectionView NetworkView { get; }
    public ICollectionView ConnectionsView { get; }
    public ICollectionView WriteTotalsView { get; }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand SelectDiskTabCommand { get; }
    public RelayCommand SelectNetworkTabCommand { get; }
    public RelayCommand ResetWriteTotalsCommand { get; }

    /// <summary>Starts the refresh loop; called by the page while it is visible.</summary>
    public void Start()
    {
        if (_timer != null)
        {
            return;
        }

        _timer = new DispatcherTimer { Interval = RefreshInterval };
        _timer.Tick += OnTimerTick;
        _timer.Start();
        _ = RefreshAsync();
    }

    /// <summary>Stops the refresh loop once the page is no longer shown.</summary>
    public void Stop()
    {
        if (_timer == null)
        {
            return;
        }

        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        _timer = null;
    }

    private async void OnTimerTick(object? sender, EventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (_isRefreshing)
        {
            return;
        }

        _isRefreshing = true;
        try
        {
            // WMI and the IP Helper call block; run them off the UI thread and update the
            // observable collections back on the dispatcher.
            var diskSnapshot = await Task.Run(() => _diskReader.Read());
            var volumeSnapshot = await Task.Run(() => _volumeReader.Read());
            var connectionSnapshot = await Task.Run(() => _tcpReader.Read());
            var ioSnapshot = await Task.Run(() => _ioReader.Read());

            ApplyDisk(diskSnapshot);
            ApplyVolumes(volumeSnapshot);
            ApplyNetwork(connectionSnapshot);
            ApplyWriteTotals(ioSnapshot);
            UpdateStatus();
        }
        catch
        {
            // A single bad tick must never crash the page; the next tick retries.
        }
        finally
        {
            _isRefreshing = false;
        }
    }


    private void ApplyDisk(IReadOnlyList<ProcessDiskActivity> snapshot)
    {
        if (_groupDiskByProgram)
        {
            ApplyDiskGrouped(snapshot);
            return;
        }

        var now = DateTime.UtcNow;
        var seen = new HashSet<int>(snapshot.Count);
        foreach (var item in snapshot)
        {
            seen.Add(item.Pid);
            var active = item.ReadBytesPerSec > 0 || item.WriteBytesPerSec > 0;
            if (_diskByPid.TryGetValue(item.Pid, out var row))
            {
                var lookup = ProcessLookup.Get(item.Pid);
                row.UpdateIdentity(item.ProcessName, lookup.Path);
                row.ReadBytesPerSec = item.ReadBytesPerSec;
                row.WriteBytesPerSec = item.WriteBytesPerSec;
                if (active)
                {
                    row.LastActiveUtc = now;
                }
            }
            else if (active)
            {
                var lookup = ProcessLookup.Get(item.Pid);
                row = new DiskActivityRow(item.Pid, item.ProcessName, lookup.Path)
                {
                    ReadBytesPerSec = item.ReadBytesPerSec,
                    WriteBytesPerSec = item.WriteBytesPerSec,
                    LastActiveUtc = now
                };
                row.UpdateMeta(item.Pid.ToString());
                _diskByPid[item.Pid] = row;
                DiskProcesses.Add(row);
            }
        }

        // Keep idle rows on screen for a short grace period (like the Resource Monitor), then
        // drop them. A PID missing from the snapshot has exited and is removed immediately.
        RemoveInactive(_diskByPid, DiskProcesses, seen, now, ActivityGrace, r => r.LastActiveUtc);
    }

    /// <summary>
    /// Groups the per-PID WMI rows per program name and sums their read/write rates.
    ///
    /// Chromium-based browsers, svchost, VS Code and web-view hosts run dozens of processes
    /// each (measured on this machine: 31x brave.exe, 88x svchost, 14x Code), so a per-PID
    /// list showed the same name ten times and buried the answer to "which program is
    /// hammering the disk". Turn <see cref="GroupDiskByProgram"/> off to see every PID again,
    /// like the Windows Resource Monitor.
    /// </summary>
    private void ApplyDiskGrouped(IReadOnlyList<ProcessDiskActivity> snapshot)
    {
        var now = DateTime.UtcNow;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var aggregate = new Dictionary<string, (double Read, double Write, int Active, int FirstActivePid)>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var item in snapshot)
        {
            if (string.IsNullOrWhiteSpace(item.ProcessName))
            {
                continue;
            }

            aggregate.TryGetValue(item.ProcessName, out var acc);
            var active = item.ReadBytesPerSec > 0 || item.WriteBytesPerSec > 0;
            acc.Read += item.ReadBytesPerSec;
            acc.Write += item.WriteBytesPerSec;
            if (active)
            {
                acc.Active++;
                if (acc.FirstActivePid == 0)
                {
                    acc.FirstActivePid = item.Pid;
                }
            }

            aggregate[item.ProcessName] = acc;
        }

        foreach (var pair in aggregate)
        {
            var entry = pair.Value;
            if (entry.Active == 0)
            {
                // Nothing happening in this program right now: let an existing row age out
                // through the grace period instead of creating a new one.
                continue;
            }

            seen.Add(pair.Key);
            var meta = string.Format(L("ResourceMonitorInstancesFormat"), entry.Active);

            if (_diskByName.TryGetValue(pair.Key, out var row))
            {
                row.ReadBytesPerSec = entry.Read;
                row.WriteBytesPerSec = entry.Write;
                row.UpdateMeta(meta);
                row.LastActiveUtc = now;
            }
            else
            {
                var lookup = ProcessLookup.Get(entry.FirstActivePid);
                row = new DiskActivityRow(0, pair.Key, lookup.Path)
                {
                    ReadBytesPerSec = entry.Read,
                    WriteBytesPerSec = entry.Write,
                    LastActiveUtc = now
                };
                row.UpdateMeta(meta);
                _diskByName[pair.Key] = row;
                DiskProcesses.Add(row);
            }
        }

        RemoveInactive(_diskByName, DiskProcesses, seen, now, ActivityGrace, r => r.LastActiveUtc);
    }

    /// <summary>
    /// True (default) aggregates the disk table per program name; false lists every PID, like
    /// the Windows Resource Monitor. Session-only on purpose: switching the view must not
    /// write config.json.
    /// </summary>
    public bool GroupDiskByProgram
    {
        get => _groupDiskByProgram;
        set
        {
            if (_groupDiskByProgram == value)
            {
                return;
            }

            _groupDiskByProgram = value;
            OnPropertyChanged(nameof(GroupDiskByProgram));

            // Rows are keyed differently per mode, so rebuild the table from scratch.
            _diskByPid.Clear();
            _diskByName.Clear();
            DiskProcesses.Clear();
            _ = RefreshAsync();
        }
    }

    private void ApplyVolumes(IReadOnlyList<LogicalDiskActivity> snapshot)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in snapshot)
        {
            seen.Add(item.Name);
            if (_volumeByName.TryGetValue(item.Name, out var row))
            {
                row.ReadBytesPerSec = item.ReadBytesPerSec;
                row.WriteBytesPerSec = item.WriteBytesPerSec;
                row.ActivityPercent = item.ActivityPercent;
                row.QueueLength = item.QueueLength;
            }
            else
            {
                row = new LogicalDiskRow(item.Name)
                {
                    ReadBytesPerSec = item.ReadBytesPerSec,
                    WriteBytesPerSec = item.WriteBytesPerSec,
                    ActivityPercent = item.ActivityPercent,
                    QueueLength = item.QueueLength
                };
                _volumeByName[item.Name] = row;
                Volumes.Add(row);
            }
        }

        RemoveMissingVolumes(seen);
    }

    private void ApplyNetwork(IReadOnlyList<TcpConnection> snapshot)
    {
        var now = DateTime.UtcNow;

        // Per-process summary: connection count + distinct remote hosts.
        var counts = new Dictionary<int, (int Total, HashSet<string> Remotes)>();
        foreach (var connection in snapshot)
        {
            if (connection.Pid <= 0)
            {
                continue;
            }

            if (!counts.TryGetValue(connection.Pid, out var entry))
            {
                entry = (0, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            }

            entry.Total++;
            if (connection.RemoteAddress is not ("0.0.0.0" or ""))
            {
                entry.Remotes.Add(connection.RemoteAddress);
            }

            counts[connection.Pid] = entry;
        }

        foreach (var pair in counts)
        {
            var (name, _) = ProcessLookup.Get(pair.Key);
            if (_networkByPid.TryGetValue(pair.Key, out var row))
            {
                row.UpdateName(name);
                row.ConnectionCount = pair.Value.Total;
                row.RemoteCount = pair.Value.Remotes.Count;
                row.LastActiveUtc = now;
            }
            else
            {
                row = new NetworkProcessRow(pair.Key, name)
                {
                    ConnectionCount = pair.Value.Total,
                    RemoteCount = pair.Value.Remotes.Count,
                    LastActiveUtc = now
                };
                _networkByPid[pair.Key] = row;
                NetworkProcesses.Add(row);
            }
        }

        // Rows without a connection this tick show 0 and are dropped after the grace period, so
        // the list stays calm instead of flickering.
        List<int>? dead = null;
        foreach (var pair in _networkByPid)
        {
            if (counts.ContainsKey(pair.Key))
            {
                continue;
            }

            if (now - pair.Value.LastActiveUtc > ActivityGrace)
            {
                (dead ??= new List<int>()).Add(pair.Key);
            }
            else
            {
                pair.Value.ConnectionCount = 0;
                pair.Value.RemoteCount = 0;
            }
        }

        if (dead != null)
        {
            foreach (var pid in dead)
            {
                NetworkProcesses.Remove(_networkByPid[pid]);
                _networkByPid.Remove(pid);
            }
        }

        // The detailed connection table is rebuilt each tick (connections change constantly).
        Connections.Clear();
        foreach (var connection in snapshot)
        {
            var (name, _) = ProcessLookup.Get(connection.Pid);
            Connections.Add(new TcpConnectionRow(
                connection.Pid, name, connection.LocalAddress, connection.LocalPort,
                connection.RemoteAddress, connection.RemotePort, connection.State));
        }
    }


    private static void RemoveInactive<TKey, T>(Dictionary<TKey, T> map, ObservableCollection<T> collection,
        HashSet<TKey> seen, DateTime now, TimeSpan grace, Func<T, DateTime> lastActive)
        where TKey : notnull
        where T : class
    {
        List<TKey>? dead = null;
        foreach (var pair in map)
        {
            if (!seen.Contains(pair.Key) || now - lastActive(pair.Value) > grace)
            {
                (dead ??= new List<TKey>()).Add(pair.Key);
            }
        }

        if (dead == null)
        {
            return;
        }

        foreach (var key in dead)
        {
            collection.Remove(map[key]);
            map.Remove(key);
        }
    }

    private void RemoveMissingVolumes(HashSet<string> seen)
    {
        List<string>? dead = null;
        foreach (var name in _volumeByName.Keys)
        {
            if (!seen.Contains(name))
            {
                (dead ??= new List<string>()).Add(name);
            }
        }

        if (dead == null)
        {
            return;
        }

        foreach (var name in dead)
        {
            Volumes.Remove(_volumeByName[name]);
            _volumeByName.Remove(name);
        }
    }

    private void UpdateStatus()
    {
        var totalRate = DiskProcesses.Sum(row => row.TotalBytesPerSec);
        DiskStatusText = string.Format(L("ResourceMonitorDiskStatusFormat"),
            DiskProcesses.Count, FormatRate(totalRate));
        NetworkStatusText = string.Format(L("ResourceMonitorNetworkStatusFormat"),
            NetworkProcesses.Count, Connections.Count);
    }

    private void ApplyWriteTotals(IReadOnlyList<ProcessWriteCounter> snapshot)
    {
        var totals = _writeTotals.Update(snapshot, pid => ProcessLookup.Get(pid).Name);
        foreach (var item in totals)
        {
            if (_writeRowsByName.TryGetValue(item.ProcessName, out var row))
            {
                row.Update(item.TotalBytes, item.SessionBytes, item.PeakBytesPerSec, item.LastSeenUtc);
            }
            else
            {
                row = new DiskWriteTotalRow(item.ProcessName, item.TotalBytes, item.SessionBytes,
                    item.PeakBytesPerSec, item.LastSeenUtc);
                _writeRowsByName[item.ProcessName] = row;
                WriteTotals.Add(row);
            }
        }
    }

    private void ResetWriteTotals()
    {
        _writeTotals.Reset();
        _writeRowsByName.Clear();
        WriteTotals.Clear();
    }

    /// <summary>Formats a byte total (GB/MB/KB) for the write-history table.</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024)
        {
            return (bytes / (1024d * 1024 * 1024)).ToString("0.00") + " GB";
        }

        if (bytes >= 1024L * 1024)
        {
            return (bytes / (1024d * 1024)).ToString("0.0") + " MB";
        }

        if (bytes >= 1024L)
        {
            return (bytes / 1024d).ToString("0") + " KB";
        }

        return bytes.ToString() + " B";
    }

    private static void EnableLiveSort(ICollectionView view, string property)
    {
        if (view is ICollectionViewLiveShaping live)
        {
            live.LiveSortingProperties.Add(property);
            live.IsLiveSorting = true;
        }
    }

    private bool MatchesDisk(DiskActivityRow row) =>
        Matches(row.ProcessName, _diskFilter) || Matches(row.Path, _diskFilter);

    private bool MatchesNetwork(NetworkProcessRow row) => Matches(row.ProcessName, _networkFilter);

    private bool MatchesWriteTotal(DiskWriteTotalRow row) => Matches(row.ProcessName, _diskFilter);

    private bool MatchesConnection(TcpConnectionRow row) =>
        Matches(row.ProcessName, _networkFilter) ||
        Matches(row.LocalAddress, _networkFilter) ||
        Matches(row.RemoteAddress, _networkFilter) ||
        Matches(row.RemotePort, _networkFilter) ||
        Matches(row.State, _networkFilter);

    private static bool Matches(string value, string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        return !string.IsNullOrEmpty(value) &&
               value.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Formats a byte-per-second value the way the Resource Monitor reads.</summary>
    public static string FormatRate(double bytesPerSec)
    {
        if (bytesPerSec <= 0)
        {
            return "0 B/s";
        }

        if (bytesPerSec >= 1024d * 1024d)
        {
            return (bytesPerSec / (1024d * 1024d)).ToString("0.0") + " MB/s";
        }

        if (bytesPerSec >= 1024d)
        {
            return (bytesPerSec / 1024d).ToString("0.0") + " KB/s";
        }

        return bytesPerSec.ToString("0") + " B/s";
    }


    public string DiskFilter
    {
        get => _diskFilter;
        set
        {
            var next = value ?? string.Empty;
            if (_diskFilter == next) return;
            _diskFilter = next;
            OnPropertyChanged(nameof(DiskFilter));
            DiskView.Refresh();
            WriteTotalsView.Refresh();
        }
    }

    public string NetworkFilter
    {
        get => _networkFilter;
        set
        {
            var next = value ?? string.Empty;
            if (_networkFilter == next) return;
            _networkFilter = next;
            OnPropertyChanged(nameof(NetworkFilter));
            NetworkView.Refresh();
            ConnectionsView.Refresh();
        }
    }

    public string DiskStatusText
    {
        get => _diskStatusText;
        private set
        {
            if (_diskStatusText == value) return;
            _diskStatusText = value;
            OnPropertyChanged(nameof(DiskStatusText));
        }
    }

    public string NetworkStatusText
    {
        get => _networkStatusText;
        private set
        {
            if (_networkStatusText == value) return;
            _networkStatusText = value;
            OnPropertyChanged(nameof(NetworkStatusText));
        }
    }

    public bool IsDiskTabSelected => _isDiskTabSelected;
    public bool IsNetworkTabSelected => _isNetworkTabSelected;

    private void SelectTab(bool showDisk)
    {
        if (_isDiskTabSelected == showDisk)
        {
            return;
        }

        _isDiskTabSelected = showDisk;
        _isNetworkTabSelected = !showDisk;
        OnPropertyChanged(nameof(IsDiskTabSelected));
        OnPropertyChanged(nameof(IsNetworkTabSelected));
    }

    public string PageTitle => L("ResourceMonitorPageTitle");
    public string PageIntro => L("ResourceMonitorPageIntro");
    public string DiskCardTitle => L("ResourceMonitorDiskCardTitle");
    public string VolumesCardTitle => L("ResourceMonitorVolumesCardTitle");
    public string NetworkCardTitle => L("ResourceMonitorNetworkCardTitle");
    public string ConnectionsSubTitle => L("ResourceMonitorConnectionsSubTitle");
    public string DiskTabLabel => L("ResourceMonitorDiskTab");
    public string NetworkTabLabel => L("ResourceMonitorNetworkTab");
    public string WriteTotalsCardTitle => L("ResourceMonitorWriteTotalsCardTitle");
    public string WriteTotalColumn => L("ResourceMonitorWriteTotalColumn");
    public string WriteSessionColumn => L("ResourceMonitorSessionColumn");
    public string WritePeakColumn => L("ResourceMonitorPeakColumn");
    public string WriteLastSeenColumn => L("ResourceMonitorLastSeenColumn");
    public string ResetWriteTotalsText => L("ResourceMonitorResetTotals");
    public string WriteTotalsNote => L("ResourceMonitorWriteTotalsNote");
    public string ProcessColumn => L("ResourceMonitorProcessColumn");
    public string PidColumn => L("ResourceMonitorPidColumn");
    public string PidInstancesColumn => L("ResourceMonitorPidInstancesColumn");
    public string GroupByProgramLabel => L("ResourceMonitorGroupByProgram");
    public string IoHint => L("ResourceMonitorIoHint");
    public string ReadColumn => L("ResourceMonitorReadColumn");
    public string WriteColumn => L("ResourceMonitorWriteColumn");
    public string TotalColumn => L("ResourceMonitorTotalColumn");
    public string DiskColumn => L("ResourceMonitorDiskColumn");
    public string QueueColumn => L("ResourceMonitorQueueColumn");
    public string ActivityColumn => L("ResourceMonitorActivityColumn");
    public string ConnectionsColumn => L("ResourceMonitorConnectionsColumn");
    public string RemotesColumn => L("ResourceMonitorRemotesColumn");
    public string LocalAddressColumn => L("ResourceMonitorLocalAddressColumn");
    public string LocalPortColumn => L("ResourceMonitorLocalPortColumn");
    public string RemoteAddressColumn => L("ResourceMonitorRemoteAddressColumn");
    public string RemotePortColumn => L("ResourceMonitorRemotePortColumn");
    public string StateColumn => L("ResourceMonitorStateColumn");
    public string DiskFilterPlaceholder => L("ResourceMonitorDiskFilter");
    public string NetworkFilterPlaceholder => L("ResourceMonitorNetworkFilter");
    public string EmptyDiskText => L("ResourceMonitorEmptyDisk");
    public string EmptyNetworkText => L("ResourceMonitorEmptyNetwork");
    public string RefreshButtonText => L("ResourceMonitorRefresh");


    private string L(string key) => LocalizationHelper.Get(_main.Language, key);

    private void MainViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(MainViewModel.Language), StringComparison.OrdinalIgnoreCase))
        {
            NotifyLabelsChanged();
        }
    }

    private void NotifyLabelsChanged()
    {
        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(PageIntro));
        OnPropertyChanged(nameof(DiskCardTitle));
        OnPropertyChanged(nameof(VolumesCardTitle));
        OnPropertyChanged(nameof(NetworkCardTitle));
        OnPropertyChanged(nameof(ConnectionsSubTitle));
        OnPropertyChanged(nameof(DiskTabLabel));
        OnPropertyChanged(nameof(NetworkTabLabel));
        OnPropertyChanged(nameof(WriteTotalsCardTitle));
        OnPropertyChanged(nameof(WriteTotalColumn));
        OnPropertyChanged(nameof(WriteSessionColumn));
        OnPropertyChanged(nameof(WritePeakColumn));
        OnPropertyChanged(nameof(WriteLastSeenColumn));
        OnPropertyChanged(nameof(ResetWriteTotalsText));
        OnPropertyChanged(nameof(WriteTotalsNote));
        OnPropertyChanged(nameof(ProcessColumn));
        OnPropertyChanged(nameof(PidColumn));
        OnPropertyChanged(nameof(PidInstancesColumn));
        OnPropertyChanged(nameof(GroupByProgramLabel));
        OnPropertyChanged(nameof(IoHint));
        OnPropertyChanged(nameof(ReadColumn));
        OnPropertyChanged(nameof(WriteColumn));
        OnPropertyChanged(nameof(TotalColumn));
        OnPropertyChanged(nameof(DiskColumn));
        OnPropertyChanged(nameof(QueueColumn));
        OnPropertyChanged(nameof(ActivityColumn));
        OnPropertyChanged(nameof(ConnectionsColumn));
        OnPropertyChanged(nameof(RemotesColumn));
        OnPropertyChanged(nameof(LocalAddressColumn));
        OnPropertyChanged(nameof(LocalPortColumn));
        OnPropertyChanged(nameof(RemoteAddressColumn));
        OnPropertyChanged(nameof(RemotePortColumn));
        OnPropertyChanged(nameof(StateColumn));
        OnPropertyChanged(nameof(DiskFilterPlaceholder));
        OnPropertyChanged(nameof(NetworkFilterPlaceholder));
        OnPropertyChanged(nameof(EmptyDiskText));
        OnPropertyChanged(nameof(EmptyNetworkText));
        OnPropertyChanged(nameof(RefreshButtonText));
        OnPropertyChanged(nameof(DiskStatusText));
        OnPropertyChanged(nameof(NetworkStatusText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

