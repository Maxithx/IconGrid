using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using IconGrid.Helpers;
using IconGrid.Helpers.Settings;

namespace IconGrid.Helpers.Hardware;

public static partial class HardwareMonitorAgent
{
    private const string AgentMutexName = @"Local\IconGrid.HardwareMonitorAgent";
    // The monitor row UI reads this snapshot every two seconds. Capturing it at
    // 1 Hz keeps the data fresh while halving the sensor-hardware cost.
    private const int SnapshotIntervalMs = 1000;
    // The live snapshot is served from shared memory; the file is only a fallback for the
    // watchdog heartbeat (30 s stale threshold) and for an older launcher build.
    private static readonly TimeSpan SnapshotFileWriteInterval = TimeSpan.FromSeconds(10);
    // The FPS state file is only an overlay/UI handoff, not a frame clock. 10 Hz
    // is more than enough; the previous 2 ms interval wrote ~60 files per second
    // and kept a full CPU core busy even while no game was running.
    private const int FpsStateIntervalMs = 100;
    private const int AtomicWriteRetryCount = 8;
    private const int AtomicWriteRetryDelayMs = 6;
    private const int ForegroundPollIntervalMs = 1000;
    private const int MinimumGameWindowWidth = 960;
    private const int MinimumGameWindowHeight = 540;
    // GPU power saving must not thrash the driver while the user alt-tabs, so a
    // profile switch only happens after the game has stayed unfocused this long.
    private static readonly TimeSpan GpuLimitProfileHysteresis = TimeSpan.FromSeconds(4);

    /// <summary>Afterburner profile reserved for the stock (default) settings.</summary>
    private const int StockAfterburnerProfile = 8;

    // A failed NVML write (permission, unsupported GPU, driver hiccup) is retried
    // at most once a minute instead of every loop iteration.
    private static readonly TimeSpan GpuLimitRetryDelay = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RecentVisibleWindowLaunchGracePeriod = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan StaleVisibleWindowPenaltyAge = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ConfigTargetLaunchGracePeriod = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan NonGameProbeTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NonGameCooldown = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan OrphanGracePeriod = TimeSpan.FromSeconds(5);
    // An agent started without a launcher parent (the "IconGrid Monitor" Task
    // Scheduler task passes no --parent-pid) must not stay alive as an orphan:
    // exit once no launcher process has been present for this long.
    private static readonly TimeSpan LauncherAbsenceGracePeriod = TimeSpan.FromSeconds(60);

    // Diagnostics must never become a busy-loop side effect: candidate traces are
    // emitted at most once per PID per interval instead of once per scan.
    private static readonly TimeSpan LogThrottleInterval = TimeSpan.FromSeconds(30);
    private static readonly object LogThrottleGate = new();
    private static readonly Dictionary<int, DateTime> LastVisibleCandidateLogUtc = new();
    private static readonly Dictionary<int, DateTime> LastStartGateLogUtc = new();

    // Enumerating every visible window and measuring VRAM per candidate is one of
    // the most expensive detection paths. A background game is still detected
    // within a couple of seconds; there is no need to scan every second.
    private static readonly TimeSpan VisibleGameScanInterval = TimeSpan.FromSeconds(2);
    private static readonly object VisibleGameScanGate = new();
    private static DateTime _nextVisibleGameScanUtc = DateTime.MinValue;

    // A sticky game target is held while it is alive (so alt-tab does not retarget).
    // If a DIFFERENT valid foreground game candidate stays stable this long, the
    // sticky target is released — a bad target (e.g. a shell process confirmed
    // through the weak DxgKrnl fallback) must never block the real game forever.
    private static readonly TimeSpan StickyChallengerOverrideDelay = TimeSpan.FromSeconds(20);

    // FPS classification is EVIDENCE-BASED: a process is a game only when the
    // native agent observed application-level presents (DXGI/D3D9) for it. The
    // only name-based exclusion in this pipeline is our own processes — there is
    // deliberately no app blocklist here (see GameProcessClassifier).
    private static readonly string[] IgnoredForegroundProcesses = GameProcessClassifier.SelfProcessNames;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly FpsNormalizerState FpsNormalizer = new();


    private static readonly Launcher.ExternalGameRegistry ExternalGames = new();
    private static Launcher.DisplayResolutionService? _externalDisplayResolution;

    private sealed record VisibleWindowCandidate(int Pid, string ProcessName, long Area, DateTime? StartedAtUtc, int Score);

