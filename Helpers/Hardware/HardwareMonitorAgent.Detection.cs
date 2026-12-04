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
    /// Optimistic foreground-detection entry point. Filters out ignored
    /// processes and windows that are too small, then optionally uses the
    /// module-list check as a positive skip for known non-rendering programs.
    /// </summary>
    private static int? TryGetForegroundGamePid(Action<string>? log)
    {
        try
        {
            var foreground = TryGetForegroundWindowProcess(log);
            if (!foreground.HasValue)
            {
                return null;
            }

            var (foregroundHwnd, pid) = foreground.Value;

            string? processName = null;

            try
            {
                using var process = Process.GetProcessById((int)pid);
                processName = process.ProcessName;
                foreach (var ignored in IgnoredForegroundProcesses)
                {
                    if (string.Equals(processName, ignored, StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }
                }

                // No process-name or installation-path filter here on purpose: the
                // candidate is classified by evidence afterwards (dedicated VRAM
                // peak, or application-level presents), which rejects shell/system
                // programs from their own measurements instead of from a list.

                if (!IsLikelyGameForegroundWindow(foregroundHwnd, processName, log))
                {
                    return null;
                }

                // Optimistic skip: if the module list is available and shows
                // zero graphics API DLLs, this process is NOT a game and we can
                // confidently skip it. When the module list is unavailable
                // (elevated anti-cheat, UWP container isolation), we DO NOT
                // reject — we let the native FPS agent probe the process.
                if (IsNonRenderingProcess((int)pid))
                {
                    log?.Invoke($"Skipping foreground PID {(int)pid} ({processName}) — module scan confirmed no graphics API DLLs.");
                    return null;
                }

                log?.Invoke($"Foreground candidate detected: PID={(int)pid} Name={processName}");
                GameEvidenceProbe.LogCandidate("foreground", (int)pid, nativeState: null, log);
            }
            catch
            {
                return null;
            }

            return pid;
        }
        catch (Exception ex)
        {
            log?.Invoke($"Foreground window detection failed: {ex.Message}");
            return null;
        }
    }

    private static int? TryGetForegroundProcessPid()
    {
        var foreground = TryGetForegroundWindowProcess(log: null);
        return foreground?.Pid;
    }

    private static int? TryGetBootstrapGamePid(Action<string>? log)
    {
        var foregroundPid = TryGetForegroundGamePid(log);
        if (foregroundPid.HasValue)
        {
            return foregroundPid;
        }

        return TryGetVisibleGamePidFallback(log);
    }

    private static (IntPtr Hwnd, int Pid)? TryGetForegroundWindowProcess(Action<string>? log)
    {
        try
        {
            var foregroundHwnd = GetForegroundWindow();
            if (foregroundHwnd == IntPtr.Zero)
            {
                return null;
            }

            GetWindowThreadProcessId(foregroundHwnd, out var pid);
            if (pid == 0)
            {
                return null;
            }

            return (foregroundHwnd, (int)pid);
        }
        catch (Exception ex)
        {
            log?.Invoke($"Failed to query foreground process: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Best-effort window size for candidate scoring. A minimized or hidden window
    /// reports an unusable (or iconic 160x28) rect, so the RESTORED placement is
    /// used as a fallback. That restored size is what separates a real game window
    /// from a Windows composition helper window: dwm.exe permanently owns a hidden
    /// 160x28 "DWM Notification Window" whose VRAM (measured: 921 MB on a 2560x1440
    /// desktop) otherwise reaches the game VRAM floor.
    /// </summary>
    private static bool TryGetWindowSize(IntPtr hwnd, out int width, out int height)
    {
        width = 0;
        height = 0;

        if (GetWindowRect(hwnd, out var rect))
        {
            width = Math.Max(0, rect.Right - rect.Left);
            height = Math.Max(0, rect.Bottom - rect.Top);
        }

        if (width >= MinimumGameWindowWidth && height >= MinimumGameWindowHeight)
        {
            return true;
        }

        var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (GetWindowPlacement(hwnd, ref placement))
        {
            width = Math.Max(width, Math.Max(0, placement.NormalPosition.Right - placement.NormalPosition.Left));
            height = Math.Max(height, Math.Max(0, placement.NormalPosition.Bottom - placement.NormalPosition.Top));
        }

        return width > 0 && height > 0;
    }

    private static int? TryGetVisibleGamePidFallback(Action<string>? log)
    {
        try
        {
            var nowUtc = DateTime.UtcNow;
            lock (VisibleGameScanGate)
            {
                if (nowUtc < _nextVisibleGameScanUtc)
                {
                    return null;
                }

                _nextVisibleGameScanUtc = nowUtc.Add(VisibleGameScanInterval);
            }

            var bestCandidate = default(VisibleWindowCandidate);

            EnumWindows((hwnd, _) =>
            {
                var candidatePid = 0u;
                try
                {
                    if (hwnd == IntPtr.Zero)
                    {
                        return true;
                    }

                    GetWindowThreadProcessId(hwnd, out candidatePid);
                    if (candidatePid == 0)
                    {
                        return true;
                    }

                    // A game that runs in the background (hidden or minimized) is still
                    // a running game. Its window rect is unusable then, so such a window
                    // is judged purely by the VRAM evidence below instead of being
                    // dropped - otherwise a borderless/background game stayed invisible
                    // to detection until it was brought to the foreground.
                    var windowIsUsable = IsWindowVisible(hwnd) && !IsIconic(hwnd);

                    using var process = Process.GetProcessById((int)candidatePid);
                    var processName = process.ProcessName;
                    foreach (var ignored in IgnoredForegroundProcesses)
                    {
                        if (string.Equals(processName, ignored, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }

                    if (LooksLikeOverlayWindow(hwnd))
                    {
                        return true;
                    }

                    if (windowIsUsable && !IsLikelyGameForegroundWindow(hwnd, processName, log: null))
                    {
                        return true;
                    }

                    // Window geometry alone is NOT evidence of a game: apply the
                    // same dedicated-VRAM rule used everywhere else. A shell window
                    // (Task Manager, a dialog, the desktop) never holds game-like
                    // VRAM, so it can no longer steal the target from a running
                    // game — which is exactly what happened on 2026-09-19, when
                    // Task Manager (12 MB VRAM) replaced Call of Duty (5.3 GB).
                    var candidateVerdict = GameVramEvidence.Evaluate((int)candidatePid, null, nowUtc, out var candidateDetail);

                    // Phase-0 telemetry: capture a full evidence fingerprint for every
                    // candidate that already shows game-like VRAM, plus every candidate
                    // the current rule would accept. The trace then shows why the
                    // verdict was reached, including engine distribution and idle state.
                    var candidatePeak = GameVramEvidence.GetPeakBytes((int)candidatePid, nowUtc) ?? 0;
                    if (candidateVerdict == GameEvidenceVerdict.Game ||
                        candidatePeak >= GameVramEvidence.NotGameBytes)
                    {
                        GameEvidenceProbe.LogCandidate("visible", (int)candidatePid, nativeState: null, log, nowUtc);
                    }

                    if (candidateVerdict != GameEvidenceVerdict.Game)
                    {
                        LogThrottled(
                            log,
                            (int)candidatePid,
                            isStartGate: false,
                            $"Visible window candidate PID={candidatePid} ({processName}) skipped: {candidateDetail}.");
                        return true;
                    }

                    // Same optimistic skip as the foreground path.
                    if (IsNonRenderingProcess((int)candidatePid))
                    {
                        return true;
                    }

                    // A background game must still own a GAME-SIZED window. Windows'
                    // own composition helper window (dwm.exe keeps a hidden 160x28
                    // "DWM Notification Window") reaches the VRAM floor on a large
                    // desktop; it was picked as the tracked target and even registered as
                    // an external game. The restored window size separates the two
                    // without any process-name list.
                    if (!TryGetWindowSize(hwnd, out var width, out var height) ||
                        width < MinimumGameWindowWidth ||
                        height < MinimumGameWindowHeight)
                    {
                        LogThrottled(
                            log,
                            (int)candidatePid,
                            isStartGate: false,
                            $"Visible window candidate PID={candidatePid} ({processName}) skipped: window {width}x{height} is too small for a game.");
                        return true;
                    }

                    var startedAtUtc = TryGetProcessStartTimeUtc(process);
                    var area = (long)width * height;
                    var score = ScoreVisibleWindowCandidate(area, startedAtUtc, nowUtc);
                    if (score <= 0)
                    {
                        score = 1;
                    }

                    var candidate = new VisibleWindowCandidate((int)candidatePid, processName, area, startedAtUtc, score);

                    if (bestCandidate != null &&
                        candidate.Score < bestCandidate.Score)
                    {
                        return true;
                    }

                    if (bestCandidate != null &&
                        candidate.Score == bestCandidate.Score &&
                        candidate.Area < bestCandidate.Area)
                    {
                        return true;
                    }

                    bestCandidate = candidate;
                }
                catch (Exception ex)
                {
                    // Never drop a window candidate silently: a game protected by
                    // anti-cheat, or any other query failure, must be visible in the
                    // trace instead of silently disabling game detection.
                    log?.Invoke($"Visible window candidate PID={candidatePid} skipped: {ex.GetType().Name}: {ex.Message}");
                }

                return true;
            }, IntPtr.Zero);

            if (bestCandidate != null)
            {
                var ageText = bestCandidate.StartedAtUtc.HasValue
                    ? $"{Math.Max(0, (nowUtc - bestCandidate.StartedAtUtc.Value).TotalSeconds):F0}s"
                    : "unknown";
                log?.Invoke(
                    $"Visible game fallback candidate detected behind IconGrid foreground: PID={bestCandidate.Pid} Name={bestCandidate.ProcessName} Area={bestCandidate.Area} Score={bestCandidate.Score} Age={ageText}");
            }

            return bestCandidate?.Pid;
        }
        catch (Exception ex)
        {
            log?.Invoke($"Visible game fallback detection failed: {ex.Message}");
            return null;
        }
    }

    private static DateTime? TryGetProcessStartTimeUtc(Process process)
    {
        try
        {
            return process.StartTime.ToUniversalTime();
        }
        catch
        {
            return null;
        }
    }

    private static int ScoreVisibleWindowCandidate(long area, DateTime? startedAtUtc, DateTime nowUtc)
    {
        var score = (int)Math.Min(500_000L, area / 2_500L);
        if (!startedAtUtc.HasValue)
        {
            return score;
        }

        var age = nowUtc - startedAtUtc.Value;
        if (age <= RecentVisibleWindowLaunchGracePeriod)
        {
            score += 1_000_000;
            score += (int)Math.Max(0, (RecentVisibleWindowLaunchGracePeriod - age).TotalMilliseconds / 10.0);
            return score;
        }

        if (age >= StaleVisibleWindowPenaltyAge)
        {
            score -= 200_000;
        }

        return score;
    }

    /// <summary>
    /// Returns true ONLY when module enumeration SUCCEEDS and proves the
    /// process has no graphics API DLLs loaded. This is a safe, conservative
    /// filter: it will never reject a game.
    ///
    /// When the enumeration is unavailable (elevated anti-cheat process
    /// denying TH32CS_SNAPMODULE, AppContainer-isolated UWP/GamePass process
    /// with hidden module lists), the method returns FALSE — we let the
    /// native FPS agent probe the process instead.
    /// </summary>
    private static bool IsNonRenderingProcess(int pid)
    {
        if (pid <= 0)
        {
            return false;
        }

        var snapshot = CreateToolhelp32Snapshot(Th32csSnapmodule, (uint)pid);
        if (snapshot == IntPtr.Zero || snapshot == (IntPtr)(-1))
        {
            // Snapshot unavailable — don't reject. Anti-cheat and UWP
            // processes may block this API.
            return false;
        }

        try
        {
            var entry = new MODULEENTRY32W();
            entry.dwSize = (uint)Marshal.SizeOf<MODULEENTRY32W>();

            if (!Module32FirstW(snapshot, ref entry))
            {
                // Cannot enumerate modules — don't reject.
                return false;
            }

            do
            {
                foreach (var graphicsDll in GraphicsApiDlls)
                {
                    if (string.Equals(entry.szModule, graphicsDll, StringComparison.OrdinalIgnoreCase))
                    {
                        // Found a graphics DLL — process COULD be a game.
                        // Do not skip it.
                        // Exit early since we found positive evidence.
                        return false;
                    }
                }
            } while (Module32NextW(snapshot, ref entry));

            // Module enumeration succeeded, and ZERO graphics DLLs were found.
            // This process is definitely NOT a game (e.g. Notepad, Paint).
            return true;
        }
        catch
        {
            // Exception during enumeration — don't reject.
            return false;
        }
        finally
        {
            // A Toolhelp snapshot is a real kernel HANDLE — it must be closed with
            // CloseHandle. FreeHGlobal (used before) does nothing for it, so every call
            // leaked one handle (the check runs for each foreground/visible candidate).
            if (snapshot != IntPtr.Zero && snapshot != (IntPtr)(-1))
            {
                try { CloseHandle(snapshot); } catch { }
            }
        }
    }

    // Windows shell windows: the desktop, the taskbar and the task view. They are
    // screen-sized, visible, and owned by explorer.exe — so without this check they
    // pass the "looks like a game window" test and explorer.exe gets classified as
    // a game (it then became a sticky target and blocked the real game).
    //
    // This is a STRUCTURAL rule (window class), deliberately not an app-name
    // blocklist, so it cannot go stale the way a name list does.
    private static readonly string[] ShellWindowClasses =
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "MultitaskingViewFrame", "TaskListThumbnailWnd", "XamlExplorerHostIslandWindow"
    };

    private static bool IsShellWindowClass(IntPtr hwnd, out string className)
    {
        className = string.Empty;

        try
        {
            var buffer = new System.Text.StringBuilder(256);
            if (GetClassName(hwnd, buffer, buffer.Capacity) <= 0)
            {
                return false;
            }

            className = buffer.ToString();
            foreach (var shellClass in ShellWindowClasses)
            {
                if (string.Equals(className, shellClass, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }
        catch
        {
        }

        return false;
    }

    private static bool LooksLikeOverlayWindow(IntPtr hwnd)
    {
        try
        {
            var exStyle = GetExtendedWindowStyle(hwnd);
            if ((exStyle & WsExNoActivate) != 0)
            {
                return true;
            }

            if ((exStyle & WsExToolWindow) != 0)
            {
                return true;
            }

            if ((exStyle & WsExTransparent) != 0)
            {
                return true;
            }

            if ((exStyle & WsExLayered) != 0 && (exStyle & WsExTopmost) != 0)
            {
                return true;
            }
        }
        catch
        {
        }

        return false;
    }

    private static long GetExtendedWindowStyle(IntPtr hwnd)
    {
        if (IntPtr.Size == 8)
        {
            return GetWindowLongPtr64(hwnd, GwlExStyle).ToInt64();
        }

        return GetWindowLong32(hwnd, GwlExStyle);
    }

    private static bool IsLikelyGameForegroundWindow(IntPtr hwnd, string processName, Action<string>? log)
    {
        if (!IsWindowVisible(hwnd))
        {
            log?.Invoke($"Rejecting foreground PID because window is not visible. Name={processName}");
            return false;
        }

        if (IsShellWindowClass(hwnd, out var shellClassName))
        {
            log?.Invoke($"Rejecting foreground PID because the window is a Windows shell window. Name={processName} Class={shellClassName}");
            return false;
        }

        if (IsIconic(hwnd))
        {
            log?.Invoke($"Rejecting foreground PID because window is minimized. Name={processName}");
            return false;
        }

        if (!GetWindowRect(hwnd, out var rect))
        {
            log?.Invoke($"Rejecting foreground PID because window rect could not be read. Name={processName}");
            return false;
        }

        var width = Math.Max(0, rect.Right - rect.Left);
        var height = Math.Max(0, rect.Bottom - rect.Top);
        if (width < MinimumGameWindowWidth || height < MinimumGameWindowHeight)
        {
            log?.Invoke($"Rejecting foreground PID because window is too small for a likely game. Name={processName} Size={width}x{height}");
            return false;
        }

        // A game owns a PRESENTATION SURFACE: frameless (fullscreen/borderless) or covering
        // the whole monitor. A normal decorated desktop window — Path of Building, browsers,
        // Discord, VS Code — presents frames through DXGI exactly like a game, but it is not
        // a game surface and must not drive the gaming overlay. Games launched from IconGrid
        // are unaffected: they go through the trusted config-target path.
        if (!HasGamePresentationSurface(hwnd, width, height, out var surfaceReason))
        {
            // A windowed game (normal title bar) must keep working regardless of how it was
            // started, so a decorated window is still accepted when the process holds
            // game-like dedicated VRAM. Path of Building and other Electron/browser windows
            // stay far below that floor, so this does not re-open the presents-only hole.
            GetWindowThreadProcessId(hwnd, out var surfacePidValue);
            var peakBytes = GameVramEvidence.GetPeakBytes((int)surfacePidValue, DateTime.UtcNow) ?? 0;
            if (peakBytes < GameVramEvidence.ConfirmBytes)
            {
                LogThrottled(
                    log,
                    (int)surfacePidValue,
                    isStartGate: false,
                    $"Rejecting foreground PID because the window is not a game presentation surface ({surfaceReason}) and dedicated VRAM peak {GpuProcessMemory.Format(peakBytes)} is below the game floor. Name={processName} Size={width}x{height}");
                return false;
            }

            log?.Invoke(
                $"Accepting foreground PID {(int)surfacePidValue} ({processName}) with a decorated window: dedicated VRAM peak {GpuProcessMemory.Format(peakBytes)} is game-like.");
        }

        return true;
    }

    /// <summary>
    /// Delegates to the single shared definition in <see cref="GamePresentationSurface"/>.
    /// </summary>
    private static bool HasGamePresentationSurface(IntPtr hwnd, int width, int height, out string reason)
        => GamePresentationSurface.IsGameSurfaceWindow(hwnd, out reason);


}
