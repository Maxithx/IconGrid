using System;
using System.IO;
using System.Text.Json;
using IconGrid.Helpers.Settings;

namespace IconGrid.Helpers.Hardware;

/// <summary>
/// Result of one FPS/ETW setup check.
///
/// <para><see cref="EtwReady"/> is the value the UI should trust: it is true when a
/// real ETW probe succeeded, or when the already running native FPS agent reports
/// that it owns a working ETW session. Group membership alone is only a hint.</para>
/// </summary>
internal sealed record FpsSetupCheckResult(
    bool EtwReady,
    bool ProbeRan,
    bool ProbeSucceeded,
    bool IsUserInGroup,
    bool IsElevatedAgentEtwActive,
    bool IsProcessElevated,
    string UserDisplayName,
    string GroupDisplayName,
    string SuggestedAddCommand,
    string ProbeOutput);

/// <summary>
/// Central FPS/ETW setup logic.
///
/// <para>Windows hands out the "Performance Log Users" group membership only at
/// sign-in: adding a user to <c>Brugere af ydelseslog</c> (SID S-1-5-32-559) can
/// never be injected into the access token of an already running session. That is
/// why the old flow demanded a sign-out/in. IconGrid's FPS agent runs elevated
/// (it is started by the elevated monitor agent), and an elevated token can start
/// an ETW trace session on its own, so the app does not depend on the group. This
/// service verifies that with a real probe instead of guessing from membership, so
/// the settings page and the installer can tell the user the truth instead of the
/// blanket "sign out and back in" advice.</para>
/// </summary>
internal static class FpsSetupService
{
    /// <summary>
    /// Marks the one-time automatic fix attempt. Kept next to the other IconGrid
    /// state files so a reinstall or a manual reset can clear it.
    /// </summary>
    internal const string AutoFixAttemptFileName = "fps-setup-autofix.attempted";

    private static readonly TimeSpan NativeStateMaxAge = TimeSpan.FromSeconds(20);
    private static readonly JsonSerializerOptions StateJsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// The probe session name contains the process id, so two probes started from the
    /// same process (settings page refresh + the one-time startup repair) would fight
    /// over the same session: the second one stops the first. Serialize them.
    /// </summary>
    private static readonly object ProbeLock = new();

    /// <summary>
    /// Runs the cheap ETW probe and reads the native agent state. Never throws:
    /// a failed probe is a normal outcome that the UI must be able to display.
    /// </summary>
    public static FpsSetupCheckResult RunCheck(Action<string>? log = null)
    {
        var probeRan = false;
        var probeSucceeded = false;
        var probeOutput = string.Empty;

        lock (ProbeLock)
        {
            try
            {
                probeOutput = EtwProbeRunner.RunStartupProbe(log);
                probeRan = true;
                probeSucceeded = IsProbeSuccessful(probeOutput);
            }
            catch (Exception ex)
            {
                probeOutput = $"ETW probe failed: {ex.Message}";
                log?.Invoke($"[FpsSetup] {probeOutput}");
            }
        }

        var elevatedAgentEtwActive = IsElevatedAgentEtwActive(log);
        var etwReady = probeSucceeded || elevatedAgentEtwActive;

        var access = EtwAccessRequirements.GetCurrentStatus(etwReady);

        return new FpsSetupCheckResult(
            etwReady,
            probeRan,
            probeSucceeded,
            access.IsUserInPerformanceLogUsers,
            elevatedAgentEtwActive,
            access.IsCurrentProcessElevated,
            access.UserDisplayName,
            access.GroupDisplayName,
            access.SuggestedAddCommand,
            probeOutput);
    }

    /// <summary>
    /// Runs only the ETW probe (serialized with <see cref="RunCheck"/>) and returns
    /// its raw output, so diagnostic UI can show the same result without fighting the
    /// setup check over the probe session.
    /// </summary>
    public static string RunProbe(Action<string>? log = null)
    {
        lock (ProbeLock)
        {
            try
            {
                return EtwProbeRunner.RunStartupProbe(log);
            }
            catch (Exception ex)
            {
                log?.Invoke($"[FpsSetup] ETW probe failed: {ex.Message}");
                return $"ETW probe failed: {ex.Message}";
            }
        }
    }

