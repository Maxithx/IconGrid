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
    private static bool IsConfiguredTargetAlive(Models.FpsTargetConfig? configTarget)
    {
        return IsConfiguredTargetAlive(configTarget, nativeState: null);
    }

    private static bool IsConfiguredTargetAuthoritative(
        Models.FpsTargetConfig? configTarget,
        NativeFpsAgentState? nativeState)
    {
        if (configTarget == null || IsLikelyLauncherConfigTarget(configTarget))
        {
            return false;
        }

        // A config target WITHOUT any identity (no executable name, no path, no root
        // PID) matches every process in MatchesConfigTargetProcess. It therefore made
        // whatever the native agent had locked look like "the configured target" and
        // confirmed it without a single piece of evidence: a non-game target
        // (pythonw.exe) was held for hours, the non-game probe never ran
        // (currentForegroundPidObservedAtUtc was cleared) and the visible-window
        // fallback was skipped, so a running background game could never take the
        // target back without restarting IconGrid.
        if (!HasConfiguredTargetIdentity(configTarget))
        {
            return false;
        }

        if (nativeState != null &&
            nativeState.TargetPid > 0 &&
            MatchesConfigTargetProcess(configTarget, nativeState.TargetPid))
        {
            return true;
        }

        return DoesConfigRootProcessStillMatch(configTarget);
    }

    private static bool HasConfiguredTargetIdentity(Models.FpsTargetConfig? configTarget)
    {
        return configTarget != null &&
               !IsLikelyLauncherConfigTarget(configTarget) &&
               (!string.IsNullOrWhiteSpace(configTarget.ExecutableName) ||
                !string.IsNullOrWhiteSpace(configTarget.ResolvedExecutablePath) ||
                configTarget.RootProcessId is > 0);
    }

    private static bool IsConfiguredTargetAlive(
        Models.FpsTargetConfig? configTarget,
        NativeFpsAgentState? nativeState)
    {
        if (configTarget == null)
        {
            return false;
        }

        if (nativeState != null)
        {
            if (nativeState.TargetPid > 0 &&
                MatchesConfigTargetProcess(configTarget, nativeState.TargetPid))
            {
                return true;
            }

            if (nativeState.TargetPid > 0 &&
                MatchesConfigTargetProcess(configTarget, nativeState.TargetPid) &&
                (nativeState.MatchedDxgiEventCount > 0 ||
                 nativeState.MatchedD3D9EventCount > 0 ||
                 nativeState.MatchedDxgKrnlEventCount > 0))
            {
                return true;
            }
        }

        if (IsLikelyLauncherConfigTarget(configTarget))
        {
            return false;
        }

        if (DoesConfigRootProcessStillMatch(configTarget))
        {
            return true;
        }

        if (configTarget.LaunchCapturedFileTimeUtc.HasValue)
        {
            try
            {
                var launchedAtUtc = DateTime.FromFileTimeUtc(configTarget.LaunchCapturedFileTimeUtc.Value);
                if (DateTime.UtcNow - launchedAtUtc <= ConfigTargetLaunchGracePeriod)
                {
                    return true;
                }
            }
            catch
            {
            }
        }

        return false;
    }

    private static bool DoesConfigRootProcessStillMatch(Models.FpsTargetConfig configTarget)
    {
        if (!configTarget.RootProcessId.HasValue || configTarget.RootProcessId.Value <= 0)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(configTarget.RootProcessId.Value);
            if (process.HasExited)
            {
                return false;
            }

            if (configTarget.RootProcessStartFileTimeUtc.HasValue &&
                configTarget.RootProcessStartFileTimeUtc.Value > 0)
            {
                var actualStartFileTimeUtc = process.StartTime.ToUniversalTime().ToFileTimeUtc();
                if (actualStartFileTimeUtc != configTarget.RootProcessStartFileTimeUtc.Value)
                {
                    return false;
                }
            }

            return MatchesConfigTargetProcess(configTarget, process);
        }
        catch
        {
            return false;
        }
    }

    private static bool MatchesConfigTargetProcess(Models.FpsTargetConfig configTarget, int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return MatchesConfigTargetProcess(configTarget, process);
        }
        catch
        {
            return false;
        }
    }

    private static bool MatchesConfigTargetProcess(Models.FpsTargetConfig configTarget, Process process)
    {
        try
        {
            // Never match on an identity-less config target: with no executable name
            // and no path to compare, this method reported a match for ANY process,
            // which confirmed arbitrary (non-game) targets as "the configured game".
            if (!HasConfiguredTargetIdentity(configTarget))
            {
                return false;
            }

            var expectedProcessName = Path.GetFileNameWithoutExtension(configTarget.ExecutableName ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(expectedProcessName) &&
                !string.Equals(process.ProcessName, expectedProcessName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var mainModulePath = process.MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(configTarget.ResolvedExecutablePath))
            {
                if (string.IsNullOrWhiteSpace(mainModulePath))
                {
                    return false;
                }

                if (!string.Equals(
                        Path.GetFullPath(mainModulePath),
                        Path.GetFullPath(configTarget.ResolvedExecutablePath),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(configTarget.WorkingDirectory))
            {
                if (string.IsNullOrWhiteSpace(mainModulePath))
                {
                    return false;
                }

                var processDirectory = Path.GetDirectoryName(mainModulePath);
                if (string.IsNullOrWhiteSpace(processDirectory) ||
                    !string.Equals(
                        Path.GetFullPath(processDirectory),
                        Path.GetFullPath(configTarget.WorkingDirectory),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsLikelyLauncherConfigTarget(Models.FpsTargetConfig? configTarget)
    {
        if (configTarget == null)
        {
            return false;
        }

        return IsLikelyLauncherName(configTarget.DisplayName) ||
               IsLikelyLauncherName(configTarget.ExecutableName) ||
               IsLikelyLauncherName(configTarget.LauncherPath) ||
               IsLikelyLauncherName(configTarget.ResolvedExecutablePath);
    }

    private static bool IsLikelyLauncherName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = Path.GetFileNameWithoutExtension(value).Trim();
        return normalized.Equals("Battle.net", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Battle.net Launcher", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("steam", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("steamwebhelper", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("upc", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("EADesktop", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("EpicGamesLauncher", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("launcher", StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDeleteFile(string path, Action<string>? log)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                log?.Invoke($"Deleted {Path.GetFileName(path)} so the next native FPS start has no cached state.");
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"Failed to delete {Path.GetFileName(path)}: {ex.Message}");
        }
    }

    private static void TryClearStaleFpsTargetConfig(
        Models.ConfigModel config,
        ref string activeFpsTargetSignature,
        Action<string>? log)
    {
        try
        {
            config.FpsTarget = new Models.FpsTargetConfig();
            var configManager = new Helpers.Settings.ConfigManager();
            configManager.SaveConfig(config);
            activeFpsTargetSignature = string.Empty;
            log?.Invoke("Cleared stale FpsTarget from config.json.");
        }
        catch (Exception ex)
        {
            log?.Invoke($"Failed to clear stale FpsTarget from config.json: {ex.Message}");
        }
    }

    private static void TryClearStaleFpsTargetConfig(
        Models.ConfigModel config,
        Action<string>? log)
    {
        var dummySignature = string.Empty;
        TryClearStaleFpsTargetConfig(config, ref dummySignature, log);
    }

    private static void TryClearStaleFpsTargetRuntimeMetadata(
        Models.ConfigModel config,
        Action<string>? log)
    {
        var fpsTarget = config.FpsTarget;
        if (fpsTarget == null || IsLikelyLauncherConfigTarget(fpsTarget))
        {
            return;
        }

        var hasRuntimeMetadata = fpsTarget.RootProcessId.HasValue ||
                                 fpsTarget.RootProcessStartFileTimeUtc.HasValue ||
                                 fpsTarget.LaunchCapturedFileTimeUtc.HasValue;
        if (!hasRuntimeMetadata)
        {
            return;
        }

        var rootStillMatches = DoesConfigRootProcessStillMatch(fpsTarget);
        var isWithinLaunchGrace = false;
        if (fpsTarget.LaunchCapturedFileTimeUtc.HasValue)
        {
            try
            {
                var launchedAtUtc = DateTime.FromFileTimeUtc(fpsTarget.LaunchCapturedFileTimeUtc.Value);
                isWithinLaunchGrace = DateTime.UtcNow - launchedAtUtc <= ConfigTargetLaunchGracePeriod;
            }
            catch
            {
            }
        }

        if (rootStillMatches || isWithinLaunchGrace)
        {
            return;
        }

        // The registered root process no longer matches. If ANOTHER process with
        // the same executable name is still running (re-spawned game process,
        // launcher handoff), keep the target identity but drop the stale runtime
        // metadata so the FPS agent can re-lock by executable name.
        if (AnyProcessMatchesConfigTarget(fpsTarget))
        {
            fpsTarget.RootProcessId = null;
            fpsTarget.RootProcessStartFileTimeUtc = null;
            fpsTarget.LaunchCapturedFileTimeUtc = null;

            try
            {
                var configManager = new Helpers.Settings.ConfigManager();
                configManager.SaveConfig(config);
                log?.Invoke("Cleared stale FpsTarget runtime metadata from config.json.");
            }
            catch (Exception ex)
            {
                log?.Invoke($"Failed to clear stale FpsTarget runtime metadata from config.json: {ex.Message}");
            }

            return;
        }

        // No process matches the configured executable — the game has fully
        // exited. Clear the ENTIRE FpsTarget so the next startup goes into
        // foreground-first mode instead of keeping a stale authoritative target.
        // A stale target caused the repeated "Configured FPS target changed or
        // does not own the native agent" restart loop (every ~10s) and no FPS
        // in the gaming overlay for Path of Exile after the game was closed.
        TryClearStaleFpsTargetConfig(config, log);
    }

    private static bool AnyProcessMatchesConfigTarget(Models.FpsTargetConfig configTarget)
    {
        var expectedProcessName = Path.GetFileNameWithoutExtension(configTarget.ExecutableName ?? string.Empty);
        if (string.IsNullOrWhiteSpace(expectedProcessName))
        {
            return false;
        }

        try
        {
            foreach (var process in Process.GetProcessesByName(expectedProcessName))
            {
                try
                {
                    if (process.HasExited)
                    {
                        continue;
                    }

                    // A live process with the configured executable name means the
                    // game session is still active. Avoid strict module-path matching
                    // here: anti-cheat protected games (Path of Exile, COD, Division 2)
                    // deny MainModule access (Win32Exception) even to elevated callers.
                    return true;
                }
                catch
                {
                    // Access denied on process properties still means the process
                    // exists and is running — treat as a match (same rule as
                    // ProcessIsAlive).
                    return true;
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        catch
        {
            // Process enumeration failed; treat as no match so stale targets are
            // cleared. If the game is actually running, the next launch re-creates
            // the FpsTarget.
        }

        return false;
    }

}
