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
    /// <summary>
    /// Polls the foreground window PID. If it changes to a new game process,
    /// restarts the native FPS agent with the new foreground PID.
    /// Also checks if the config target process is still alive; if not, falls back to foreground detection.
    /// </summary>
    private static void TryUpdateForegroundGameTarget(
        NativeFpsAgentRunner nativeFpsAgent,
        Models.ConfigModel config,
        NativeFpsAgentState? nativeState,
        ref string activeFpsTargetSignature,
        ref bool nativeFpsStarted,
        ref int? currentForegroundGamePid,
        ref int? confirmedForegroundGamePid,
        ref bool hadConfirmedGameSession,
        ref DateTime? overrideExpiresAtUtc,
        ref int? foregroundOverridePid,
        ref DateTime? currentForegroundPidObservedAtUtc,
        ref int? rejectedForegroundPid,
        ref DateTime? rejectedForegroundPidCooldownUntilUtc,
        ref int? stickyChallengerPid,
        ref DateTime? stickyChallengerSinceUtc,
        int? parentPid,
        Action<string>? log)
    {
        if (confirmedForegroundGamePid.HasValue && !ProcessIsAlive(confirmedForegroundGamePid.Value))
        {
            log?.Invoke($"Confirmed game PID {confirmedForegroundGamePid.Value} exited. Clearing confirmation.");
            confirmedForegroundGamePid = null;

            var currentTargetAlive = currentForegroundGamePid.HasValue &&
                                     ProcessIsAlive(currentForegroundGamePid.Value);
            if (!currentTargetAlive && !IsConfiguredTargetAlive(config.FpsTarget) && nativeFpsStarted)
            {
                nativeFpsAgent.Stop();
                nativeFpsStarted = false;
                log?.Invoke("Native FPS agent stopped because no game session is active.");
            }
        }

        if (rejectedForegroundPidCooldownUntilUtc.HasValue &&
            DateTime.UtcNow >= rejectedForegroundPidCooldownUntilUtc.Value)
        {
            rejectedForegroundPid = null;
            rejectedForegroundPidCooldownUntilUtc = null;
        }

        var configTarget = config.FpsTarget;
        var configTargetIsAuthoritative = IsConfiguredTargetAuthoritative(configTarget, nativeState);
        if (configTargetIsAuthoritative)
        {
            var configTargetSignature = NativeFpsAgentRunner.CreateTargetSignature(configTarget);
            var configTargetChanged = !string.Equals(
                configTargetSignature,
                activeFpsTargetSignature,
                StringComparison.Ordinal);
            var nativeOwnsConfigTarget = nativeState != null &&
                                         nativeState.TargetPid > 0 &&
                                         MatchesConfigTargetProcess(configTarget!, nativeState.TargetPid);

            if (nativeOwnsConfigTarget)
            {
                if (currentForegroundGamePid != nativeState!.TargetPid)
                {
                    log?.Invoke($"Locked config target is active on PID {nativeState.TargetPid}. Suppressing foreground retarget.");
                }

                currentForegroundGamePid = nativeState.TargetPid;
                confirmedForegroundGamePid = nativeState.TargetPid;
                hadConfirmedGameSession = true;
                currentForegroundPidObservedAtUtc = null;
            }

            // Even when the config-target owns the native agent, still auto-register
            // any NEW foreground game that doesn't match the config-target. This covers
            // the case where PathOfExile.exe is the stale config-target from a previous
            // session, but the user starts COD from Battle.net — we want COD to show up
            // on the Game Resolution page.
            AttemptExternalGameRegistration(nativeState, log);

            if (nativeFpsStarted &&
                (nativeOwnsConfigTarget ||
                 (!configTargetChanged && (nativeState == null || nativeState.TargetPid == 0))))
            {
                return;
            }

            // When the native agent has locked onto a DIFFERENT process than the
            // stale config target (e.g. the user started COD externally), pass
            // that PID as the foreground game so the agent locks onto it for FPS.
            //
            // BUT never do that while the config target (the game IconGrid just
            // launched) is still alive. NativeFpsAgentRunner gives --root-pid
            // priority and then OMITS the config target and --trusted-launch, so a
            // stale target such as explorer.exe made the agent follow the desktop
            // instead of the launched game. Explorer's DXGI presents then kept
            // IsInGame alive, so GameExited never fired and the launcher stayed in
            // hide mode after the game closed (trace 2026-10-17 19:24-19:25:
            // Target=explorer.exe while Path of Exile was running).
            int? externalForegroundPid = null;
            if (!IsConfiguredTargetAlive(configTarget))
            {
                externalForegroundPid = nativeState?.TargetPid > 0 ? nativeState.TargetPid : null;
            }

            log?.Invoke($"Configured FPS target changed or does not own the native agent. Restarting in config-first mode. TargetExe={configTarget?.ExecutableName ?? "null"} TargetPath={configTarget?.ResolvedExecutablePath ?? "null"} RootPid={configTarget?.RootProcessId?.ToString() ?? "null"} RootStartFileTime={configTarget?.RootProcessStartFileTimeUtc?.ToString() ?? "null"} CurrentForegroundPid={currentForegroundGamePid?.ToString() ?? "null"} NativeTargetPid={nativeState?.TargetPid.ToString() ?? "null"} ExternalForegroundPid={externalForegroundPid?.ToString() ?? "null"}");
            activeFpsTargetSignature = configTargetSignature;
            currentForegroundGamePid = externalForegroundPid;
            confirmedForegroundGamePid = null;
            foregroundOverridePid = null;
            currentForegroundPidObservedAtUtc = null;
            if (IsConfiguredTargetAlive(configTarget) ||
                (externalForegroundPid.HasValue &&
                 ShouldStartNativeFpsAgent(externalForegroundPid, configTarget: null, log)))
            {
                nativeFpsStarted = nativeFpsAgent.IsAvailable &&
                                   nativeFpsAgent.Restart(parentPid, foregroundGamePid: externalForegroundPid);
            }
            else if (nativeFpsStarted)
            {
                nativeFpsAgent.Stop();
                nativeFpsStarted = false;
                log?.Invoke("Native FPS agent stopped: the configured target is not running.");
            }
            return;
        }

        // A wrong sticky target (a shell/Store process acquired through a stray
        // frame event) must never block the real game. Before honouring the
        // "current target is still owned" short-circuit below, re-evaluate the
        // foreground window: when a DIFFERENT valid game candidate stays stable
        // for the override delay, release the current target so the real game is
        // acquired on the retarget step. This is deliberately checked here and
        // NOT after the short-circuit, otherwise it would be unreachable while a
        // bad target is still alive — which is exactly how a locked Command
        // Palette process blocked COD from ever being detected.
        var stickyTargetConfirmed = confirmedForegroundGamePid.HasValue &&
                                    currentForegroundGamePid == confirmedForegroundGamePid &&
                                    ProcessIsAlive(confirmedForegroundGamePid.Value);
        if (stickyTargetConfirmed)
        {
            var observedChallengerPid = TryGetForegroundGamePid(log);
            if (observedChallengerPid.HasValue && observedChallengerPid.Value != currentForegroundGamePid!.Value)
            {
                if (stickyChallengerPid != observedChallengerPid.Value)
                {
                    stickyChallengerPid = observedChallengerPid.Value;
                    stickyChallengerSinceUtc = DateTime.UtcNow;
                }

                var challengerStableFor = stickyChallengerSinceUtc.HasValue
                    ? DateTime.UtcNow - stickyChallengerSinceUtc.Value
                    : TimeSpan.Zero;

                if (challengerStableFor >= StickyChallengerOverrideDelay)
                {
                    log?.Invoke(
                        $"Releasing sticky game target PID {currentForegroundGamePid.Value} after {challengerStableFor.TotalSeconds:F0}s: foreground PID {observedChallengerPid.Value} is a stable challenger. Retargeting.");
                    currentForegroundGamePid = null;
                    confirmedForegroundGamePid = null;
                    stickyChallengerPid = null;
                    stickyChallengerSinceUtc = null;
                    currentForegroundPidObservedAtUtc = null;
                    if (nativeFpsStarted)
                    {
                        nativeFpsAgent.Stop();
                        log?.Invoke("Native FPS agent stopped for retargeting.");
                    }
                    nativeFpsStarted = false;
                }
                else
                {
                    log?.Invoke(
                        $"Ignoring foreground PID {observedChallengerPid.Value} because sticky game target PID {currentForegroundGamePid.Value} is still alive ({challengerStableFor.TotalSeconds:F0}s/{StickyChallengerOverrideDelay.TotalSeconds:F0}s).");
                }
            }
            else
            {
                stickyChallengerPid = null;
                stickyChallengerSinceUtc = null;
            }
        }

        if (currentForegroundGamePid.HasValue &&
            ProcessIsAlive(currentForegroundGamePid.Value) &&
            IsCurrentTargetStillOwned(currentForegroundGamePid, confirmedForegroundGamePid, nativeState))
        {
            return;
        }

        if (currentForegroundGamePid.HasValue &&
            ProcessIsAlive(currentForegroundGamePid.Value) &&
            currentForegroundPidObservedAtUtc.HasValue &&
            DateTime.UtcNow - currentForegroundPidObservedAtUtc.Value >= NonGameProbeTimeout &&
            nativeState != null &&
            GameVramEvidence.IsMeasurablyNotGame(currentForegroundGamePid.Value, nativeState, DateTime.UtcNow, out var rejectionDetail))
        {
            rejectedForegroundPid = currentForegroundGamePid.Value;
            rejectedForegroundPidCooldownUntilUtc = DateTime.UtcNow.Add(NonGameCooldown);
            log?.Invoke(
                $"Rejecting foreground PID {currentForegroundGamePid.Value} as a non-game after the probe window: {rejectionDetail}. Cooldown until {rejectedForegroundPidCooldownUntilUtc.Value:HH:mm:ss}.");
            currentForegroundGamePid = null;
            currentForegroundPidObservedAtUtc = null;
            foregroundOverridePid = null;
            if (nativeFpsStarted)
            {
                nativeFpsAgent.Stop();
                log?.Invoke("Native FPS agent stopped after the foreground candidate was rejected as a non-game.");
            }
            nativeFpsStarted = false;
        }
        else if (currentForegroundGamePid.HasValue &&
                 ProcessIsAlive(currentForegroundGamePid.Value) &&
                 currentForegroundPidObservedAtUtc.HasValue &&
                 DateTime.UtcNow - currentForegroundPidObservedAtUtc.Value >= NonGameProbeTimeout &&
                 nativeState == null)
        {
            log?.Invoke(
                $"Skipping non-game rejection for PID {currentForegroundGamePid.Value} because native FPS state was unavailable during probe timeout.");
        }

        var newForegroundPid = TryGetForegroundGamePid(log);

        // The visible-window fallback also runs as a challenger while a target WITHOUT
        // game evidence is held, so a running background game always gets the target
        // back on its own instead of requiring an IconGrid restart or an FPS-agent
        // reset.
        if (!newForegroundPid.HasValue &&
            (!currentForegroundGamePid.HasValue || !HasAcquisitionEvidence(nativeState)))
        {
            newForegroundPid = TryGetVisibleGamePidFallback(log);
            if (newForegroundPid.HasValue)
            {
                log?.Invoke($"Using visible-game fallback PID {newForegroundPid.Value} because no direct foreground game PID was available.");
            }
        }

        if (newForegroundPid.HasValue &&
            rejectedForegroundPid.HasValue &&
            rejectedForegroundPidCooldownUntilUtc.HasValue &&
            newForegroundPid.Value == rejectedForegroundPid.Value &&
            DateTime.UtcNow < rejectedForegroundPidCooldownUntilUtc.Value)
        {
            log?.Invoke(
                $"Ignoring foreground PID {newForegroundPid.Value} because it is on non-game cooldown until {rejectedForegroundPidCooldownUntilUtc.Value:HH:mm:ss}.");
            newForegroundPid = null;
        }

        if (!newForegroundPid.HasValue && currentForegroundGamePid.HasValue)
        {
            // Sticky-target: Foreground is no longer a game (e.g., user alt-tabbed or clicked overlay).
            // Do NOT restart — keep tracking the existing game PID.
            // Only restart if the game process actually exited.
            log?.Invoke($"Sticky-target: no game foreground detected. Holding current game PID {currentForegroundGamePid.Value}. NativeTargetPid={nativeState?.TargetPid.ToString() ?? "null"} EtwRunning={nativeState?.EtwRunning.ToString() ?? "null"}");
            if (!ProcessIsAlive(currentForegroundGamePid.Value))
            {
                log?.Invoke($"Current game PID {currentForegroundGamePid.Value} has exited. Clearing.");
                currentForegroundGamePid = null;
                confirmedForegroundGamePid = null;
                foregroundOverridePid = null;
                currentForegroundPidObservedAtUtc = null;
                if (nativeFpsStarted)
                {
                    nativeFpsAgent.Stop();
                    log?.Invoke("Native FPS agent stopped because the game process exited.");
                }
                nativeFpsStarted = false;
            }
            return;
        }

        if (newForegroundPid.HasValue && newForegroundPid != currentForegroundGamePid)
        {
            // Do not start the overlay pipeline for a process without any game
            // evidence. The gate logs (throttled) why the candidate was rejected.
            if (!ShouldStartNativeFpsAgent(newForegroundPid, configTarget: null, log))
            {
                return;
            }

            log?.Invoke($"Foreground game PID changed from {currentForegroundGamePid?.ToString() ?? "null"} to {newForegroundPid.Value}. Starting native FPS agent.");
            currentForegroundGamePid = newForegroundPid;
            foregroundOverridePid = newForegroundPid;
            currentForegroundPidObservedAtUtc = DateTime.UtcNow;
            overrideExpiresAtUtc = DateTime.UtcNow.AddSeconds(30);
            // NOTE: foregroundOverridePid/overrideExpiresAtUtc are diagnostic only; nothing
            // compares overrideExpiresAtUtc against the clock, so the log must not promise an
            // expiry that never happens.
            log?.Invoke($"Foreground override activated for PID {newForegroundPid.Value} (logged timestamp {overrideExpiresAtUtc.Value:HH:mm:ss}).");

            // Do NOT auto-register here: at this point the native FPS agent has
            // not yet been restarted on this PID, so there is no ETW evidence.
            // Registration happens via AttemptExternalGameRegistration in the
            // snapshot loop once the agent confirms GPU present events — this is
            // the permanent anti-false-positive guard.

            // Check if this external game has a saved resolution — if so,
            // switch to it now so the player doesn't need to open the settings
            // page manually before every external launch.
            TryApplyExternalGameResolution(newForegroundPid.Value, log);

            nativeFpsStarted = nativeFpsAgent.IsAvailable && nativeFpsAgent.Restart(parentPid, newForegroundPid);
        }
    }

    private static void UpdateConfirmedForegroundGamePid(
        NativeFpsAgentState? nativeState,
        ref int? currentForegroundGamePid,
        ref int? confirmedForegroundGamePid,
        ref bool hadConfirmedGameSession)
    {
        if (!currentForegroundGamePid.HasValue || nativeState == null)
        {
            return;
        }

        if (!IsStickyTargetConfirmed(currentForegroundGamePid, nativeState))
        {
            return;
        }

        confirmedForegroundGamePid = currentForegroundGamePid;
        hadConfirmedGameSession = true;
    }

    /// <summary>
    /// True when the native FPS agent reports USABLE frame-render evidence for a
    /// target — i.e. the process is genuinely rendering through a graphics API,
    /// not just producing the occasional system/kernel present event.
    ///
    /// A single DXGKRNL present event is deliberately NOT treated as a game signal.
    /// Non-rendering foreground processes (Windows Search's SearchHost, shell
    /// overlays, etc.) can occasionally emit one coarse kernel present event while
    /// producing zero usable frames. Confirming those as "games" let them become
    /// sticky targets that then blocked the real game from ever being acquired
    /// (the launcher stayed in-game on SearchHost.exe for hours, so the gaming
    /// overlay never appeared for the actual game when it started later).
    ///
    /// We confirm only on real, sustained render evidence:
    ///   - a usable FPS value, or
    ///   - at least two app-present (DXGI/D3D9) events in the rolling window, or
    ///   - at least two DXGKRNL present events (the native DxgKrnl fallback only
    ///     reports a frame rate once it has >=2 samples at >=20fps).
    /// This makes detection evidence-based and independent of any process-name
    /// blacklist.
    /// </summary>
    private static bool HasUsableFrameSignal(NativeFpsAgentState? nativeState)
    {
        // Delegated to the shared classifier so the "what counts as a game
        // signal" rule is defined in exactly one place.
        return GameProcessClassifier.IsGameEvidence(nativeState);
    }

    /// <summary>
    /// Evidence required to ACQUIRE/CONFIRM a target (as opposed to merely
    /// displaying a frame rate): dedicated VRAM (peak) or application-level
    /// DXGI/D3D9 presents. The rule itself lives in
    /// <see cref="GameVramEvidence"/>, so detection behavior is defined in exactly
    /// one place and needs no process-name or installation-path list.
    /// </summary>
    private static bool HasAcquisitionEvidence(NativeFpsAgentState? nativeState)
    {
        if (nativeState == null)
        {
            return false;
        }

        return GameVramEvidence.Evaluate(nativeState.TargetPid, nativeState, DateTime.UtcNow, out _) ==
               GameEvidenceVerdict.Game;
    }

    private static bool IsStickyTargetConfirmed(int? currentForegroundGamePid, NativeFpsAgentState? nativeState)
    {
        if (!currentForegroundGamePid.HasValue || nativeState == null)
        {
            return false;
        }

        // Never confirm our own process as the game target. Everything else is
        // decided by evidence (dedicated VRAM / application-level presents), never
        // by a process-name or installation-path list.
        if (GameProcessClassifier.IsSelfProcessName(nativeState.TargetProcessName))
        {
            return false;
        }

        if (nativeState.TargetPid != currentForegroundGamePid.Value)
        {
            return false;
        }

        return HasAcquisitionEvidence(nativeState);
    }

    private static bool IsCurrentTargetStillOwned(
        int? currentForegroundGamePid,
        int? confirmedForegroundGamePid,
        NativeFpsAgentState? nativeState)
    {
        if (!currentForegroundGamePid.HasValue || nativeState == null)
        {
            return false;
        }

        if (nativeState.TargetPid != currentForegroundGamePid.Value)
        {
            return false;
        }

        if (HasAcquisitionEvidence(nativeState))
        {
            return true;
        }

        // A previously-confirmed target that is merely paused (brief render stop)
        // stays owned as long as ETW is still running, so the overlay does not flap
        // during menu/cutscene dips.
        return confirmedForegroundGamePid.HasValue &&
               confirmedForegroundGamePid.Value == currentForegroundGamePid.Value &&
               nativeState.EtwRunning;
    }

    private static bool HasNativeGameSignal(NativeFpsAgentState? nativeState)
    {
        if (nativeState == null)
        {
            return false;
        }

        if (nativeState.TargetPid > 0)
        {
            return true;
        }

        return HasUsableFrameSignal(nativeState);
    }

    /// <summary>
    /// When a config-target is authoritative but the ACTUAL foreground window
    /// belongs to a DIFFERENT process (e.g. PathOfExile.exe config-target, but
    /// COD started from Battle.net), register the foreground process so
    /// GameResolutionPage can show it.
    /// </summary>
    private static void AttemptExternalGameRegistration(NativeFpsAgentState? nativeState, Action<string>? log)
    {
        // Prioritize the native agent's TargetPid — it's the process the agent
        // has actually locked onto (e.g. cod22-cod.exe after COD fully starts).
        // Fall back to foreground PID only when the agent has no target.
        if (nativeState?.TargetPid > 0)
        {
            TryAutoRegisterExternalGame(nativeState.TargetPid, nativeState, log);
        }
        else
        {
            var foregroundPid = TryGetForegroundProcessPid();
            if (foregroundPid.HasValue)
            {
                TryAutoRegisterExternalGame(foregroundPid.Value, nativeState, log);
            }
        }
    }

    /// <summary>
    /// Auto-registers an external game (started outside IconGrid) so
    /// GameResolutionPage can show it. Only called when foreground detection
    /// discovers a new game PID that is NOT already in the user's shortcut list.
    ///
    /// PERMANENT anti-false-positive guard: a process is only registered when
    /// the native FPS agent observed trustworthy game evidence for this PID AND
    /// the process is not a Windows system/shell program. DXGI/D3D9 application
    /// presents are strong evidence; the coarse DxgKrnl kernel fallback is weak
    /// (shell apps can emit a stray kernel present), so it is only accepted for
    /// processes that are not Windows system programs. This keeps taskmgr,
    /// TextInputHost, LockApp, SearchHost, Discord, WindowsTerminal etc. out of
    /// the external-games list while still registering real games.
    /// </summary>
    private static void TryAutoRegisterExternalGame(int pid, NativeFpsAgentState? nativeState, Action<string>? log)
    {
        if (nativeState == null || nativeState.TargetPid != pid)
            return;

        var hasTrustworthyEvidence = HasAcquisitionEvidence(nativeState);
        var isNonGameProcess = GameProcessClassifier.IsSelfProcessName(nativeState.TargetProcessName);
        if (!hasTrustworthyEvidence || isNonGameProcess)
        {
            log?.Invoke($"Skipping external game registration for PID {pid}: no trustworthy game evidence (anti-false-positive guard).");
            return;
        }

        try
        {
            using var process = Process.GetProcessById(pid);

            string? path = null;
            try
            {
                path = process.MainModule?.FileName;
            }
            catch
            {
                // Process.MainModule is unavailable for UWP/GamePass/AppContainer
                // processes (e.g. cod22-cod.exe). Use the process name as a
                // fallback identifier.
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                // Fallback: use the process name as a synthetic path identifier
                // for UWP/GamePass games where MainModule is blocked.
                var processName = process.ProcessName;
                if (string.IsNullOrWhiteSpace(processName))
                    return;

                // Ensure .exe suffix for consistency with normal paths.
                if (!processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    processName += ".exe";

                path = processName;
            }

            if (ExternalGames.TryRegister(path))
            {
                log?.Invoke($"Auto-registered external game: {Path.GetFileName(path)} at {path}");
            }
        }
        catch
        {
            // Non-critical — external game registration is best-effort.
        }
    }

    /// <summary>
    /// Applies a saved GameResolution for an external game when it is
    /// first detected via foreground polling. Uses the same
    /// DisplayResolutionService pipeline as regular IconGrid shortcuts.
    /// </summary>
    private static void TryApplyExternalGameResolution(int pid, Action<string>? log)
    {
        try
        {
            using var process = Process.GetProcessById(pid);

            // Resolve the external game key the same way TryAutoRegisterExternalGame
            // stores it: use MainModule.FileName first, fall back to process name
            // for UWP/GamePass/AppContainer processes where MainModule is blocked.
            string? pathKey = null;
            try
            {
                pathKey = process.MainModule?.FileName;
            }
            catch
            {
                // MainModule unavailable (UWP/GamePass).
            }

            if (string.IsNullOrWhiteSpace(pathKey))
            {
                pathKey = process.ProcessName;
                if (string.IsNullOrWhiteSpace(pathKey))
                    return;

                // Match the .exe suffix convention used by TryAutoRegisterExternalGame
                // so the lookup key matches the stored entry.
                if (!pathKey.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    pathKey += ".exe";
            }

            var resolution = ExternalGames.GetResolution(pathKey);
            if (string.IsNullOrWhiteSpace(resolution))
                return;

            var parsed = Launcher.DisplayResolutionService.ParseResolution(resolution);
            if (parsed == null)
                return;

            _externalDisplayResolution ??= new Launcher.DisplayResolutionService();
            if (_externalDisplayResolution.TrySetResolution(parsed.Value.Width, parsed.Value.Height))
            {
                _externalDisplayResolution.AttachPendingResolution(pid);
                _externalDisplayResolution.WatchProcess(pid);
                log?.Invoke($"Applied external game resolution {resolution} for {Path.GetFileName(pathKey)} (PID={pid})");
            }
        }
        catch
        {
            // Non-critical — resolution switching is best-effort.
        }
    }

    private static int? TryGetCompatibleConfigForegroundPid(
        Models.FpsTargetConfig configTarget,
        Action<string>? log)
    {
        if (IsLikelyLauncherConfigTarget(configTarget))
        {
            return null;
        }

        var foregroundPid = TryGetForegroundGamePid(log);
        if (!foregroundPid.HasValue)
        {
            return null;
        }

        try
        {
            using var process = Process.GetProcessById(foregroundPid.Value);
            var foregroundProcessName = process.ProcessName;
            var foregroundExecutableName = Path.GetFileNameWithoutExtension(configTarget.ExecutableName ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(foregroundExecutableName) &&
                string.Equals(foregroundProcessName, foregroundExecutableName, StringComparison.OrdinalIgnoreCase))
            {
                return foregroundPid.Value;
            }

            var mainModulePath = process.MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(mainModulePath))
            {
                if (!string.IsNullOrWhiteSpace(configTarget.ResolvedExecutablePath) &&
                    string.Equals(
                        Path.GetFullPath(mainModulePath),
                        Path.GetFullPath(configTarget.ResolvedExecutablePath),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return foregroundPid.Value;
                }

                var processDirectory = Path.GetDirectoryName(mainModulePath);
                if (!string.IsNullOrWhiteSpace(processDirectory) &&
                    !string.IsNullOrWhiteSpace(configTarget.WorkingDirectory) &&
                    string.Equals(
                        Path.GetFullPath(processDirectory),
                        Path.GetFullPath(configTarget.WorkingDirectory),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return foregroundPid.Value;
                }
            }
        }
        catch
        {
        }

        return null;
    }

}
