using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Threading;
using IconGrid.Helpers.Hardware;
using IconGrid.Helpers.Hardware.Storage;
using IconGrid.Helpers.Settings;

namespace IconGrid.Helpers
{
    public enum PingSeverity
    {
        Unknown,
        Good,
        Warning,
        Critical
    }

    /// <summary>
    /// User-selectable ping target for the launcher monitor row.
    /// Stored as string in config for forward-compat (new targets can be added without breaking older configs).
    /// </summary>
    public enum PingTargetMode
    {
        Auto,        // internet-first: Cloudflare -> Google -> router (last resort)
        Gateway,     // user's local router/gateway only
        Cloudflare,  // 1.1.1.1
        Google,      // 8.8.8.8
        Custom       // user-defined IP/hostname from config
    }

    public class SystemMonitor : INotifyPropertyChanged, IDisposable
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        // Live values arrive from the agent's shared-memory channel at 1 Hz. The fallback
        // file is rewritten only every 10 s, so the age limit has to be larger than that
        // interval — otherwise a reader that uses the file path would see "no data" in
        // between two writes.
        private static readonly TimeSpan HardwareSnapshotMaxAge = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan FpsStateMaxAge = TimeSpan.FromSeconds(2);
        // The FPS state file and the native shared-memory block only need to be
        // polled fast while the gaming overlay is actually showing. In idle the
        // timer only watches for a game session to begin.
        private const int IdleFpsUiPollIntervalMs = 1000;
        private const int ActiveFpsUiPollIntervalMs = 50;
        private static readonly TimeSpan GameEvidenceCacheAge = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan PingStaleAfter = TimeSpan.FromSeconds(10);
        private const int PingTimeoutMs = 200;
        // EMA smoothing factor (0 = no new info, 1 = no smoothing). 0.3 dampens single spikes well.
        private const double PingEmaAlpha = 0.3;
        // Numeric floor for the ping value. Windows' ICMP timing resolution is 1 ms, so a
        // sub-millisecond round-trip — typically the local router on a LAN — is reported as 0 ms.
        // The display shows that as "<1ms" (see CaptureNetworkSnapshot); this floor only keeps the
        // numeric EMA from decaying to 0.
        private const double MinPingMs = 1.0;

        // Hardcoded fallback targets after the auto-detected gateway.
        private static readonly IPAddress[] FallbackPingTargets =
        {
            IPAddress.Parse("1.1.1.1"),  // Cloudflare
            IPAddress.Parse("8.8.8.8"),  // Google
        };

        private static readonly JsonSerializerOptions NativeStateJsonOptions = new(JsonSerializerDefaults.Web);

        private readonly Dispatcher _dispatcher;
        private readonly string _monitorStatePath;
        private readonly string _fpsStatePath;
        private readonly DispatcherTimer _fpsTimer;
        private int _fpsUiPollIntervalMs = IdleFpsUiPollIntervalMs;

        // Cached FPS-state read so the in-game timer does not reopen and re-parse
        // fps-state.json on every tick when the file has not changed.
        private DateTime _fpsStateWriteUtc = DateTime.MinValue;
        private FpsState? _fpsStateCache;
        private bool _fpsStateCacheInitialized;

        // Cached read of the native agent's full state record. The shared-memory
        // snapshot only carries a coarse "GameConfirmed" flag; the full record is
        // what lets the launcher apply the SAME evidence rule as the monitor agent
        // (primary DXGI/D3D9 presents, trusted launch, game-like dedicated VRAM).
        private readonly string _nativeAgentStatePath;
        private DateTime _nativeAgentStateWriteUtc = DateTime.MinValue;
        private NativeFpsAgentState? _nativeAgentStateCache;

        // VRAM classification is comparatively expensive; evaluate it at most
        // every two seconds while a target is tracked.
        private DateTime _gameEvidenceCheckedUtc = DateTime.MinValue;
        private int _gameEvidencePid;
        private GameEvidenceVerdict _gameEvidenceVerdict = GameEvidenceVerdict.Unknown;

        // Presentation-surface gate (see GamePresentationSurface): a tracked PID only counts
        // as "in game" when it owns a frameless or monitor-covering window. Cached so the fast
        // UI timer does not enumerate windows on every tick.
        private int _gameSurfacePid;
        private DateTime _gameSurfaceCheckedUtc = DateTime.MinValue;
        private bool _gameSurfaceResult = true;

        // Reusable Ping instance. Not thread-safe — guarded by _pingLock when calling Send/SendAsync.
        private readonly Ping _sharedPing = new();
        private readonly object _pingLock = new();

        private string _networkStatus = "--";
        private string _cpuTemp = "--";
        private string _gpuTemp = "--";
        private string _cpuUsage = "--%";
        private double _cpuUsagePercent;
        private string _cpuClock = "--";
        private string _cpuVoltage = "--";
        private string _cpuPower = "--";
        private string _cpuFan = "--";
        private string _gpuClock = "--";
        private string _gpuMemoryClock = "--";
        private string _gpuMemoryUsage = "--";
        private string _gpuPower = "--";
        private string _gpuFan = "--";
        private string _gpuVoltage = "--";
        private string _gpuHotspot = "--";
        private string _gpuUsage = "--%";
        private double _gpuUsagePercent;
        private string _gpuName = "";
        private string _downloadStatus = "--";
        private string _uploadStatus = "--";
        private string _fpsStatus = "--";
        private string _frameTimeStatus = "--";
        private double? _targetFpsValue;
        private double? _displayedFpsValue;
        private int? _displayedFpsInteger;
        private bool _isHighPing;
        private PingSeverity _pingSeverity = PingSeverity.Unknown;
        private long _lastDownloadBytes, _lastUploadBytes;
        private DateTime _lastUpdateTime = DateTime.UtcNow;
        private bool _isPawnIoAvailable;
        private double _fpsDisplayResponsiveness = 1.0;
        private bool _inGame;

