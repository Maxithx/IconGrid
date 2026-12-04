using System;
using System.Diagnostics;
using System.IO;

namespace IconGrid.Helpers.Hardware;

public static class HardwareMonitorTaskManager
{
    private const string MonitorAgentArgument = "--monitor-agent";
    private const string ShutdownEventArgument = "--shutdown-event";
    private const string MonitorTaskName = "IconGrid Monitor";

    // Kept alive for the lifetime of this (launcher) process. The spawned agent
    // opens the event by name at startup and can only do that while at least one
    // handle exists, so the handle must NOT be disposed right after
    // Process.Start. Doing that made the agent log
    // "Shutdown event was not found: Local\IconGrid.HardwareMonitorAgent.Stop.<launcherPid>"
    // and left it unstoppable when the launcher closed.
    private static EventWaitHandle? _launcherShutdownEvent;

    public static bool StartAgent(Func<string>? executablePathProvider = null, Action<string>? log = null, bool elevate = true)
    {
        var executablePath = executablePathProvider?.Invoke() ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            log?.Invoke("Hardware monitor agent could not be started because the executable path was missing.");
            return false;
        }

        try
        {
            var shutdownEventName = GetShutdownEventName(Environment.ProcessId);
            _launcherShutdownEvent ??= new EventWaitHandle(false, EventResetMode.ManualReset, shutdownEventName);

            // A parent PID alone is not a reliable liveness check: Windows reuses
            // PIDs, so an orphaned agent could find an unrelated process with "our"
            // PID and never exit. That left an elevated agent — and a stale FPS
            // target — alive after the launcher was gone. Pass our start time too
            // so the agent can verify PID *and* start time.
            long parentStartFileTimeUtc = 0;
            try
            {
                parentStartFileTimeUtc = Process.GetCurrentProcess().StartTime.ToUniversalTime().ToFileTimeUtc();
            }
            catch
            {
                // Fall back to PID-only validation when the start time is unavailable.
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = $"{MonitorAgentArgument} --parent-pid {Environment.ProcessId} --parent-start-filetime {parentStartFileTimeUtc} {ShutdownEventArgument} \"{shutdownEventName}\"",
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            if (elevate)
            {
                startInfo.Verb = "runas";
            }

            return Process.Start(startInfo) != null;
        }
        catch (Exception ex)
        {
            log?.Invoke($"Failed to launch hardware monitor agent: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Starts the elevated monitor agent through its already-registered scheduled
    /// task instead of a new <c>runas</c> launch. The task runs with highest
    /// privileges without a UAC prompt, which is what the watchdog needs: a
    /// silent agent restart must never show a consent dialog.
    /// </summary>
    /// <summary>
    /// Runs the scheduled "IconGrid Monitor" task, but only when the task actually points at
    /// the executable that is running now. A stale task (the app was moved or reinstalled)
    /// would otherwise start the wrong binary, the agent would never appear, and every launch
    /// would keep trying it. In that case the caller falls back to a direct elevated start.
    /// </summary>
    public static bool TryRunScheduledMonitorTaskForExecutable(string exePath, Action<string>? log = null, int waitMilliseconds = 10000)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return false;
        }

        if (!ScheduledMonitorTaskPointsAt(exePath, log))
        {
            return false;
        }

        return TryRunScheduledMonitorTask(log, waitMilliseconds);
    }

    /// <summary>
    /// Verifies that the registered monitor task's action targets <paramref name="exePath"/>.
    /// The task XML is the only reliable way to see the configured action without elevation.
    /// </summary>
    private static bool ScheduledMonitorTaskPointsAt(string exePath, Action<string>? log)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/query /tn \"{MonitorTaskName}\" /xml",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(startInfo);
            if (process == null)
            {
                return false;
            }

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);

            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
            {
                return false;
            }

            var expectedPath = Path.GetFullPath(exePath);
            var normalized = output.Replace("&quot;", "\"", StringComparison.Ordinal);
            if (normalized.IndexOf(expectedPath, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            log?.Invoke(
                $"The '{MonitorTaskName}' scheduled task does not target {expectedPath}; " +
                "falling back to a direct elevated start.");
            return false;
        }
        catch (Exception ex)
        {
            log?.Invoke($"Could not verify the '{MonitorTaskName}' scheduled task: {ex.Message}");
            return false;
        }
    }

    public static bool TryRunScheduledMonitorTask(Action<string>? log = null, int waitMilliseconds = 10000)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/run /tn \"{MonitorTaskName}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(startInfo);
            if (process == null)
            {
                log?.Invoke($"Could not start the '{MonitorTaskName}' scheduled task: no process was created.");
                return false;
            }

            if (!process.WaitForExit(waitMilliseconds))
            {
                try
                {
                    process.Kill();
                }
                catch
                {
                    // ignore
                }

                log?.Invoke($"Timed out while starting the '{MonitorTaskName}' scheduled task.");
                return false;
            }

            if (process.ExitCode == 0)
            {
                log?.Invoke($"Started the '{MonitorTaskName}' scheduled task.");
                return true;
            }

            log?.Invoke($"Could not start the '{MonitorTaskName}' scheduled task (exit code {process.ExitCode}).");
            return false;
        }
        catch (Exception ex)
        {
            log?.Invoke($"Failed to run the '{MonitorTaskName}' scheduled task: {ex.Message}");
            return false;
        }
    }

    public static void SignalCurrentAgentToStop(Action<string>? log = null)
    {
        try
        {
            var shutdownEventName = GetShutdownEventName(Environment.ProcessId);
            using var shutdownEvent = EventWaitHandle.OpenExisting(shutdownEventName);
            shutdownEvent.Set();
            log?.Invoke($"Signaled hardware monitor agent shutdown via event {shutdownEventName}.");
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // The running agent may have been started by the "IconGrid Monitor"
            // Task Scheduler task, which passes no launcher shutdown event. Fall
            // back to the well-known request-stop event so the elevated agent (and
            // the native FPS agent it owns) cannot outlive the launcher.
            log?.Invoke("Hardware monitor shutdown event was not present.");
            MonitorAgentLifecycle.TrySignalRequestStop(log);
        }
        catch (Exception ex)
        {
            log?.Invoke($"Failed to signal hardware monitor agent shutdown: {ex.Message}");
        }
    }

    private static string GetShutdownEventName(int parentProcessId) => $@"Local\IconGrid.HardwareMonitorAgent.Stop.{parentProcessId}";
}