    public static int Run(string[] args, Action<string>? log = null)
    {
        using var mutex = new Mutex(true, AgentMutexName, out var createdNew);
        if (!createdNew)
        {
            // Another agent instance may still be shutting down (e.g. its parent
            // launcher was force-killed by deploy-test.cmd's taskkill, and it is
            // waiting out OrphanGracePeriod). If we give up immediately here, NO
            // agent remains running until the launcher restarts: the gaming overlay
            // stops showing FPS and the in-game state never updates when a game is
            // launched or closed. Wait for the previous instance to release the
            // mutex instead.
            log?.Invoke("Hardware monitor agent is already running. Waiting for the previous instance to exit...");
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromSeconds(15)))
                {
                    // The previous agent may have been started by the "IconGrid
                    // Monitor" Task Scheduler task, which passes no launcher
                    // shutdown event. Ask it to stop through the well-known
                    // request-stop event and wait for that handover instead of
                    // leaving NO agent at all (which stopped FPS/overlay updates).
                    log?.Invoke("Timed out waiting for the previous hardware monitor agent to release the mutex. Requesting a stop and retrying.");
                    MonitorAgentLifecycle.TrySignalRequestStop(log);
                    if (!mutex.WaitOne(TimeSpan.FromSeconds(15)))
                    {
                        log?.Invoke("Previous hardware monitor agent still holds the mutex after the stop request.");
                        return 0;
                    }
                }
            }
            catch (AbandonedMutexException)
            {
                // Previous instance crashed without releasing the mutex; we now
                // own it and can continue as the active agent.
            }

            log?.Invoke("Previous hardware monitor agent exited; this instance is now the active agent.");
        }

        // Opened only once this instance owns the mutex, so an instance that is
        // still waiting for a takeover never consumes its own stop request.
        using var requestStopEvent = MonitorAgentLifecycle.OpenRequestStopEvent(log);
        MonitorAgentLifecycle.ClearStopRequest(requestStopEvent);
        using var resetFpsEvent = MonitorAgentLifecycle.OpenResetFpsEvent(log);
        using var resetFpsCompletedEvent = MonitorAgentLifecycle.OpenResetFpsCompletedEvent(log);
        var launcherPresence = new LauncherPresenceTracker();

        var parentPid = TryReadParentPid(args);
        var parentStartFileTimeUtc = TryReadParentStartFileTime(args);
        var configManager = new ConfigManager();
        var baseDir = configManager.BaseDirectory;
        var statePath = Path.Combine(baseDir, "monitor-state.json");
        var tempPath = statePath + ".tmp";
        var fpsStatePath = Path.Combine(baseDir, "fps-state.json");
        var fpsTempPath = fpsStatePath + ".tmp";
        var nativeFpsStatePath = Path.Combine(baseDir, "native-fps-state.json");
        // Records the original GPU limits before the first temporary write, so a
        // restarted agent can undo a limit left behind by a crash.
        var gpuRestoreMarkerPath = Path.Combine(baseDir, "gpu-limit-restore.json");
        var gpuStatePath = Path.Combine(baseDir, "gpu-power-saving-state.json");
        var gpuStateTempPath = gpuStatePath + ".tmp";
        using var shutdownEvent = TryOpenShutdownEvent(args, log);

        var config = configManager.LoadConfig();
        if (IsLikelyLauncherConfigTarget(config.FpsTarget))
        {
            config.FpsTarget = new Models.FpsTargetConfig();
        }
        else
        {
            TryClearStaleFpsTargetRuntimeMetadata(config, log);
        }
        var fpsTarget = config.FpsTarget;
        var activeFpsTargetSignature = NativeFpsAgentRunner.CreateTargetSignature(fpsTarget);

        try
        {
            Directory.CreateDirectory(baseDir);
            using var collector = new HardwareSnapshotCollector();
            using var diskCollector = new IconGrid.Helpers.Hardware.Storage.DiskStatusCollector();
            using var nativeFpsAgent = new NativeFpsAgentRunner(nativeFpsStatePath, log);
            using var fpsMeter = new FpsMeter(config.GamingOverlayFpsResponsiveness, log);
            using var gpuLimits = new NvmlGpuLimitController(gpuRestoreMarkerPath, log);
            if (gpuLimits.IsAvailable)
            {
                log?.Invoke(
                    $"GPU power saving ready: {gpuLimits.GpuName}, current {gpuLimits.BaselinePowerLimitMilliwatts / 1000.0:F0} W " +
                    $"(range {gpuLimits.MinPowerLimitMilliwatts / 1000.0:F0}-{gpuLimits.MaxPowerLimitMilliwatts / 1000.0:F0} W), " +
                    $"baseline temp limit {gpuLimits.BaselineTempLimitCelsius} °C, temp limit supported={gpuLimits.TempLimitSupported}.");
            }
            else
            {
                log?.Invoke($"GPU power saving unavailable: {gpuLimits.InitializationError}");
            }

            var afterburner = new AfterburnerProfileController(log);
            log?.Invoke(afterburner.IsAvailable
                ? $"MSI Afterburner integration ready: {afterburner.InstallPath} ({afterburner.ReadProfiles().Count} profile(s))."
                : "MSI Afterburner integration unavailable: MSIAfterburner.exe was not found.");

            var undervoltRequestPath = Path.Combine(baseDir, "gpu-undervolt-request.json");
            var hotspotHistoryClearRequestPath = Path.Combine(baseDir, "hotspot-history-clear.request");
            var currentForegroundGamePid = default(int?);
            var confirmedForegroundGamePid = default(int?);
            var hadConfirmedGameSession = false;
            // Declared here (not with the other loop state below) because the
            // startup bootstrap needs to start the non-game probe timer.
            var currentForegroundPidObservedAtUtc = default(DateTime?);

            int? initialForegroundPid = null;
            if (HasConfiguredTargetIdentity(fpsTarget))
            {
                log?.Invoke("Using configured FPS target at startup; skipping foreground-first bootstrap.");
            }
            else
            {
                initialForegroundPid = TryGetBootstrapGamePid(log);
                if (initialForegroundPid.HasValue)
                {
                    log?.Invoke($"Initial foreground game PID detected: {initialForegroundPid.Value}");
                    currentForegroundGamePid = initialForegroundPid;

                    // Start the non-game probe timer for the bootstrap target too,
                    // so a wrongly-acquired shell/Store process is rejected after
                    // the probe timeout instead of being held forever.
                    currentForegroundPidObservedAtUtc = DateTime.UtcNow;
                }
            }

            // Lazy start: the native FPS worker is overlay infrastructure and must
            // not run (or write state files) until a game session exists.
            var nativeFpsStarted = false;
            if (ShouldStartNativeFpsAgent(initialForegroundPid, fpsTarget, log))
            {
                nativeFpsStarted = nativeFpsAgent.IsAvailable && nativeFpsAgent.Start(parentPid, initialForegroundPid);
            }
            else
            {
                log?.Invoke("Native FPS agent not started: no active game session detected.");
            }

            log?.Invoke($"Hardware monitor agent started. NativeFpsStarted={nativeFpsStarted} ForegroundPid={initialForegroundPid?.ToString() ?? "null"}");

            var nativeFpsLoggedSummary = string.Empty;
            var fpsAgentWatchdog = new FpsAgentWatchdog();
            DateTime? parentMissingSinceUtc = null;
            var foregroundPollCounter = 0;
            var foregroundOverridePid = default(int?);
            var overrideExpiresAtUtc = default(DateTime?);
            var rejectedForegroundPid = default(int?);
            var rejectedForegroundPidCooldownUntilUtc = default(DateTime?);
            var stickyChallengerPid = default(int?);
            var stickyChallengerSinceUtc = default(DateTime?);
            var lastTargetWasForegroundWindow = default(bool?);
            var lastTargetBecameForegroundAtUtc = DateTime.MinValue;
            var gpuLowPowerApplied = false;
            var gpuKnownGamePids = new HashSet<int>();
            var hotspotHistory = HotspotHistoryStore.Load(baseDir);
            var hotspotTrend = new List<HotspotTrendPoint>();
            var lastHotspotTrendUtc = DateTime.MinValue;
            // Timestamp of the last fallback file write (the live snapshot itself is published
            // to shared memory, not the disk).
            var lastSnapshotFileWriteUtc = DateTime.MinValue;
            // Seed the game set immediately instead of waiting for native FPS
            // evidence. Without this, starting IconGrid while Explorer is already
            // focused left the GPU at full speed for ~20 s until the first
            // confirmation arrived (the user then saw it engage only after a
            // window switch).
            if (currentForegroundGamePid.HasValue)
            {
                gpuKnownGamePids.Add(currentForegroundGamePid.Value);
            }

            if (initialForegroundPid.HasValue)
            {
                gpuKnownGamePids.Add(initialForegroundPid.Value);
            }

            SeedKnownGamePidsFromConfiguredTarget(fpsTarget, gpuKnownGamePids);
            var gpuSamples = new GpuPowerSamples();
            var gpuLastAfterburnerProfile = 0;

            // After a restart the agent has no memory of the profile it applied before.
            // If the feature is now switched off, pick the previous profile up so the
            // "restore stock" path can run once instead of leaving it applied forever.
            if (!config.GpuUndervoltEnabled && File.Exists(gpuStatePath))
            {
                try
                {
                    var previousState = JsonSerializer.Deserialize<GpuPowerSavingState>(
                        File.ReadAllText(gpuStatePath), JsonOptions);
                    gpuLastAfterburnerProfile = previousState?.AfterburnerProfile ?? 0;
                }
                catch
                {
                    gpuLastAfterburnerProfile = 0;
                }
            }
            var gpuPendingLowPower = default(bool?);
            var gpuPendingSinceUtc = DateTime.MinValue;
            var gpuNextAttemptUtc = DateTime.MinValue;
            var gpuLastMessage = string.Empty;

            while (true)
            {
                // One failing iteration (a transient LibreHardwareMonitor/NVML/WMI error, a
                // locked state file, ...) must not end the agent: exiting here stops game
                // detection, FPS and the overlay until the launcher's watchdog restarts it.
                try
                {
                var loopStartedTicks = Stopwatch.GetTimestamp();
                if (shutdownEvent?.WaitOne(0) == true)
                {
                    log?.Invoke("Exiting because shutdown event was signaled.");
                    break;
                }

                if (requestStopEvent?.WaitOne(0) == true)
                {
                    log?.Invoke("Exiting because a monitor agent stop was requested.");
                    break;
                }

                // Launcher-requested reset: stop the native worker through the
                // graceful path (it cleans up its ETW session) and drop EVERY
                // cached target. The launcher runs non-elevated, so it cannot kill
                // this worker, and even a kill would just make the watchdog
                // restart it against the same stale PID. Only the agent that owns
                // the worker can reset the pipeline for real.
                if (resetFpsEvent?.WaitOne(0) == true)
                {
                    log?.Invoke(
                        "FPS agent reset requested by the launcher: stopping the native FPS worker and clearing every cached target.");

                    if (nativeFpsStarted)
                    {
                        nativeFpsAgent.Stop();
                        nativeFpsStarted = false;
                    }

                    TryDeleteFile(nativeFpsStatePath, log);

                    currentForegroundGamePid = null;
                    confirmedForegroundGamePid = null;
                    hadConfirmedGameSession = false;
                    foregroundOverridePid = null;
                    overrideExpiresAtUtc = null;
                    currentForegroundPidObservedAtUtc = null;
                    rejectedForegroundPid = null;
                    rejectedForegroundPidCooldownUntilUtc = null;
                    stickyChallengerPid = null;
                    stickyChallengerSinceUtc = null;
                    lastTargetWasForegroundWindow = null;
                    lastTargetBecameForegroundAtUtc = DateTime.MinValue;
                    activeFpsTargetSignature = string.Empty;
                    nativeFpsLoggedSummary = string.Empty;
                    fpsAgentWatchdog.Reset();

                    // Scan the foreground on this iteration instead of waiting up
                    // to a full poll interval.
                    foregroundPollCounter = ForegroundPollIntervalMs / SnapshotIntervalMs;

                    resetFpsEvent.Reset();
                    resetFpsCompletedEvent?.Set();

                    log?.Invoke("FPS agent reset completed; rescanning for a running game.");
                }

                // An agent started without a launcher parent (Task Scheduler) has no
                // parent-liveness check, so it must prove on its own that the app it
                // belongs to still exists.
                if (!parentPid.HasValue && launcherPresence.ShouldExit(LauncherAbsenceGracePeriod, log))
                {
                    break;
                }

                if (!ParentIsAlive(parentPid, parentStartFileTimeUtc))
                {
                    parentMissingSinceUtc ??= DateTime.UtcNow;
                    if (DateTime.UtcNow - parentMissingSinceUtc.Value > OrphanGracePeriod)
                    {
                        log?.Invoke("Exiting because parent has been gone past orphan grace period.");
                        break;
                    }
                }
                else
                {
                    parentMissingSinceUtc = null;
                }

                var latestConfig = configManager.LoadConfig();
                TryClearStaleFpsTargetRuntimeMetadata(latestConfig, log);
                var nativeState = nativeFpsStarted ? nativeFpsAgent.ReadState() : null;
                var nativeFpsWasStarted = nativeFpsStarted;

                // Watchdog: a native worker that is gone, hung, or whose output went
                // stale must never leave the FPS pipeline dead while the tracked game
                // PID stays the same (2026-09-19: 12 minutes with no FPS/overlay after
                // Call of Duty restarted itself).
                if (nativeFpsStarted)
                {
                    var workerExitCode = nativeFpsAgent.TryGetProcessExitCode(out var exitCode)
                        ? exitCode
                        : (int?)null;
                    var restartReason = fpsAgentWatchdog.Evaluate(
                        currentForegroundGamePid,
                        nativeState,
                        workerExitCode,
                        DateTime.UtcNow,
                        out var restartDetail);
                    if (restartReason != FpsAgentRestartReason.None)
                    {
                        log?.Invoke($"FPS agent watchdog: restarting the native FPS worker. Reason={restartReason}. {restartDetail}");
                        nativeFpsStarted = nativeFpsAgent.IsAvailable &&
                                           nativeFpsAgent.Restart(parentPid, nativeFpsAgent.LastForegroundGamePid);
                        fpsAgentWatchdog.OnRestarted(DateTime.UtcNow);
                        nativeState = nativeFpsStarted ? nativeFpsAgent.ReadState() : null;
                    }
                }

                // Poll foreground window every ~1s to detect the current game directly.
                foregroundPollCounter++;
                if (foregroundPollCounter >= ForegroundPollIntervalMs / SnapshotIntervalMs)
                {
                    foregroundPollCounter = 0;
                    TryUpdateForegroundGameTarget(
                        nativeFpsAgent,
                        latestConfig,
                        nativeState,
                        ref activeFpsTargetSignature,
                        ref nativeFpsStarted,
                        ref currentForegroundGamePid,
                        ref confirmedForegroundGamePid,
                        ref hadConfirmedGameSession,
                        ref overrideExpiresAtUtc,
                        ref foregroundOverridePid,
                        ref currentForegroundPidObservedAtUtc,
                        ref rejectedForegroundPid,
                        ref rejectedForegroundPidCooldownUntilUtc,
                        ref stickyChallengerPid,
                        ref stickyChallengerSinceUtc,
                        parentPid,
                        log);
                }

                // While a confirmed game session is alive but the game window is
                // not foreground (for example the user alt-tabbed to a browser),
                // lower the NVIDIA power/temperature limits so the card does not
                // keep running the background render at full power.
                UpdateGpuPowerSaving(
                    gpuLimits,
                    afterburner,
                    latestConfig,
                    confirmedForegroundGamePid,
                    gpuKnownGamePids,
                    gpuSamples,
                    ref gpuLowPowerApplied,
                    ref gpuLastAfterburnerProfile,
                    ref gpuPendingLowPower,
                    ref gpuPendingSinceUtc,
                    ref gpuNextAttemptUtc,
                    ref gpuLastMessage,
                    log);

                // Always publish the GPU state: the settings page mirrors these numbers,
                // and a stale file showed an old power limit after both features were
                // switched off.
                WriteGpuPowerSavingState(
                    gpuStatePath,
                    gpuStateTempPath,
                    BuildGpuPowerSavingState(
                        gpuLimits,
                        latestConfig,
                        gpuLowPowerApplied,
                        gpuKnownGamePids.Count,
                        gpuSamples,
                        afterburner.IsAvailable,
                        gpuLastAfterburnerProfile,
                        gpuLastMessage));

                TryProcessUndervoltRequest(
                    undervoltRequestPath,
                    afterburner,
                    ref gpuLastAfterburnerProfile,
                    ref gpuLastMessage,
                    log);

                // When a session ends, publish one final "--" state immediately so
                // consumers do not wait for the file to go stale.
                if (nativeFpsWasStarted && !nativeFpsStarted)
                {
                    WriteFpsState(fpsStatePath, fpsTempPath, new FpsState
                    {
                        CapturedAtUtc = DateTime.UtcNow,
                        FpsStatus = "--",
                        FpsSource = "FpsMeter",
                        LiveFpsStatus = "--",
                        TrendFpsStatus = "--"
                    });
                    log?.Invoke("Native FPS agent stopped; game session ended and FPS state was reset.");
                }

                // Phase-0 telemetry: log the processes that hold the most dedicated
                // VRAM, even when they have no game-sized window. This is how GPU
                // compute workloads (LLM runtimes, PyTorch/SAM/DINO) become visible
                // in the trace so the classifier can be calibrated against real data.
                GameEvidenceProbe.MaybeLogTopVramProcesses(log, DateTime.UtcNow);

                // Full hardware snapshot (every 500ms)
                var clearHotspotHistoryRequested = File.Exists(hotspotHistoryClearRequestPath);
                if (clearHotspotHistoryRequested)
                {
                    TryDeleteFile(hotspotHistoryClearRequestPath, log);
                    hotspotHistory.Clear();
                    hotspotTrend.Clear();
                    lastHotspotTrendUtc = DateTime.MinValue;
                    log?.Invoke("Hotspot history cleared by the settings page.");
                }

                var snapshot = collector.Capture();
                snapshot.Disks = diskCollector.GetSnapshot().ToList();
                var nativeFpsStatus = nativeState?.FpsStatus;
                var nativeFpsValue = nativeState?.FpsValue;
                var hasNativeFps = nativeFpsValue.HasValue && nativeFpsValue.Value > 0;
                UpdateConfirmedForegroundGamePid(nativeState, ref currentForegroundGamePid, ref confirmedForegroundGamePid, ref hadConfirmedGameSession);

                var hotspotValue = ParseTemperatureValue(snapshot.GpuHotspot);
                if (!clearHotspotHistoryRequested && hotspotValue.HasValue)
                {
                    var edgeValue = ParseTemperatureValue(snapshot.GpuTemp) ?? 0;
                    var activeGameName = ResolveActiveGameName(
                        fpsTarget,
                        nativeState?.TargetProcessName,
                        nativeState?.TargetPid ?? confirmedForegroundGamePid);
                    hotspotHistory.Record(
                        snapshot.CapturedAtUtc,
                        hotspotValue.Value,
                        edgeValue,
                        snapshot.GpuHotspotDeltaC ?? Math.Max(0, hotspotValue.Value - edgeValue),
                        activeGameName,
                        snapshot.GpuClock,
                        snapshot.GpuMemoryClock,
                        snapshot.GpuMemoryUsage,
                        snapshot.GpuPower,
                        snapshot.GpuFan,
                        snapshot.GpuVoltage);

                    if ((snapshot.CapturedAtUtc - lastHotspotTrendUtc).TotalSeconds >= 5)
                    {
                        lastHotspotTrendUtc = snapshot.CapturedAtUtc;
                        hotspotTrend.Add(new HotspotTrendPoint
                        {
                            CapturedAtUtc = snapshot.CapturedAtUtc,
                            HotspotC = hotspotValue.Value,
                            EdgeC = edgeValue
                        });

                        if (hotspotTrend.Count > 240)
                        {
                            hotspotTrend.RemoveRange(0, hotspotTrend.Count - 240);
                        }
                    }
                }

                snapshot.HotspotHistory = hotspotHistory.Top.ToList();
                snapshot.HotspotTrend = hotspotTrend.ToList();

                if (nativeState != null)
                {
                    var summary =
                        $"FPS={nativeState.FpsStatus ?? "--"} Elevated={nativeState.IsElevated} EtwRunning={nativeState.EtwRunning} " +
                        $"Events={nativeState.EtwEventsReceived} ParentPid={nativeState.ParentPid} RootPid={nativeState.RootPid} " +
                        $"TargetPid={nativeState.TargetPid} Target={nativeState.TargetProcessName ?? ""} CandidatePid={nativeState.CandidatePid} " +
                        $"Attempts={nativeState.EtwStartAttemptCount} Failures={nativeState.EtwStartFailureCount} " +
                        $"LastAttempt={nativeState.LastEtwAttemptAtUtc ?? ""} LastLock={nativeState.LastTargetLockAtUtc ?? ""} " +
                        $"DxgKrnlEnabled={nativeState.DxgKrnlEnabled} DxgiEnabled={nativeState.DxgiEnabled} D3D9Enabled={nativeState.D3D9Enabled} " +
                        $"DXGI={nativeState.MatchedDxgiEventCount} D3D9={nativeState.MatchedD3D9EventCount} DXGKRNL={nativeState.MatchedDxgKrnlEventCount} " +
                        $"LastDxgKrnlError={nativeState.LastDxgKrnlError ?? ""} LastDxgiError={nativeState.LastDxgiError ?? ""} LastD3D9Error={nativeState.LastD3D9Error ?? ""} " +
                        $"LastError={nativeState.LastEtwError ?? ""} Error={nativeState.Error ?? ""} Debug={nativeState.DebugMessage ?? ""}";
                    if (!string.Equals(summary, nativeFpsLoggedSummary, StringComparison.Ordinal))
                    {
                        log?.Invoke($"[NativeFpsAgent] {summary}");
                        nativeFpsLoggedSummary = summary;
                    }
                }

                var foregroundProcessPid = TryGetForegroundProcessPid();
                var targetIsForegroundWindow = nativeState?.TargetPid > 0 &&
                                               foregroundProcessPid.HasValue &&
                                               nativeState.TargetPid == foregroundProcessPid.Value;
                if (targetIsForegroundWindow && lastTargetWasForegroundWindow != true)
                {
                    lastTargetBecameForegroundAtUtc = DateTime.UtcNow;
                    FpsNormalizer.ResetBaseline();
                    log?.Invoke("Target regained foreground; resetting FPS spike baseline.");
                }
                lastTargetWasForegroundWindow = targetIsForegroundWindow;

                // When sticky-target is confirmed and the target process is still alive,
                // bypass the spike filter entirely — the signal is trustworthy regardless
                // of foreground status (applies generically to all games).
                var useRawFps = confirmedForegroundGamePid.HasValue &&
                                ProcessIsAlive(confirmedForegroundGamePid.Value);
                double? effectiveFps;
                if (useRawFps && nativeFpsValue.HasValue && nativeFpsValue.Value > 0)
                {
                    effectiveFps = nativeFpsValue.Value;
                }
                else
                {
                    var normalization = FpsNormalizer.Normalize(
                        nativeFpsValue,
                        nativeState,
                        targetIsForegroundWindow,
                        log);
                    effectiveFps = normalization.EffectiveFps;
                }

                if (effectiveFps.HasValue && effectiveFps.Value > 0)
                {
                    fpsMeter.SetStickyHold(false);
                    fpsMeter.SetFps(effectiveFps.Value);
                    snapshot.FpsStatus = Math.Round(effectiveFps.Value).ToString("F0");
                    snapshot.FpsSource = nativeState?.FpsSource ?? "NativeFpsAgent";
                }
                else if (nativeFpsStarted)
                {
                    var holdLastFps = confirmedForegroundGamePid.HasValue &&
                                      ProcessIsAlive(confirmedForegroundGamePid.Value) &&
                                      (nativeState == null || (nativeState.EtwRunning && nativeState.TargetPid > 0));
                    fpsMeter.SetStickyHold(holdLastFps);
                    snapshot.FpsStatus = fpsMeter.GetSnapshot().LiveFpsFormatted;
                    snapshot.FpsSource = "NativeFpsAgent";
                }
                else
                {
                    snapshot.FpsStatus = fpsMeter.GetSnapshot().LiveFpsFormatted;
                    snapshot.FpsSource = "FpsMeter";
                }

                // Write full snapshot to disk
                WriteSnapshot(statePath, tempPath, snapshot, ref lastSnapshotFileWriteUtc);

                // Per-target dedicated VRAM, so it is visible in the trace whether a
                // target is genuinely using the GPU the way a game does. A shell
                // process reports a small figure (or none), a game reports hundreds
                // of MB to GB.
                var targetVramText = "Vram=--";
                if (nativeState?.TargetPid > 0)
                {
                    var targetVram = GpuProcessMemory.TryGetDedicatedUsageBytes(nativeState.TargetPid);
                    if (targetVram.HasValue)
                    {
                        targetVramText = $"Vram={GpuProcessMemory.Format(targetVram.Value)}";
                    }

                    // The classifier uses the peak (a game frees VRAM during
                    // loading/alt-tab), so show it next to the live value.
                    var targetVramPeak = GameVramEvidence.GetPeakBytes(nativeState.TargetPid, DateTime.UtcNow);
                    if (targetVramPeak.HasValue)
                    {
                        targetVramText += $" Peak={GpuProcessMemory.Format(targetVramPeak.Value)}";
                    }
                }

                // Phase-0 telemetry: engine distribution and input-idle for the
                // tracked target, so a terminal/Electron target is distinguishable
                // from a running game in the trace itself.
                var targetEvidenceText = nativeState?.TargetPid > 0
                    ? GameEvidenceProbe.BuildCompact(nativeState.TargetPid, nativeState, DateTime.UtcNow)
                    : string.Empty;

                var snapshotLine = $"Snapshot: FPS={snapshot.FpsStatus} GPU={snapshot.GpuUsagePercent:F1}% Source={snapshot.FpsSource} {targetVramText}";
                if (!string.IsNullOrEmpty(targetEvidenceText))
                {
                    snapshotLine += $" {targetEvidenceText}";
                }

                log?.Invoke(snapshotLine);

                // Publish the FPS handoff at 10 Hz and only while a game session is
                // active. Idle IconGrid must not write state files continuously.
                for (int i = 0; nativeFpsStarted && i < SnapshotIntervalMs / FpsStateIntervalMs; i++)
                {
                    if (shutdownEvent?.WaitOne(0) == true)
                    {
                        goto exit;
                    }

                    if (i % 25 == 0 && !ParentIsAlive(parentPid, parentStartFileTimeUtc))
                    {
                        parentMissingSinceUtc ??= DateTime.UtcNow;
                        if (DateTime.UtcNow - parentMissingSinceUtc.Value > OrphanGracePeriod)
                            goto exit;
                    }
                    else if (i % 25 == 0)
                    {
                        parentMissingSinceUtc = null;
                    }

                    var liveNativeState = nativeFpsStarted ? nativeFpsAgent.ReadState() : null;
                    var liveNativeFpsStatus = liveNativeState?.FpsStatus;
                    var liveNativeFpsValue = liveNativeState?.FpsValue;
                    var hasLiveNativeFps = liveNativeFpsValue.HasValue && liveNativeFpsValue.Value > 0;
                    var liveForegroundProcessPid = TryGetForegroundProcessPid();
                    var liveTargetIsForegroundWindow = liveNativeState?.TargetPid > 0 &&
                                                       liveForegroundProcessPid.HasValue &&
                                                       liveNativeState.TargetPid == liveForegroundProcessPid.Value;
                    if (liveTargetIsForegroundWindow && lastTargetWasForegroundWindow != true)
                    {
                        lastTargetBecameForegroundAtUtc = DateTime.UtcNow;
                        FpsNormalizer.ResetBaseline();
                    }
                    lastTargetWasForegroundWindow = liveTargetIsForegroundWindow;

                    var liveNormalization = FpsNormalizer.Normalize(
                        liveNativeFpsValue,
                        liveNativeState,
                        liveTargetIsForegroundWindow,
                        log: null);
                    var effectiveLiveNativeFps = liveNormalization.EffectiveFps;
                    var hasEffectiveLiveNativeFps = effectiveLiveNativeFps.HasValue && effectiveLiveNativeFps.Value > 0;
                    if (hasEffectiveLiveNativeFps)
                    {
                        fpsMeter.SetFps(effectiveLiveNativeFps!.Value);
                    }

                    var fpsSnapshot = fpsMeter.GetSnapshot();
                    var fpsSource = liveNativeState?.FpsSource ?? snapshot.FpsSource;
                    var fpsStatus = hasEffectiveLiveNativeFps
                        ? Math.Round(effectiveLiveNativeFps!.Value).ToString("F0")
                        : fpsSnapshot.LiveFpsFormatted;
                    var liveFpsValueForState = hasEffectiveLiveNativeFps
                        ? effectiveLiveNativeFps
                        : (fpsSnapshot.LiveFps > 0 ? fpsSnapshot.LiveFps : null);

                    var fpsState = new FpsState
                    {
                        CapturedAtUtc = DateTime.UtcNow,
                        FpsStatus = fpsStatus,
                        FpsSource = fpsSource,
                        LiveFpsStatus = fpsStatus,
                        TrendFpsStatus = fpsSnapshot.SmoothedFpsFormatted,
                        LiveFpsValue = liveFpsValueForState,
                        TrendFpsValue = fpsSnapshot.SmoothedFps > 0 ? fpsSnapshot.SmoothedFps : null
                    };

                    WriteFpsState(fpsStatePath, fpsTempPath, fpsState);
                    Thread.Sleep(FpsStateIntervalMs);
                }

                // The FPS-state loop used to be the only sleep in this loop. With
                // the native agent stopped there is no sleep left, so pace the
                // outer loop explicitly to the snapshot interval.
                var elapsedMs = (long)((Stopwatch.GetTimestamp() - loopStartedTicks) * 1000.0 / Stopwatch.Frequency);
                var remainingMs = SnapshotIntervalMs - elapsedMs;
                if (remainingMs > 0)
                {
                    Thread.Sleep((int)remainingMs);
                }
                }
                catch (Exception ex)
                {
                    log?.Invoke($"Hardware monitor loop iteration failed (continuing): {ex.Message}");
                    try
                    {
                        Thread.Sleep(SnapshotIntervalMs);
                    }
                    catch
                    {
                        // ignore
                    }
                }
            }

exit:
            if (gpuLowPowerApplied && gpuLimits.IsAvailable)
            {
                var restoreResult = gpuLimits.Restore();
                gpuLowPowerApplied = false;
                gpuLastMessage = restoreResult.Message;
                log?.Invoke($"GPU power saving on exit: {restoreResult.Message}");
            }

            if (gpuLimits.IsAvailable)
            {
                WriteGpuPowerSavingState(
                    gpuStatePath,
                    gpuStateTempPath,
                    BuildGpuPowerSavingState(
                        gpuLimits,
                        config,
                        false,
                        gpuKnownGamePids.Count,
                        gpuSamples,
                        afterburner.IsAvailable,
                        gpuLastAfterburnerProfile,
                        gpuLastMessage));
            }

            log?.Invoke("Hardware monitor agent exited gracefully.");
            return 0;
        }
        catch (Exception ex)
        {
            log?.Invoke($"Hardware monitor agent failed: {ex}");
            return -1;
        }
    }


    private static EventWaitHandle? TryOpenShutdownEvent(string[] args, Action<string>? log)
    {
        var eventName = TryReadArgument(args, "--shutdown-event");
        if (string.IsNullOrWhiteSpace(eventName))
            return null;

        try
        {
            return EventWaitHandle.OpenExisting(eventName);
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            log?.Invoke($"Shutdown event was not found: {eventName}");
            return null;
        }
        catch (Exception ex)
        {
            log?.Invoke($"Failed to open shutdown event {eventName}: {ex.Message}");
            return null;
        }
    }

    private static long? TryReadParentStartFileTime(string[] args)
    {
        var value = TryReadArgument(args, "--parent-start-filetime");
        if (long.TryParse(value, out var fileTime) && fileTime > 0)
            return fileTime;
        return null;
    }

    private static int? TryReadParentPid(string[] args)
    {
        var value = TryReadArgument(args, "--parent-pid");
        if (int.TryParse(value, out var pid) && pid > 0)
            return pid;
        return null;
    }

    private static string? TryReadArgument(string[] args, string name)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase))
                return args[index + 1];
        }

        return null;
    }

    private static bool ProcessIsAlive(int pid)
    {
        if (pid <= 0)
            return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Access denied: anti-cheat protected processes (EAC/BattlEye) deny
            // PROCESS_QUERY_INFORMATION even to elevated callers. Access denied is
            // ONLY raised for an existing process with restricted handles — a
            // non-existent PID throws ArgumentException instead. Treat as alive,
            // otherwise the agent thinks the game exited and closes the overlay.
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    // A PID alone is not a reliable liveness check: Windows reuses PIDs, so an
    // orphaned agent could find an unrelated process with "our" parent PID and
    // never exit — leaving an elevated agent and a stale FPS target alive after
    // the launcher was gone. Verify the parent's start time as well.
    private static bool ParentIsAlive(int? parentPid, long? parentStartFileTimeUtc)
    {
        if (!parentPid.HasValue)
            return true;
        try
        {
            using var process = Process.GetProcessById(parentPid.Value);
            if (process.HasExited)
            {
                return false;
            }

            if (parentStartFileTimeUtc is > 0)
            {
                try
                {
                    var actualStartFileTimeUtc = process.StartTime.ToUniversalTime().ToFileTimeUtc();
                    // Tolerate sub-second rounding; PID reuse implies a very
                    // different start time.
                    if (Math.Abs(actualStartFileTimeUtc - parentStartFileTimeUtc.Value) > 20_000_000L)
                    {
                        return false;
                    }
                }
                catch
                {
                    // Start time unavailable (access denied): fall back to PID-only.
                }
            }

            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Same anti-cheat protection as ProcessIsAlive: access denied means
            // the parent process exists but cannot be queried.
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Lazy-start gate for the native FPS worker. The worker is overlay
    /// infrastructure: it publishes FPS through shared memory and writes state
    /// files continuously, so it must only run while a game session exists.
    /// A launcher-provided target is trusted; an externally detected foreground
    /// process must at least not be measurably a non-game (dedicated VRAM below
    /// the not-game floor). Missing VRAM data is never treated as a rejection.
    /// </summary>
    private static bool ShouldStartNativeFpsAgent(
        int? candidatePid,
        Models.FpsTargetConfig? configTarget,
        Action<string>? log)
    {
        if (IsConfiguredTargetAlive(configTarget))
        {
            return true;
        }

        if (!candidatePid.HasValue || candidatePid.Value <= 0)
        {
            return false;
        }

        var verdict = GameVramEvidence.Evaluate(candidatePid.Value, nativeState: null, DateTime.UtcNow, out var detail);
        if (verdict == GameEvidenceVerdict.NotGame)
        {
            LogThrottled(
                log,
                candidatePid.Value,
                isStartGate: true,
                $"Native FPS agent not started for PID {candidatePid.Value}: {detail}.");
            return false;
        }

        LogThrottled(
            log,
            candidatePid.Value,
            isStartGate: true,
            $"Native FPS agent start allowed for PID {candidatePid.Value}: verdict={verdict} ({detail}).");
        return true;
    }

    private static void LogThrottled(Action<string>? log, int pid, bool isStartGate, string message)
    {
        if (log == null)
        {
            return;
        }

        var target = isStartGate ? LastStartGateLogUtc : LastVisibleCandidateLogUtc;
        var now = DateTime.UtcNow;
        lock (LogThrottleGate)
        {
            if (target.TryGetValue(pid, out var last) && now - last < LogThrottleInterval)
            {
                return;
            }

            target[pid] = now;

            if (target.Count > 256)
            {
                var stale = new List<int>();
                foreach (var pair in target)
                {
                    if (now - pair.Value > LogThrottleInterval * 4)
                    {
                        stale.Add(pair.Key);
                    }
                }

                foreach (var key in stale)
                {
                    target.Remove(key);
                }
            }
        }

        log(message);
    }

    private static double? ParseTemperatureValue(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (char.IsDigit(character) || character == '.' || character == ',')
            {
                builder.Append(character == ',' ? '.' : character);
            }
        }

        return double.TryParse(
            builder.ToString(),
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var value) && value > 0
            ? value
            : null;
    }

    private static string? ResolveActiveGameName(
        Models.FpsTargetConfig? target,
        string? targetProcessName,
        int? processId)
    {
        if (processId is > 0 && !string.IsNullOrWhiteSpace(target?.DisplayName))
        {
            return target.DisplayName;
        }

        if (!string.IsNullOrWhiteSpace(targetProcessName))
        {
            return targetProcessName;
        }

        if (processId is > 0)
        {
            try
            {
                using var process = Process.GetProcessById(processId.Value);
                return process.ProcessName;
            }
            catch
            {
            }
        }

        return null;
    }

    private static void WriteSnapshot(string statePath, string tempPath, HardwareMonitorSnapshot snapshot,
        ref DateTime lastFileWriteUtc)
    {
        var json = JsonSerializer.Serialize(snapshot, JsonOptions);

        // The live snapshot goes to shared memory (RAM only). The file is a slow fallback so
        // the watchdog heartbeat and an older launcher build keep working: rewriting 32 KB
        // every second was ~2.7 GB of disk writes per day.
        MonitorStateChannel.Publish(json, snapshot.CapturedAtUtc);

        var now = DateTime.UtcNow;
        if (lastFileWriteUtc != DateTime.MinValue && now - lastFileWriteUtc < SnapshotFileWriteInterval)
        {
            return;
        }

        lastFileWriteUtc = now;
        File.WriteAllText(tempPath, json);
        MoveWithRetry(tempPath, statePath);
    }

    private static void WriteFpsState(string statePath, string tempPath, FpsState state)
    {
        var json = JsonSerializer.Serialize(state, JsonOptions);
        File.WriteAllText(tempPath, json);
        MoveWithRetry(tempPath, statePath);
    }

    private static void MoveWithRetry(string tempPath, string statePath)
    {
        for (var attempt = 0; attempt < AtomicWriteRetryCount; attempt++)
        {
            try
            {
                File.Move(tempPath, statePath, overwrite: true);
                return;
            }
            catch (UnauthorizedAccessException)
            {
                if (attempt < AtomicWriteRetryCount - 1)
                    Thread.Sleep(AtomicWriteRetryDelayMs);
            }
            catch (IOException)
            {
                if (attempt < AtomicWriteRetryCount - 1)
                    Thread.Sleep(AtomicWriteRetryDelayMs);
            }
        }

        // Best-effort final attempt — native agent may be writing simultaneously.
        // Never throw — failing to write state files must not crash the monitor loop.
        try { File.Move(tempPath, statePath, overwrite: true); }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
    }
}

