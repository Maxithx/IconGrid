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
    /// Applies or restores the temporary GPU power/temperature profile based on
    /// the persisted opt-in setting and on whether the tracked game session is
    /// currently in the foreground. A short hysteresis prevents driver thrash
    /// while alt-tabbing.
    /// </summary>
    private static void UpdateGpuPowerSaving(
        NvmlGpuLimitController gpuLimits,
        AfterburnerProfileController? afterburner,
        Models.ConfigModel config,
        int? confirmedGamePid,
        HashSet<int> knownGamePids,
        GpuPowerSamples samples,
        ref bool lowPowerApplied,
        ref int lastAfterburnerProfile,
        ref bool? pendingLowPower,
        ref DateTime pendingSinceUtc,
        ref DateTime nextAttemptUtc,
        ref string lastMessage,
        Action<string>? log)
    {
        if (!gpuLimits.IsAvailable)
        {
            lastMessage = gpuLimits.InitializationError ?? "NVML is not available.";
            return;
        }

        // Remember every PID that was once confirmed as the running game, so an
        // alt-tab to a browser (where the FPS pipeline may later retarget to the
        // browser) does not make us lose track of the game that is still running
        // in the background. Dead PIDs are pruned every loop.
        if (confirmedGamePid.HasValue)
        {
            knownGamePids.Add(confirmedGamePid.Value);
        }

        knownGamePids.RemoveWhere(pid => !ProcessIsAlive(pid));

        // Sample the card every loop (independent of the hysteresis/back-off below)
        // so the settings page can show live numbers and the last reading taken
        // with and without the game window in focus.
        var foregroundPid = TryGetForegroundProcessPid();
        var anyGameAlive = knownGamePids.Count > 0;
        var gameIsForeground = foregroundPid.HasValue && knownGamePids.Contains(foregroundPid.Value);
        if (anyGameAlive)
        {
            samples.Record(gameIsForeground, gpuLimits.ReadStatus());
        }

        // MSI Afterburner integration (opt-in): Afterburner owns the signed driver
        // that can write the voltage/frequency curve, which no public API (NVML or
        // NVAPI) exposes. IconGrid therefore switches Afterburner profiles instead of
        // touching the GPU itself: the game profile while a game session is running,
        // the idle profile (if configured) when it ends. A profile switch restarts
        // Afterburner, so this happens on session transitions only — never on alt-tab.
        if (config.GpuUndervoltEnabled && afterburner != null && afterburner.IsAvailable)
        {
            var desiredProfile = anyGameAlive
                ? config.GpuUndervoltGameProfile
                : config.GpuUndervoltIdleProfile;

            if (desiredProfile > 0 && desiredProfile != lastAfterburnerProfile)
            {
                var afterburnerResult = afterburner.Apply(desiredProfile, ref lastAfterburnerProfile);
                if (afterburnerResult.Changed)
                {
                    // A profile switch restarts Afterburner and resets NVML locked
                    // clocks, so the background clock cap must be written again.
                    gpuLimits.InvalidateClockLimit();
                    lastMessage = afterburnerResult.Message;
                    log?.Invoke(afterburnerResult.Message);
                }
                else if (!afterburnerResult.Success)
                {
                    log?.Invoke($"GPU undervolt: {afterburnerResult.Message}");
                }
            }
        }
        else if (!config.GpuUndervoltEnabled &&
                 afterburner != null &&
                 afterburner.IsAvailable &&
                 lastAfterburnerProfile > 0 &&
                 lastAfterburnerProfile != StockAfterburnerProfile)
        {
            // The feature was switched off: hand the card back at stock instead of
            // leaving the undervolt/power-limited profile applied by the driver.
            var stockResult = afterburner.WriteStockProfile(StockAfterburnerProfile);
            if (!stockResult.Success)
            {
                log?.Invoke($"GPU undervolt: {stockResult.Message}");
            }

            lastAfterburnerProfile = 0;
            var restoreResult = afterburner.Apply(StockAfterburnerProfile, ref lastAfterburnerProfile);
            gpuLimits.InvalidateClockLimit();
            lastMessage = restoreResult.Message;
            log?.Invoke(restoreResult.Message);
        }

        // Afterburner owns the power limit whenever the undervolt feature is active
        // (it applies the profile through its own driver). The NVML low-power profile
        // must not fight it, otherwise the two features overwrite each other and the
        // "restore" value ends up being whatever the other tool had set.
        var afterburnerOwnsPowerLimit = config.GpuUndervoltEnabled &&
                                        afterburner != null &&
                                        afterburner.IsAvailable;

        // The background profile must not fight Afterburner's power limit.
        if (afterburnerOwnsPowerLimit)
        {
            pendingLowPower = null;

            // Afterburner owns the power limit, but the NVML clock lock is an
            // independent driver setting. Keep applying the background clock cap
            // so "GPU MHz down while the game is unfocused" still works when an
            // undervolt profile is active.
            if (ApplyBackgroundClockCap(
                    config,
                    gpuLimits,
                    anyGameAlive,
                    gameIsForeground,
                    ref lastMessage,
                    log))
            {
                // Make it explicit in the measured status why the power limit
                // shown is Afterburner's value and not the slider percentage.
                lastMessage = "Afterburner manages the power limit. " + lastMessage;
            }

            if (lowPowerApplied)
            {
                var releaseResult = gpuLimits.Restore();
                if (releaseResult.Success)
                {
                    lowPowerApplied = false;
                    lastMessage = releaseResult.Message;
                    log?.Invoke($"GPU power saving released (Afterburner manages the power limit): {releaseResult.Message}");
                }
            }

            return;
        }

        // Returning to the game must be instant: drop the clock ceiling before the retry
        // back-off and the slower power-limit hysteresis, otherwise a failed apply/restore
        // (which sets the 60 s retry delay) leaves the low clock cap on while the player is
        // already back in the game.
        if (gameIsForeground && gpuLimits.IsClockLimitApplied)
        {
            if (gpuLimits.ReleaseClockLimit(out var releaseError))
            {
                lastMessage = "Clock ceiling released: the game has focus again.";
                log?.Invoke("GPU clock governor: released the clock ceiling because the game regained focus.");
            }
            else
            {
                log?.Invoke($"GPU clock governor: could not release the clock ceiling: {releaseError}.");
            }
        }

        var nowUtc = DateTime.UtcNow;
        if (nowUtc < nextAttemptUtc)
        {
            return;
        }

        if (!config.GpuPowerSavingEnabled)
        {
            pendingLowPower = null;
            if (!lowPowerApplied)
            {
                // An in-game undervolt ceiling must not survive after the game loses
                // focus when the background profile is switched off.
                if (gpuLimits.IsClockLimitApplied)
                {
                    gpuLimits.ReleaseClockLimit(out _);
                }

                return;
            }

            var restoreResult = gpuLimits.Restore();
            lastMessage = restoreResult.Message;
            if (restoreResult.Success)
            {
                lowPowerApplied = false;
                log?.Invoke($"GPU power saving disabled: {restoreResult.Message}");
            }
            else
            {
                nextAttemptUtc = nowUtc + GpuLimitRetryDelay;
                log?.Invoke($"GPU power saving: could not restore limits: {restoreResult.Message}");
            }

            return;
        }

        var desiredLowPower = anyGameAlive && !gameIsForeground;

        if (desiredLowPower == lowPowerApplied)
        {
            pendingLowPower = null;

            // Keep an already-applied profile in sync when the user moves the
            // sliders while the game is still in the background. Apply() is a
            // no-op (and only does one NVML read) when nothing changed.
            if (lowPowerApplied)
            {
                var refreshResult = gpuLimits.Apply(
                    config.GpuPowerSavingPowerLimitPercent,
                    config.GpuPowerSavingTempLimitEnabled,
                    config.GpuPowerSavingTempLimitCelsius,
                    false);

                lastMessage = refreshResult.Message;
                if (refreshResult.Changed)
                {
                    log?.Invoke($"GPU power saving updated: {refreshResult.Message}");
                }
                else if (!refreshResult.Success)
                {
                    nextAttemptUtc = nowUtc + GpuLimitRetryDelay;
                    log?.Invoke($"GPU power saving: {refreshResult.Message}");
                }

                // Clock part: apply the direct background cap immediately, then
                // let the temperature governor step further down if the card is
                // still above the target. This runs every loop while the game is
                // in the background, so a changed slider takes effect within a
                // few seconds.
                var ceilingMhz = ResolveBackgroundClockCeilingMhz(config, gpuLimits);
                var needsClockGovernor = config.GpuPowerSavingTempLimitEnabled || ceilingMhz > 0;
                if (needsClockGovernor)
                {
                    var governTarget = config.GpuPowerSavingTempLimitEnabled
                        ? config.GpuPowerSavingTempLimitCelsius
                        : NvmlGpuLimitController.MaxTempLimitCelsius;
                    var governResult = gpuLimits.GovernClocks(governTarget, maxCeilingMhz: ceilingMhz);
                    if (governResult.Success)
                    {
                        lastMessage = governResult.Message;
                    }
                    else
                    {
                        log?.Invoke($"GPU clock governor: {governResult.Message}");
                    }
                }
                else if (gpuLimits.IsClockLimitApplied)
                {
                    if (gpuLimits.ReleaseClockLimit(out var releaseError))
                    {
                        lastMessage = "Clock ceiling released: no clock cap is selected.";
                    }
                    else
                    {
                        log?.Invoke($"GPU clock governor: could not release the clock ceiling: {releaseError}.");
                    }
                }
            }

            return;
        }

        if (pendingLowPower != desiredLowPower)
        {
            pendingLowPower = desiredLowPower;
            pendingSinceUtc = nowUtc;
            return;
        }

        if (nowUtc - pendingSinceUtc < GpuLimitProfileHysteresis)
        {
            return;
        }

        pendingLowPower = null;

        if (desiredLowPower)
        {
            var applyResult = gpuLimits.Apply(
                config.GpuPowerSavingPowerLimitPercent,
                config.GpuPowerSavingTempLimitEnabled,
                config.GpuPowerSavingTempLimitCelsius,
                false);

            lastMessage = applyResult.Message;
            if (applyResult.Success)
            {
                lowPowerApplied = true;
                log?.Invoke($"GPU power saving active: {applyResult.Message}");

                var ceilingMhz = ResolveBackgroundClockCeilingMhz(config, gpuLimits);
                var needsClockGovernor = config.GpuPowerSavingTempLimitEnabled || ceilingMhz > 0;
                if (needsClockGovernor)
                {
                    var governTarget = config.GpuPowerSavingTempLimitEnabled
                        ? config.GpuPowerSavingTempLimitCelsius
                        : NvmlGpuLimitController.MaxTempLimitCelsius;
                    var firstGovern = gpuLimits.GovernClocks(governTarget, maxCeilingMhz: ceilingMhz);
                    if (firstGovern.Success)
                    {
                        lastMessage = firstGovern.Message;
                    }
                    else
                    {
                        log?.Invoke($"GPU clock governor: {firstGovern.Message}");
                    }
                }
            }
            else
            {
                nextAttemptUtc = nowUtc + GpuLimitRetryDelay;
                log?.Invoke($"GPU power saving could not apply the low-power profile: {applyResult.Message}");
            }

            return;
        }

        var restore = gpuLimits.Restore();
        lastMessage = restore.Message;
        if (restore.Success)
        {
            lowPowerApplied = false;
            log?.Invoke($"GPU power saving released: {restore.Message}");
        }
        else
        {
            nextAttemptUtc = nowUtc + GpuLimitRetryDelay;
            log?.Invoke($"GPU power saving could not restore limits: {restore.Message}");
        }
    }

    /// <summary>
    /// Handles a one-shot request from the settings UI: build an undervolt curve from
    /// the stock V/F table, write it into an Afterburner profile and apply it. The
    /// file hand-off keeps the settings UI free of elevation and of direct Afterburner
    /// access.
    /// </summary>
    private static void TryProcessUndervoltRequest(
        string requestPath,
        AfterburnerProfileController afterburner,
        ref int lastAfterburnerProfile,
        ref string lastMessage,
        Action<string>? log)
    {
        try
        {
            if (!afterburner.IsAvailable || !File.Exists(requestPath))
            {
                return;
            }

            var json = File.ReadAllText(requestPath);
            File.Delete(requestPath);

            var request = JsonSerializer.Deserialize<UndervoltRequest>(json, JsonOptions);
            if (request == null || request.Profile <= 0)
            {
                return;
            }

            if (string.Equals(request.Action, "delete", StringComparison.OrdinalIgnoreCase))
            {
                log?.Invoke($"Delete Afterburner profile {request.Profile}.");
                var deleteResult = afterburner.DeleteProfile(request.Profile);
                lastMessage = deleteResult.Message;
                if (deleteResult.Success)
                {
                    lastAfterburnerProfile = 0;
                }

                log?.Invoke(deleteResult.Message);
                return;
            }

            if (request.TargetClockMhz <= 0)
            {
                return;
            }

            log?.Invoke($"Undervolt request: max {request.TargetClockMhz} MHz -> Afterburner profile {request.Profile}.");

            var writeResult = afterburner.WriteUndervoltCurve(
                request.TargetClockMhz,
                request.Profile,
                request.VoltageMv,
                request.PowerLimitPercent,
                request.CoreOffsetMhz,
                request.MemoryOffsetMhz);
            lastMessage = writeResult.Message;

            if (!writeResult.Success)
            {
                log?.Invoke(writeResult.Message);
                return;
            }

            // Force a (re)apply even when this profile is already the active one.
            lastAfterburnerProfile = 0;
            var applyResult = afterburner.Apply(request.Profile, ref lastAfterburnerProfile, enableVoltageControl: true);
            lastMessage = applyResult.Message;
            log?.Invoke(applyResult.Message);
        }
        catch (Exception ex)
        {
            log?.Invoke($"Undervolt request failed: {ex.Message}");
        }
    }

    private sealed class UndervoltRequest
    {
        public int TargetClockMhz { get; set; }

        public int Profile { get; set; }

        /// <summary>Optional voltage (mV) to start the flat segment at. 0 = stock voltage for the target clock.</summary>
        public int VoltageMv { get; set; }

        /// <summary>Optional Afterburner power limit (percent). 0 = profile default.</summary>
        public int PowerLimitPercent { get; set; }

        /// <summary>Optional core clock offset (MHz) written as CoreClkBoost.</summary>
        public int CoreOffsetMhz { get; set; }

        /// <summary>Optional memory clock offset (MHz) written as MemClkBoost.</summary>
        public int MemoryOffsetMhz { get; set; }

        /// <summary>Optional action. Empty/"write" writes a curve; "delete" removes the profile.</summary>
        public string? Action { get; set; }
    }

    /// <summary>
    /// Translates the user's background clock percentage into an absolute SM
    /// clock ceiling. Returns 0 when the card cannot lock clocks or when the
    /// user selected 100 % (no extra cap).
    /// </summary>
    /// <summary>
    /// Applies or releases the background clock cap without touching the power
    /// limit. Used when Afterburner owns the power limit (undervolt profiles), so
    /// the clock cap still works while the game is unfocused.
    /// </summary>
    private static bool ApplyBackgroundClockCap(
        Models.ConfigModel config,
        NvmlGpuLimitController gpuLimits,
        bool gameAlive,
        bool gameIsForeground,
        ref string lastMessage,
        Action<string>? log)
    {
        // The generated undervolt curve is not a hard clock lock by itself: the
        // NVIDIA boost algorithm can still boost past the flattened curve, and it can
        // also stay on a LOWER voltage step than the curve allows (measured: a curve
        // flattened at 1700 MHz from 850 mV still ran 1560 MHz at 812 mV in Path of
        // Exile, because the workload never asked for more). Pin the SM clock AT the
        // selected target while the game has focus, so the clock the user picked is
        // the clock the card actually runs, and the curve supplies the voltage.
        var undervoltCeilingMhz = config.GpuUndervoltEnabled
            ? Math.Clamp(config.GpuUndervoltTargetClockMhz, 0, 2100)
            : 0;

        if (undervoltCeilingMhz > 0 && gameAlive && gameIsForeground)
        {
            var undervoltResult = gpuLimits.ApplyClockCeiling(undervoltCeilingMhz, pinToCeiling: true);
            lastMessage = undervoltResult.Message;
            if (!undervoltResult.Success)
            {
                log?.Invoke($"GPU undervolt: {undervoltResult.Message}");
            }

            return undervoltResult.Success;
        }

        if (!config.GpuPowerSavingEnabled || !gameAlive || gameIsForeground)
        {
            if (gpuLimits.IsClockLimitApplied)
            {
                if (gpuLimits.ReleaseClockLimit(out var releaseError))
                {
                    lastMessage = "Clock ceiling released.";
                }
                else if (!string.IsNullOrWhiteSpace(releaseError))
                {
                    log?.Invoke($"GPU clock governor: could not release the clock ceiling: {releaseError}.");
                }
            }

            return false;
        }

        var ceilingMhz = ResolveBackgroundClockCeilingMhz(config, gpuLimits);
        var needsGovernor = config.GpuPowerSavingTempLimitEnabled || ceilingMhz > 0;
        if (!needsGovernor)
        {
            if (gpuLimits.IsClockLimitApplied && !gpuLimits.ReleaseClockLimit(out _))
            {
                log?.Invoke("GPU clock governor: could not release the clock ceiling.");
            }

            return false;
        }

        var governTarget = config.GpuPowerSavingTempLimitEnabled
            ? config.GpuPowerSavingTempLimitCelsius
            : NvmlGpuLimitController.MaxTempLimitCelsius;

        var result = gpuLimits.GovernClocks(governTarget, maxCeilingMhz: ceilingMhz);
        lastMessage = result.Message;
        if (!result.Success)
        {
            log?.Invoke($"GPU clock governor: {result.Message}");
        }

        return result.Success;
    }

    /// <summary>
    /// Adds the live PID(s) of the configured FPS target to the known-game set at
    /// agent startup. The same identity checks are used as for FPS targeting, so a
    /// stale RootProcessId or a launcher process cannot be seeded by accident.
    /// </summary>
    private static void SeedKnownGamePidsFromConfiguredTarget(
        Models.FpsTargetConfig? target,
        HashSet<int> knownGamePids)
    {
        if (target == null || !HasConfiguredTargetIdentity(target))
        {
            return;
        }

        if (target.RootProcessId is int rootPid &&
            rootPid > 0 &&
            ProcessIsAlive(rootPid) &&
            MatchesConfigTargetProcess(target, rootPid))
        {
            knownGamePids.Add(rootPid);
        }

        if (string.IsNullOrWhiteSpace(target.ExecutableName))
        {
            return;
        }

        var processName = Path.GetFileNameWithoutExtension(target.ExecutableName);
        if (string.IsNullOrWhiteSpace(processName))
        {
            return;
        }

        foreach (var process in Process.GetProcessesByName(processName))
        {
            try
            {
                if (MatchesConfigTargetProcess(target, process))
                {
                    knownGamePids.Add(process.Id);
                    break;
                }
            }
            catch
            {
                // A process that exits during enumeration is simply skipped.
            }
            finally
            {
                process.Dispose();
            }
        }
    }

    private static int ResolveBackgroundClockCeilingMhz(
        Models.ConfigModel config,
        NvmlGpuLimitController gpuLimits)
    {
        if (!gpuLimits.IsAvailable || !gpuLimits.ClockLimitSupported || gpuLimits.MaxSmClockMhz == 0)
        {
            return 0;
        }

        var percent = Math.Clamp(
            config.GpuPowerSavingClockLimitPercent,
            NvmlGpuLimitController.MinClockLimitPercent,
            NvmlGpuLimitController.MaxClockLimitPercent);

        if (percent >= NvmlGpuLimitController.MaxClockLimitPercent)
        {
            return 0;
        }

        return (int)Math.Round(gpuLimits.MaxSmClockMhz * (percent / 100.0));
    }

    private static GpuPowerSavingState BuildGpuPowerSavingState(
        NvmlGpuLimitController gpuLimits,
        Models.ConfigModel config,
        bool lowPowerApplied,
        int knownGameProcessCount,
        GpuPowerSamples samples,
        bool afterburnerAvailable,
        int afterburnerProfile,
        string? message)
    {
        var status = gpuLimits.ReadStatus();
        return new GpuPowerSavingState
        {
            CapturedAtUtc = DateTime.UtcNow,
            Enabled = config.GpuPowerSavingEnabled,
            Available = gpuLimits.IsAvailable,
            LowPowerProfileApplied = lowPowerApplied || gpuLimits.IsClockLimitApplied,
            UndervoltActive = afterburnerProfile > 0,
            AfterburnerAvailable = afterburnerAvailable,
            AfterburnerProfile = afterburnerProfile,
            GpuName = status?.GpuName ?? gpuLimits.GpuName,
            PowerLimitMw = status?.PowerLimitMw ?? 0,
            DefaultPowerLimitMw = status?.DefaultPowerMw ?? 0,
            MinPowerLimitMw = status?.MinPowerMw ?? 0,
            MaxPowerLimitMw = status?.MaxPowerMw ?? 0,
            TempTargetC = status?.TempTargetC ?? 0,
            CurrentTempC = status?.CurrentTempC ?? 0,
            FanPercent = status?.FanPercent ?? 0,
            PowerDrawMw = status?.PowerDrawMw ?? 0,
            SmClockMhz = status?.SmClockMhz ?? 0,
            MaxSmClockMhz = status?.MaxSmClockMhz ?? 0,
            ClockLimitSupported = status?.ClockLimitSupported ?? false,
            ClockCeilingMhz = status?.ClockCeilingMhz ?? 0,
            GameInFocusSample = samples.GameInFocus,
            GameNotInFocusSample = samples.GameNotInFocus,
            KnownGameProcessCount = knownGameProcessCount,
            Message = message
        };
    }

    private static void WriteGpuPowerSavingState(
        string statePath,
        string tempPath,
        GpuPowerSavingState state)
    {
        try
        {
            var json = JsonSerializer.Serialize(state, JsonOptions);
            File.WriteAllText(tempPath, json);
            MoveWithRetry(tempPath, statePath);
        }
        catch
        {
            // Best-effort UI handoff; a failed status write must never break the agent.
        }
    }
}