    /// <summary>
    /// One-time automatic repair for portable-ZIP installs (or an install where the
    /// installer could not add the user). The elevated group fix only takes effect
    /// at the next sign-in, so this never nags: the attempt is remembered and the
    /// app never asks twice for the same machine state.
    /// </summary>
    public static bool TryAutoFixIfNeeded(bool allowElevationPrompt, Action<string>? log = null)
    {
        if (!allowElevationPrompt)
        {
            return false;
        }

        var configManager = new ConfigManager();
        var flagPath = Path.Combine(configManager.BaseDirectory, AutoFixAttemptFileName);
        if (File.Exists(flagPath))
        {
            return false;
        }

        FpsSetupCheckResult check;
        try
        {
            check = RunCheck(log);
        }
        catch (Exception ex)
        {
            log?.Invoke($"[FpsSetup] Automatic FPS setup check failed: {ex.Message}");
            return false;
        }

        if (check.EtwReady || check.IsUserInGroup)
        {
            return false;
        }

        try
        {
            File.WriteAllText(flagPath, DateTime.UtcNow.ToString("O"));
        }
        catch (Exception ex)
        {
            log?.Invoke($"[FpsSetup] Could not write the auto-fix marker: {ex.Message}");
        }

        log?.Invoke(
            "[FpsSetup] ETW access is missing and the user is not in Performance Log Users. " +
            "Starting the one-time elevated fix.");

        var launched = EtwAccessRequirements.TryLaunchElevatedSetup(check.UserDisplayName, check.GroupDisplayName);
        log?.Invoke($"[FpsSetup] Elevated fix launch requested. Started={launched}.");
        return launched;
    }

    /// <summary>
    /// Allows the one-time automatic fix to run again (used after a manual fix or
    /// when the user explicitly resets the FPS pipeline).
    /// </summary>
    public static void ResetAutoFixAttempt(Action<string>? log = null)
    {
        try
        {
            var configManager = new ConfigManager();
            var flagPath = Path.Combine(configManager.BaseDirectory, AutoFixAttemptFileName);
            if (File.Exists(flagPath))
            {
                File.Delete(flagPath);
                log?.Invoke("[FpsSetup] Automatic fix marker cleared.");
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"[FpsSetup] Could not clear the auto-fix marker: {ex.Message}");
        }
    }

    /// <summary>
    /// The probe is successful when the session started and at least one graphics
    /// provider (DxgKrnl, DXGI, D3D9) could be enabled. One provider is enough for
    /// the FPS path to see presents.
    /// </summary>
    private static bool IsProbeSuccessful(string probeOutput)
    {
        if (string.IsNullOrWhiteSpace(probeOutput))
        {
            return false;
        }

        if (!probeOutput.Contains("StartTrace => 0", StringComparison.Ordinal))
        {
            return false;
        }

        return probeOutput.Contains("EnableTraceEx2(DxgKrnl) => 0", StringComparison.Ordinal)
            || probeOutput.Contains("EnableTraceEx2(DXGI) => 0", StringComparison.Ordinal)
            || probeOutput.Contains("EnableTraceEx2(D3D9) => 0", StringComparison.Ordinal);
    }

    /// <summary>
    /// Reads the native FPS agent state file. The agent is started by the elevated
    /// monitor agent, so when it reports a started, failure-free ETW attempt the
    /// pipeline already has ETW access even if this process (and the user token)
    /// does not.
    /// </summary>
    private static bool IsElevatedAgentEtwActive(Action<string>? log = null)
    {
        try
        {
            var configManager = new ConfigManager();
            var statePath = Path.Combine(configManager.BaseDirectory, "native-fps-state.json");
            if (!File.Exists(statePath))
            {
                return false;
            }

            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(statePath) > NativeStateMaxAge)
            {
                return false;
            }

            string json;
            using (var stream = new FileStream(statePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream))
            {
                json = reader.ReadToEnd();
            }

            var state = JsonSerializer.Deserialize<NativeFpsAgentState>(json, StateJsonOptions);
            if (state == null || DateTime.UtcNow - state.CapturedAtUtc > NativeStateMaxAge)
            {
                return false;
            }

            return state.IsElevated
                && state.EtwStartAttemptCount > 0
                && state.EtwStartFailureCount == 0
                && state.EtwRunning;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[FpsSetup] Could not read the native FPS agent state: {ex.Message}");
            return false;
        }
    }
}