        // EMA-smoothed ping state (independent from raw sample so we always have a sensible display value)
        private double? _pingEmaMs;
        private DateTime _lastSuccessfulPingUtc = DateTime.MinValue;
        private string _activePingTargetLabel = "—";
        private bool _isPingStale;

        // User-configurable ping target. Defaults to Auto (Cloudflare -> Google -> router).
        private PingTargetMode _pingTargetMode = PingTargetMode.Auto;
        private string _customPingTarget = "";

        // True when the most recent successful raw sample was sub-millisecond. Windows' ICMP
        // timing resolution is 1 ms, so a LAN round-trip to the local router reports 0 ms —
        // used to display "<1ms" instead of a misleading, never-changing "1ms".
        private bool _lastSampleSubMillisecond;
        private string _clockText = string.Empty;

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>
        /// Local wall-clock time shown in the gaming overlay, formatted with the
        /// user's own Windows short-time pattern (e.g. "03:12" in Denmark,
        /// "3:12 AM" in the US) so no format is hardcoded.
        /// </summary>
        public string ClockText { get => _clockText; private set { _clockText = value; OnPropertyChanged(); } }

        public string NetworkStatus { get => _networkStatus; private set { _networkStatus = value; OnPropertyChanged(); } }
        public string PingTargetLabel { get => _activePingTargetLabel; private set { _activePingTargetLabel = value; OnPropertyChanged(); } }
        public bool IsPingStale { get => _isPingStale; private set { if (_isPingStale != value) { _isPingStale = value; OnPropertyChanged(); } } }
        public string CpuTemp { get => _cpuTemp; private set { _cpuTemp = value; OnPropertyChanged(); } }
        public string GpuTemp { get => _gpuTemp; private set { _gpuTemp = value; OnPropertyChanged(); } }
        public string CpuUsage { get => _cpuUsage; private set { _cpuUsage = value; OnPropertyChanged(); } }
        public double CpuUsagePercent { get => _cpuUsagePercent; private set { _cpuUsagePercent = value; OnPropertyChanged(); } }
        public string CpuClock { get => _cpuClock; private set { _cpuClock = value; OnPropertyChanged(); } }
        public string CpuVoltage { get => _cpuVoltage; private set { _cpuVoltage = value; OnPropertyChanged(); } }
        public string CpuPower { get => _cpuPower; private set { _cpuPower = value; OnPropertyChanged(); } }
        public string CpuFan { get => _cpuFan; private set { _cpuFan = value; OnPropertyChanged(); } }
        public string GpuClock { get => _gpuClock; private set { _gpuClock = value; OnPropertyChanged(); } }
        public string GpuMemoryClock { get => _gpuMemoryClock; private set { _gpuMemoryClock = value; OnPropertyChanged(); } }
        public string GpuMemoryUsage { get => _gpuMemoryUsage; private set { _gpuMemoryUsage = value; OnPropertyChanged(); } }
        public string GpuPower { get => _gpuPower; private set { _gpuPower = value; OnPropertyChanged(); } }
        public string GpuFan { get => _gpuFan; private set { _gpuFan = value; OnPropertyChanged(); } }
        public string GpuVoltage { get => _gpuVoltage; private set { _gpuVoltage = value; OnPropertyChanged(); } }
        public string GpuHotspot { get => _gpuHotspot; private set { _gpuHotspot = value; OnPropertyChanged(); } }
        public string GpuUsage { get => _gpuUsage; private set { _gpuUsage = value; OnPropertyChanged(); } }
        public double GpuUsagePercent { get => _gpuUsagePercent; private set { _gpuUsagePercent = value; OnPropertyChanged(); } }
        public string GpuName { get => _gpuName; private set { _gpuName = value; OnPropertyChanged(); } }

        /// <summary>Every graphics device (primary card first); drives the Hardware page list.</summary>
        public IReadOnlyList<GpuSnapshot> GpuDevices { get; private set; } = Array.Empty<GpuSnapshot>();

        /// <summary>True when the machine has more than one graphics device.</summary>
        public bool HasMultipleGpus => GpuDevices.Count > 1;
        public string DownloadStatus { get => _downloadStatus; private set { _downloadStatus = value; OnPropertyChanged(); NotifyDownloadPartsChanged(); } }
        public string UploadStatus { get => _uploadStatus; private set { _uploadStatus = value; OnPropertyChanged(); NotifyUploadPartsChanged(); } }

        public string DownloadValue => SplitSpeed(_downloadStatus).value;
        public string DownloadUnit => SplitSpeed(_downloadStatus).unit;
        public string UploadValue => SplitSpeed(_uploadStatus).value;
        public string UploadUnit => SplitSpeed(_uploadStatus).unit;

        private void NotifyDownloadPartsChanged()
        {
            OnPropertyChanged(nameof(DownloadValue));
            OnPropertyChanged(nameof(DownloadUnit));
        }

        private void NotifyUploadPartsChanged()
        {
            OnPropertyChanged(nameof(UploadValue));
            OnPropertyChanged(nameof(UploadUnit));
        }

        private static (string value, string unit) SplitSpeed(string status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return ("--", "");

            var lastSpace = status.LastIndexOf(' ');
            if (lastSpace < 0)
                return (status, "");

            return (status[..lastSpace], status[(lastSpace + 1)..]);
        }
        public string FpsStatus
        {
            get => _fpsStatus;
            private set
            {
                _fpsStatus = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(OverlayFpsStatus));
            }
        }

        // ---------- Overlay telemetry simulation (Skin Studio preview) ----------
        //
        // The studio canvas shows the real overlay, so an idle PC shows "FPS: --" and "FT: --".
        // The simulation feeding those two slots makes the preview readable while designing.
        // It only replaces the *display* values; real telemetry keeps running untouched.

        private bool _simulateOverlayTelemetry;
        private DispatcherTimer? _simulationTimer;
        private readonly Random _simulationRandom = new();
        private double _simulatedFps = 144;
        private string _simulatedFpsText = "144";
        private string _simulatedFrameTimeText = "6.9ms";

        /// <summary>When true, the overlay FPS/frame-time slots show simulated values.</summary>
        public bool SimulateOverlayTelemetry
        {
            get => _simulateOverlayTelemetry;
            set
            {
                if (_simulateOverlayTelemetry == value)
                {
                    return;
                }

                _simulateOverlayTelemetry = value;

                if (value)
                {
                    StartTelemetrySimulation();
                }
                else
                {
                    StopTelemetrySimulation();
                }

                OnPropertyChanged();
                OnPropertyChanged(nameof(OverlayFpsStatus));
                OnPropertyChanged(nameof(OverlayFrameTimeDisplay));
            }
        }

        /// <summary>FPS text used by the overlay: simulated when the simulation is on.</summary>
        public string OverlayFpsStatus => _simulateOverlayTelemetry ? _simulatedFpsText : FpsStatus;

        /// <summary>Frame-time text used by the overlay: simulated when the simulation is on.</summary>
        public string OverlayFrameTimeDisplay => _simulateOverlayTelemetry ? _simulatedFrameTimeText : FrameTimeDisplay;

        private void StartTelemetrySimulation()
        {
            if (_simulationTimer == null)
            {
                _simulationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                _simulationTimer.Tick += (_, _) => StepTelemetrySimulation();
            }

            StepTelemetrySimulation();
            _simulationTimer.Start();
        }

        private void StopTelemetrySimulation()
        {
            _simulationTimer?.Stop();
        }

        /// <summary>
        /// Random walk between ~95 and ~240 FPS so the numbers move like a real game; the frame
        /// time follows (1000 / fps) with a little jitter, so both slots stay plausible.
        /// </summary>
        private void StepTelemetrySimulation()
        {
            var drift = (_simulationRandom.NextDouble() - 0.5) * 24;
            _simulatedFps = Math.Clamp(_simulatedFps + drift, 95, 240);

            var fps = (int)Math.Round(_simulatedFps);
            var frameTime = 1000.0 / Math.Max(1.0, _simulatedFps);
            frameTime += (_simulationRandom.NextDouble() - 0.5) * 0.6;
            frameTime = Math.Max(0.1, frameTime);

            _simulatedFpsText = fps.ToString(CultureInfo.InvariantCulture);
            _simulatedFrameTimeText = frameTime.ToString("0.0", CultureInfo.InvariantCulture) + "ms";

            OnPropertyChanged(nameof(OverlayFpsStatus));
            OnPropertyChanged(nameof(OverlayFrameTimeDisplay));
        }

        /// <summary>
        /// True when a game process is actively tracked by the native FPS agent
        /// (TargetPid > 0 in shared memory). Deliberately does NOT use FPS data:
        /// the FPS pipeline is independent of whether a game process is running,
        /// and the "hold last FPS" behavior could keep a stale value that made the
        /// overlay stay transparent in Windows after the game closed. Transparency
        /// follows the tracked game process only, so the background returns to solid
        /// as soon as the game exits.
        /// </summary>
        public bool IsInGame => _inGame;
        public string FrameTimeStatus { get => _frameTimeStatus; private set { _frameTimeStatus = value; OnPropertyChanged(); OnPropertyChanged(nameof(FrameTimeDisplay)); OnPropertyChanged(nameof(OverlayFrameTimeDisplay)); } }

        /// <summary>
        /// Frame time as shown in the gaming overlay: "7.0ms" when a value exists, plain "--"
        /// when there is no data ("--ms" looked wrong in the overlay).
        /// </summary>
        public string FrameTimeDisplay =>
            string.IsNullOrWhiteSpace(_frameTimeStatus) || _frameTimeStatus == "--"
                ? "--"
                : $"{_frameTimeStatus}ms";
        public double FpsDisplayResponsiveness
        {
            get => _fpsDisplayResponsiveness;
            set => _fpsDisplayResponsiveness = Math.Max(0.15, Math.Min(1.0, value));
        }

        public bool IsHighPing
        {
            get => _isHighPing;
            private set
            {
                if (_isHighPing == value)
                {
                    return;
                }

                _isHighPing = value;
                OnPropertyChanged();
            }
        }

        public PingSeverity PingSeverityLevel
        {
            get => _pingSeverity;
            private set
            {
                if (_pingSeverity == value)
                {
                    return;
                }

                _pingSeverity = value;
                OnPropertyChanged();
            }
        }

        public bool IsPawnIoAvailable
        {
            get => _isPawnIoAvailable;
            private set
            {
                if (_isPawnIoAvailable == value)
                {
                    return;
                }

                _isPawnIoAvailable = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// Physical disks published by the hardware monitor agent. Instances are merged
        /// in place (matched by disk index) so open SMART expanders on the Hardware page
        /// keep their state while live activity values update.
        /// </summary>
        public ObservableCollection<PhysicalDiskStatus> Disks { get; } = new();

        public SystemMonitor()
        {
            _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            var configManager = new ConfigManager();
            _monitorStatePath = Path.Combine(configManager.BaseDirectory, "monitor-state.json");
            _fpsStatePath = Path.Combine(configManager.BaseDirectory, "fps-state.json");
            _nativeAgentStatePath = Path.Combine(configManager.BaseDirectory, "native-fps-state.json");
            InitializeNetworkStats();

            _fpsTimer = new DispatcherTimer(DispatcherPriority.Render, _dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(_fpsUiPollIntervalMs)
            };
            _fpsTimer.Tick += FpsTimer_Tick;
            _fpsTimer.Start();
        }

        public int FpsUiPollIntervalMs
        {
            get => _fpsUiPollIntervalMs;
            set
            {
                var clamped = Math.Max(20, Math.Min(1000, value));
                if (_fpsUiPollIntervalMs == clamped)
                {
                    return;
                }

                _fpsUiPollIntervalMs = clamped;
                _fpsTimer.Interval = TimeSpan.FromMilliseconds(_fpsUiPollIntervalMs);
            }
        }

        public void Update()
        {
            var network = CaptureNetworkSnapshot();
            var hardware = ReadHardwareSnapshot();

            _dispatcher.BeginInvoke(new Action(() =>
            {
                if (hardware != null)
                {
                    if (!string.IsNullOrWhiteSpace(hardware.CpuTemp))
                    {
                        CpuTemp = hardware.CpuTemp;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.GpuTemp))
                    {
                        GpuTemp = hardware.GpuTemp;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.CpuUsage) && hardware.CpuUsagePercent.HasValue)
                    {
                        CpuUsage = hardware.CpuUsage;
                        CpuUsagePercent = hardware.CpuUsagePercent.Value;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.CpuClock))
                    {
                        CpuClock = hardware.CpuClock;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.CpuVoltage))
                    {
                        CpuVoltage = hardware.CpuVoltage;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.CpuPower)) CpuPower = hardware.CpuPower;
                    if (!string.IsNullOrWhiteSpace(hardware.CpuFan)) CpuFan = hardware.CpuFan;

                    if (!string.IsNullOrWhiteSpace(hardware.GpuClock))
                    {
                        GpuClock = hardware.GpuClock;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.GpuMemoryClock))
                    {
                        GpuMemoryClock = hardware.GpuMemoryClock;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.GpuMemoryUsage))
                    {
                        GpuMemoryUsage = hardware.GpuMemoryUsage;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.GpuPower))
                    {
                        GpuPower = hardware.GpuPower;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.GpuFan))
                    {
                        GpuFan = hardware.GpuFan;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.GpuVoltage))
                    {
                        GpuVoltage = hardware.GpuVoltage;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.GpuHotspot))
                    {
                        GpuHotspot = hardware.GpuHotspot;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.GpuUsage) && hardware.GpuUsagePercent.HasValue)
                    {
                        GpuUsage = hardware.GpuUsage;
                        GpuUsagePercent = hardware.GpuUsagePercent.Value;
                    }

                    if (!string.IsNullOrWhiteSpace(hardware.GpuName))
                    {
                        GpuName = hardware.GpuName;
                    }

                    IsPawnIoAvailable = hardware.IsPawnIoAvailable;

                    // One trace line per 10 s proving which GPU feeds the overlay/monitor row.
                    MonitorDiagnostics.MaybeLog(
                        hardware.CapturedAtUtc, GpuName, GpuClock, GpuTemp, GpuHotspot, GpuPower, GpuUsage,
                        FpsStatus, IsInGame, GpuDevices.Count, CpuUsagePercent, GpuUsagePercent);

                    // Only rebind the Hardware page GPU list when a value actually changed —
                    // otherwise the ItemsControl would rebuild its rows every second.
                    var gpuDevices = hardware.Gpus ?? new List<GpuSnapshot>();
                    if (!gpuDevices.SequenceEqual(GpuDevices))
                    {
                        GpuDevices = gpuDevices;
                        OnPropertyChanged(nameof(GpuDevices));
                        OnPropertyChanged(nameof(HasMultipleGpus));
                    }
                    ApplyDisks(hardware.Disks);
                }

                NetworkStatus = network.NetworkStatus;
                PingTargetLabel = network.PingTargetLabel;
                IsPingStale = network.IsPingStale;
                DownloadStatus = network.DownloadStatus;
                UploadStatus = network.UploadStatus;
                PingSeverityLevel = network.Severity;
                IsHighPing = network.IsHighPing;
                _lastDownloadBytes = network.NewDownload;
                _lastUploadBytes = network.NewUpload;
                _lastUpdateTime = network.NewUpdateTime;
            }));
        }

        /// <summary>
        /// Merge the agent's disk list into <see cref="Disks"/> without replacing the
        /// existing instances, so WPF keeps item identity (and expander state).
        /// </summary>
        private void ApplyDisks(IReadOnlyList<PhysicalDiskStatus>? incoming)
        {
            if (incoming == null)
            {
                return;
            }

            for (var i = Disks.Count - 1; i >= 0; i--)
            {
                if (!incoming.Any(d => d.Index == Disks[i].Index))
                {
                    Disks.RemoveAt(i);
                }
            }

            foreach (var disk in incoming.OrderBy(d => d.Index))
            {
                var existing = Disks.FirstOrDefault(d => d.Index == disk.Index);
                if (existing == null)
                {
                    Disks.Add(disk);
                    continue;
                }

                existing.CopyFrom(disk);
            }

            ReorderDisks();
        }

        /// <summary>
        /// Orders the disk list alphabetically by drive letter so the system disk (C:)
        /// is at the top, followed by D:, E:, ... Disks without a drive letter are
        /// listed last. Uses <see cref="ObservableCollection{T}.Move"/> so the existing
        /// item instances (and open SMART expanders) survive a reorder.
        /// </summary>
        private void ReorderDisks()
        {
            if (Disks.Count < 2)
            {
                return;
            }

            var ordered = Disks
                .OrderBy(d => d.PrimaryDriveLetter.HasValue ? 0 : 1)
                .ThenBy(d => d.PrimaryDriveLetter ?? char.MaxValue)
                .ThenBy(d => d.Index)
                .ToList();

            for (var target = 0; target < ordered.Count; target++)
            {
                var current = Disks.IndexOf(ordered[target]);
                if (current >= 0 && current != target)
                {
                    Disks.Move(current, target);
                }
            }
        }

        /// <summary>
        /// Apply user-configurable ping target. Safe to call multiple times; takes effect on the next Update() tick.
        /// </summary>
        public void ConfigurePingTarget(PingTargetMode mode, string? customTarget)
        {
            _pingTargetMode = mode;
            _customPingTarget = customTarget ?? "";
            // Reset EMA so a target switch doesn't carry stale smoothed value from the old target.
            _pingEmaMs = null;
        }

        /// <summary>
        /// Returns a localized, human-readable label for a ping target, used in tooltips.
        /// </summary>
        private static string LabelForTarget(IPAddress? addr, string? hostname)
        {
            if (addr == null && string.IsNullOrWhiteSpace(hostname))
            {
                return "—";
            }

            var text = hostname ?? addr!.ToString();
            // Strip zone IDs (e.g. fe80::1%12) and trailing dots
            var pct = text.IndexOf('%');
            if (pct >= 0) text = text.Substring(0, pct);
            text = text.TrimEnd('.');
            return text;
        }

        private HardwareMonitorSnapshot? ReadHardwareSnapshot()
            => MonitorStateChannel.TryReadSnapshot(_monitorStatePath, HardwareSnapshotMaxAge);

        private NetworkSnapshot CaptureNetworkSnapshot()
        {
            string networkStatus = "--";
            string downloadStatus = "--";
            string uploadStatus = "--";
            var severity = _pingSeverity;
            var highPing = _isHighPing;
            long newDownload = _lastDownloadBytes;
            long newUpload = _lastUploadBytes;
            var newUpdateTime = _lastUpdateTime;

            // Ping: try targets in priority order. First success wins.
            string targetLabel = "—";
            bool gotSample = false;
            long rawMs = -1;
            try
            {
                foreach (var target in ResolvePingTargets())
                {
                    targetLabel = LabelForTarget(target.Address, target.Hostname);
                    try
                    {
                        PingReply reply;
                        lock (_pingLock)
                        {
                            // Ping.Send accepts an IPAddress OR a hostname string.
                            if (target.Hostname != null)
                            {
                                reply = _sharedPing.Send(target.Hostname, PingTimeoutMs);
                            }
                            else
                            {
                                reply = _sharedPing.Send(target.Address, PingTimeoutMs);
                            }
                        }
                        if (reply != null && reply.Status == IPStatus.Success)
                        {
                            rawMs = reply.RoundtripTime;
                            gotSample = true;
                            break;
                        }
                    }
                    catch
                    {
                        // Try next target on this one's failure (e.g. unknown host, permission denied).
                    }
                }
            }
            catch
            {
                // Fall through — leave networkStatus at last good value or "--".
            }

            var nowUtc = DateTime.UtcNow;
            if (gotSample)
            {
                // Windows' ICMP timing resolution is 1 ms, so a sub-millisecond round-trip
                // (typically the local router) reports 0. Remember that so the display can
                // show "<1ms" instead of a constant "1ms".
                _lastSampleSubMillisecond = rawMs <= 0;

                // Clamp raw sample to MinPingMs so we never EMA-smooth toward 0 (Windows can report
                // 0ms because its clock-tick resolution is ~15.6ms — sub-ms round-trips round down).
                var clampedRaw = Math.Max(MinPingMs, (double)rawMs);
                if (!_pingEmaMs.HasValue)
                {
                    // First sample — initialize EMA directly to avoid warm-up skew.
                    _pingEmaMs = clampedRaw;
                }
                else
                {
                    var ema = (PingEmaAlpha * clampedRaw) + ((1.0 - PingEmaAlpha) * _pingEmaMs.Value);
                    _pingEmaMs = Math.Max(MinPingMs, ema);
                }
                _lastSuccessfulPingUtc = nowUtc;
            }

            // Decide what to display: prefer EMA-smoothed value, fall back to last good value
            // if all targets currently fail but we have a recent successful sample (within PingStaleAfter).
            var displayMs = (double?)null;
            var isStale = false;
            if (_pingEmaMs.HasValue)
            {
                var ageSinceSuccess = nowUtc - _lastSuccessfulPingUtc;
                if (gotSample || ageSinceSuccess <= PingStaleAfter)
                {
                    displayMs = Math.Max(MinPingMs, _pingEmaMs.Value);
                    isStale = !gotSample;
                }
                // else: completely stale — drop to "--" so user sees something is wrong.
            }

            if (displayMs.HasValue)
            {
                // A sub-millisecond LAN round-trip (local router) reports 0 ms because of
                // Windows' 1 ms ICMP timing resolution. Show "<1ms" rather than a constant,
                // never-changing "1ms" that would look like a broken measurement.
                var subMillisecond = _lastSampleSubMillisecond && displayMs.Value <= MinPingMs;
                var valueText = subMillisecond ? "<1" : $"{displayMs.Value:F0}";

                networkStatus = isStale
                    ? $"--ms ({valueText})"
                    : $"{valueText}ms";
                severity = DeterminePingSeverity(subMillisecond ? 1 : (long)Math.Round(displayMs.Value));
                highPing = severity == PingSeverity.Critical;
            }
            else
            {
                networkStatus = "--ms";
                severity = PingSeverity.Critical;
                highPing = false;
            }

            try
            {
                var stats = GetNetAdapterStatistics();
                var now = DateTime.UtcNow;
                var diff = (now - _lastUpdateTime).TotalSeconds;

                if (diff > 0)
                {
                    var dlSpeed = (long)((stats.r - _lastDownloadBytes) / diff);
                    var ulSpeed = (long)((stats.s - _lastUploadBytes) / diff);
                    downloadStatus = FormatSpeed(dlSpeed);
                    uploadStatus = FormatSpeed(ulSpeed);
                    newDownload = stats.r;
                    newUpload = stats.s;
                    newUpdateTime = now;
                }
                else
                {
                    newDownload = stats.r;
                    newUpload = stats.s;
                    newUpdateTime = now;
                }
            }
            catch
            {
                // Keep last good values rather than nuking the display.
            }

            return new NetworkSnapshot(networkStatus, downloadStatus, uploadStatus, severity, highPing, newDownload, newUpload, newUpdateTime, targetLabel, isStale);
        }

        /// <summary>
        /// Resolves the list of ping targets to try this tick, in priority order.
        /// Honors user-selected mode (Auto / Gateway / Cloudflare / Google / Custom).
        /// </summary>
        private IEnumerable<(IPAddress Address, string? Hostname)> ResolvePingTargets()
        {
            switch (_pingTargetMode)
            {
                case PingTargetMode.Gateway:
                    {
                        var gw = GetActiveGatewayAddress();
                        if (gw != null) yield return (gw, null);
                        yield break;
                    }
                case PingTargetMode.Cloudflare:
                    yield return (IPAddress.Parse("1.1.1.1"), null);
                    yield break;
                case PingTargetMode.Google:
                    yield return (IPAddress.Parse("8.8.8.8"), null);
                    yield break;
                case PingTargetMode.Custom:
                    {
                        if (!string.IsNullOrWhiteSpace(_customPingTarget))
                        {
                            // Ping.Send accepts IPAddress OR hostname string. Use hostname string so
                            // DNS-based custom hostnames (e.g. "speedtest.example.com") work too.
                            yield return (IPAddress.Loopback, _customPingTarget.Trim());
                        }
                        yield break;
                    }
                case PingTargetMode.Auto:
                default:
                    {
                        // Internet-first: the launcher's "Net" value must reflect the real
                        // internet latency so it moves when the line degrades. The local router
                        // answers in under 1 ms (always "1ms"), so it is only used as a last
                        // resort when no internet target responds at all.
                        foreach (var fb in FallbackPingTargets)
                        {
                            yield return (fb, null);
                        }

                        var gw = GetActiveGatewayAddress();
                        if (gw != null) yield return (gw, null);
                        yield break;
                    }
            }
        }

        /// <summary>
        /// Returns the IPv4 gateway address of the first active, non-loopback, gateway-bearing adapter.
        /// Returns null when no usable gateway is found (e.g. disconnected).
        /// </summary>
        private static IPAddress? GetActiveGatewayAddress()
        {
            try
            {
                var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(x => x.NetworkInterfaceType != NetworkInterfaceType.Loopback
                             && x.OperationalStatus == OperationalStatus.Up
                             && x.GetIPProperties().GatewayAddresses.Count > 0
                             && x.GetIPProperties().GatewayAddresses.Any(g => g.Address.ToString() != "0.0.0.0"));

                // Prefer IPv4 (typical home/cable routers).
                foreach (var adapter in interfaces)
                {
                    foreach (var gw in adapter.GetIPProperties().GatewayAddresses)
                    {
                        var addr = gw.Address;
                        if (addr == null) continue;
                        if (addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        {
                            var text = addr.ToString();
                            if (text != "0.0.0.0")
                            {
                                return addr;
                            }
                        }
                    }
                }

                // Fallback: accept IPv6 gateway if no IPv4 found.
                foreach (var adapter in interfaces)
                {
                    foreach (var gw in adapter.GetIPProperties().GatewayAddresses)
                    {
                        var addr = gw.Address;
                        if (addr == null) continue;
                        if (addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
                        {
                            var text = addr.ToString();
                            var pct = text.IndexOf('%');
                            if (pct >= 0) text = text.Substring(0, pct);
                            if (text != "::")
                            {
                                return addr;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Swallow — we'll just have no gateway target this tick.
            }

            return null;
        }

        private (long r, long s) GetNetAdapterStatistics()
        {
            long r = 0;
            long s = 0;
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(x => x.NetworkInterfaceType != NetworkInterfaceType.Loopback
                         && x.OperationalStatus == OperationalStatus.Up
                         && x.GetIPProperties().GatewayAddresses.Count > 0
                         && x.GetIPProperties().GatewayAddresses.Any(g => g.Address.ToString() != "0.0.0.0"));
            foreach (var adapter in interfaces)
            {
                try
                {
                    var stats = adapter.GetIPv4Statistics();
                    r += stats.BytesReceived;
                    s += stats.BytesSent;
                }
                catch
                {
                }
            }

            return (r, s);
        }

        private static PingSeverity DeterminePingSeverity(long? roundtripMs)
        {
            if (!roundtripMs.HasValue || roundtripMs.Value < 0)
            {
                return PingSeverity.Unknown;
            }

            if (roundtripMs.Value <= 30)
            {
                return PingSeverity.Good;
            }

            if (roundtripMs.Value <= 100)
            {
                return PingSeverity.Warning;
            }

            return PingSeverity.Critical;
        }

        private static string FormatSpeed(long bytesPerSecond)
        {
            if (bytesPerSecond >= 1048576)
            {
                return string.Format("{0:F1} MB/s", (double)bytesPerSecond / 1048576);
            }

            return string.Format("{0:F0} KB/s", (double)bytesPerSecond / 1024);
        }

        private FpsState? ReadFpsState()
        {
            try
            {
                if (!File.Exists(_fpsStatePath))
                {
                    _fpsStateCacheInitialized = false;
                    _fpsStateCache = null;
                    return null;
                }

                var info = new FileInfo(_fpsStatePath);
                var writeUtc = info.LastWriteTimeUtc;

                // The in-game timer polls often; only re-read the file when the
                // monitor agent actually rewrote it.
                if (_fpsStateCacheInitialized && writeUtc == _fpsStateWriteUtc)
                {
                    return _fpsStateCache != null &&
                           DateTime.UtcNow - _fpsStateCache.CapturedAtUtc <= FpsStateMaxAge
                        ? _fpsStateCache
                        : null;
                }

                _fpsStateCacheInitialized = true;
                _fpsStateWriteUtc = writeUtc;
                _fpsStateCache = null;

                if (DateTime.UtcNow - writeUtc > FpsStateMaxAge)
                {
                    return null;
                }

                var json = ReadSharedTextFile(_fpsStatePath);
                var state = JsonSerializer.Deserialize<FpsState>(json, JsonOptions);
                if (state == null || DateTime.UtcNow - state.CapturedAtUtc > FpsStateMaxAge)
                {
                    return null;
                }

                _fpsStateCache = state;
                return state;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Refreshes the overlay clock. Called from the FPS timer, but only raises a
        /// property change when the rendered text actually changes, so the overlay is
        /// not invalidated on every poll.
        /// </summary>
        private void UpdateClock()
        {
            var pattern = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern;
            var text = DateTime.Now.ToString(pattern, CultureInfo.CurrentCulture);
            if (!string.Equals(text, _clockText, StringComparison.Ordinal))
            {
                ClockText = text;
            }
        }

        /// <summary>
        /// Cached read of the native FPS worker's full state file. The shared
        /// memory snapshot only exposes "GameConfirmed"; the state file carries
        /// the per-PID evidence (DXGI/D3D9 present counts, trusted launch) that
        /// the game classification rule needs. Returns null when the file is
        /// missing, unreadable, or older than the freshness window.
        /// </summary>
        private NativeFpsAgentState? ReadNativeAgentState()
        {
            try
            {
                var info = new FileInfo(_nativeAgentStatePath);
                if (!info.Exists)
                {
                    _nativeAgentStateCache = null;
                    _nativeAgentStateWriteUtc = DateTime.MinValue;
                    return null;
                }

                if (_nativeAgentStateCache == null || info.LastWriteTimeUtc != _nativeAgentStateWriteUtc)
                {
                    using var stream = new FileStream(
                        _nativeAgentStatePath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    var json = reader.ReadToEnd();
                    _nativeAgentStateCache = JsonSerializer.Deserialize<NativeFpsAgentState>(
                        json,
                        NativeStateJsonOptions);
                    _nativeAgentStateWriteUtc = info.LastWriteTimeUtc;
                }

                var state = _nativeAgentStateCache;
                if (state == null || DateTime.UtcNow - state.CapturedAtUtc > TimeSpan.FromSeconds(10))
                {
                    return null;
                }

                return state;
            }
            catch
            {
                return _nativeAgentStateCache;
            }
        }

        private void FpsTimer_Tick(object? sender, EventArgs e)
        {
            // DispatcherTimer: an exception here reaches the global handler and shuts the
            // launcher down, so a bad state read must never escape this tick.
            try
            {
            UpdateClock();

            var nativeFpsState = NativeFpsSharedMemory.TryRead();
            var nativeAgentState = ReadNativeAgentState();
            var fpsState = ReadFpsState();
            var nativeFpsValue = nativeFpsState?.FpsValue;
            var hasNativeFps = nativeFpsValue.HasValue && nativeFpsValue.Value > 0 &&
                               DateTime.UtcNow - nativeFpsState!.Value.CapturedAtUtc <= FpsStateMaxAge;
            var correctedFpsValue = fpsState?.LiveFpsValue;
            var hasCorrectedFps = correctedFpsValue.HasValue && correctedFpsValue.Value > 0;

            // In-game is driven ONLY by the native agent's tracked PID. When the game
            // exits, TargetPid drops to 0 immediately, so the overlay background returns
            // right away instead of waiting for the FPS feed to decay.
            //
            // IMPORTANT: We deliberately do NOT use FPS data to decide IsInGame. The FPS
            // pipeline is independent of whether a game process is actually running — the
            // "hold last FPS" behavior can keep a stale value, which made the overlay stay
            // transparent in Windows after the game closed. Transparency must follow the
            // tracked game process only: TargetPid greater than 0 means a game is running,
            // anything else (0 or unavailable shared memory) means no game is tracked.
            var trackedGamePid = nativeFpsState?.TargetPid ?? 0;

            // The native agent only publishes a target PID for a confirmed game.
            // That confirmation is NOT sufficient on its own: the native worker
            // also confirms on DxgKrnl-only kernel presents, which shell processes
            // (explorer.exe, Task Manager, Command Palette) emit. Measured
            // 2026-10-23: explorer.exe was held as the tracked target while COD
            // was running, so IsInGame stayed true the whole time and the overlay
            // never auto-showed for the real game (false -> true transition never
            // happened). IsInGame therefore uses the SAME evidence rule as the
            // monitor agent: application-level DXGI/D3D9 presents or game-like
            // dedicated VRAM.
            //
            // A trusted launch (game started through IconGrid) is deliberately NOT
            // evidence by itself. The native agent publishes the locked PID
            // immediately for trusted launches (main.cpp: gameConfirmed =
            // g_trustedLaunch || hasFreshEvidence), so accepting it here showed the
            // overlay at process start with zero frames (trace 2026-11-18 23:08:40:
            // TargetPid=6544, DXGI=0 D3D9=0 DXGKRNL=0, Events=False, yet the overlay
            // opened). Trusted launch still lets the FPS agent display a frame rate
            // for emulators/older titles, but the overlay only appears once the
            // pipeline actually observes a rendering game.
            var nativeGameEvidence = GameEvidenceVerdict.Unknown;
            NativeFpsAgentState? evidenceState = null;
            var hasPrimaryGraphicsEvidence = false;
            if (trackedGamePid > 0)
            {
                evidenceState = nativeAgentState != null && nativeAgentState.TargetPid == trackedGamePid
                    ? nativeAgentState
                    : null;

                if (_gameEvidencePid != trackedGamePid ||
                    DateTime.UtcNow - _gameEvidenceCheckedUtc >= GameEvidenceCacheAge)
                {
                    _gameEvidencePid = trackedGamePid;
                    _gameEvidenceCheckedUtc = DateTime.UtcNow;
                    _gameEvidenceVerdict = GameVramEvidence.Evaluate(
                        trackedGamePid,
                        evidenceState,
                        DateTime.UtcNow,
                        out _);
                }

                nativeGameEvidence = _gameEvidenceVerdict;
                hasPrimaryGraphicsEvidence = evidenceState != null &&
                                             GameProcessClassifier.HasPrimaryGraphicsEvidence(evidenceState);
            }

            var isGameTarget = nativeGameEvidence == GameEvidenceVerdict.Game ||
                               hasPrimaryGraphicsEvidence;

            // The SAME presentation-surface rule the monitor agent uses for acquisition.
            // "Presenting frames through DXGI" is not enough: Path of Building, browsers,
            // Discord and VS Code do that too.
            var hasGameSurface = true;
            if (trackedGamePid > 0)
            {
                if (_gameSurfacePid != trackedGamePid ||
                    DateTime.UtcNow - _gameSurfaceCheckedUtc >= GameEvidenceCacheAge)
                {
                    _gameSurfacePid = trackedGamePid;
                    _gameSurfaceCheckedUtc = DateTime.UtcNow;
                    _gameSurfaceResult = GamePresentationSurface.HasGameSurface(trackedGamePid, out _);
                }

                hasGameSurface = _gameSurfaceResult;
            }

            // A windowed game (normal title bar) must keep working, whatever launched it, so
            // a decorated window is accepted when the tracked process holds game-like
            // dedicated VRAM. Electron/browser windows stay below that floor.
            var hasGameLikeVram = false;
            if (trackedGamePid > 0 && !hasGameSurface)
            {
                hasGameLikeVram =
                    (GameVramEvidence.GetPeakBytes(trackedGamePid, DateTime.UtcNow) ?? 0) >=
                    GameVramEvidence.ConfirmBytes;
            }

            SetInGame(trackedGamePid > 0 && isGameTarget && (hasGameSurface || hasGameLikeVram));
            if (!hasNativeFps && fpsState == null)
            {
                _targetFpsValue = null;
                _displayedFpsValue = null;
                _displayedFpsInteger = null;
                FpsStatus = "--";
                FrameTimeStatus = "--";
                return;
            }

            if (hasCorrectedFps)
            {
                _targetFpsValue = correctedFpsValue!.Value;
            }
            else if (hasNativeFps)
            {
                _targetFpsValue = nativeFpsValue!.Value;
            }
            else if (int.TryParse(fpsState?.LiveFpsStatus, out var parsedLiveStatus) && parsedLiveStatus > 0)
            {
                _targetFpsValue = parsedLiveStatus;
            }
            else if (int.TryParse(fpsState?.FpsStatus, out var parsedStatus) && parsedStatus > 0)
            {
                _targetFpsValue = parsedStatus;
            }
            else
            {
                _targetFpsValue = null;
            }

            if (!_targetFpsValue.HasValue)
            {
                _displayedFpsValue = null;
                _displayedFpsInteger = null;
                FpsStatus = "--";
                FrameTimeStatus = "--";
                return;
            }

            if (!_displayedFpsValue.HasValue)
            {
                _displayedFpsValue = _targetFpsValue.Value;
            }
            else
            {
                var alpha = _fpsDisplayResponsiveness;
                _displayedFpsValue = (_targetFpsValue.Value * alpha) + (_displayedFpsValue.Value * (1.0 - alpha));
            }

            var targetDisplayValue = (int)Math.Round(_displayedFpsValue.Value);
            if (!_displayedFpsInteger.HasValue)
            {
                _displayedFpsInteger = targetDisplayValue;
            }
            else if (_displayedFpsInteger.Value < targetDisplayValue)
            {
                _displayedFpsInteger++;
            }
            else if (_displayedFpsInteger.Value > targetDisplayValue)
            {
                _displayedFpsInteger--;
            }

            FpsStatus = (_displayedFpsInteger ?? targetDisplayValue).ToString("F0");
            FrameTimeStatus = _targetFpsValue.Value > 0
                ? $"{1000.0 / _targetFpsValue.Value:F1}"
                : "--";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SystemMonitor] FpsTimer_Tick failed: {ex}");
            }
        }

        private static string ReadSharedTextFile(string path)
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        private record NetworkSnapshot(
            string NetworkStatus,
            string DownloadStatus,
            string UploadStatus,
            PingSeverity Severity,
            bool IsHighPing,
            long NewDownload,
            long NewUpload,
            DateTime NewUpdateTime,
            string PingTargetLabel,
            bool IsPingStale);

        protected void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private void SetInGame(bool value)
        {
            if (_inGame == value)
            {
                return;
            }

            _inGame = value;

            // Poll fast only while a game session is active so the overlay stays
            // responsive; idle polling just watches for a game session to begin.
            var interval = value ? ActiveFpsUiPollIntervalMs : IdleFpsUiPollIntervalMs;
            if (_fpsUiPollIntervalMs != interval)
            {
                _fpsUiPollIntervalMs = interval;
                _fpsTimer.Interval = TimeSpan.FromMilliseconds(interval);
            }

            OnPropertyChanged(nameof(IsInGame));
        }

        private void InitializeNetworkStats()
        {
            try
            {
                var stats = GetNetAdapterStatistics();
                _lastDownloadBytes = stats.r;
                _lastUploadBytes = stats.s;
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            _fpsTimer.Stop();
            _fpsTimer.Tick -= FpsTimer_Tick;

            // The telemetry simulation timer is UI-thread bound and must not keep ticking
            // (and stepping simulated counters) after the monitor is disposed.
            _simulationTimer?.Stop();
            try
            {
                _sharedPing.Dispose();
            }
            catch
            {
                // Ignore — best-effort cleanup on shutdown.
            }
        }
    }
}
