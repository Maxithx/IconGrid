using System;
using System.Runtime.InteropServices;

namespace IconGrid.Helpers.Hardware;

/// <summary>
/// THE single definition of a "game presentation surface": a window that belongs to a game,
/// as opposed to an ordinary desktop window that also renders through the GPU.
///
/// <para>A game window is either frameless (<c>WS_POPUP</c>, used by fullscreen and borderless
/// games) or covers (almost) the whole monitor. Path of Building, browsers, Discord, VS Code
/// and WebView2 apps present frames through DXGI exactly like a game, but they use a normal
/// decorated window — which is why they must never drive the gaming overlay.</para>
///
/// <para>Structural evidence only: no process names, no module lists.</para>
/// </summary>
internal static class GamePresentationSurface
{
    public const int MinimumWidth = 960;
    public const int MinimumHeight = 540;

    private const int GwlStyle = -16;
    private const int WsCaption = 0x00C00000;
    private const int WsThickFrame = 0x00040000;
    private const uint MonitorDefaultToNearest = 2;
    private const double CoverageThreshold = 0.98;

    // CharSet.Unicode matches the explicit "W" entry point: without it the marshaller first
    // probes the ANSI-mangled name (GetWindowLongWA) before falling back to the real export.
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", CharSet = CharSet.Unicode)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    /// <summary>
    /// True when the window is a game presentation surface AND large enough to be a game.
    /// <paramref name="reason"/> explains the decision for the trace log.
    /// </summary>
    public static bool IsGameSurfaceWindow(IntPtr hwnd, out string reason)
    {
        reason = string.Empty;

        try
        {
            if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd))
            {
                reason = "window is not visible";
                return false;
            }

            if (!GetWindowRect(hwnd, out var rect))
            {
                reason = "window rect could not be read";
                return false;
            }

            var width = Math.Max(0, rect.Right - rect.Left);
            var height = Math.Max(0, rect.Bottom - rect.Top);
            if (width < MinimumWidth || height < MinimumHeight)
            {
                reason = $"window {width}x{height} is too small for a game";
                return false;
            }

            var style = GetWindowLong32(hwnd, GwlStyle);
            var hasCaption = (style & WsCaption) == WsCaption;
            var hasThickFrame = (style & WsThickFrame) == WsThickFrame;
            if (!hasCaption && !hasThickFrame)
            {
                reason = "frameless presentation surface";
                return true;
            }

            var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (monitor != IntPtr.Zero)
            {
                var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(monitor, ref info))
                {
                    var monitorWidth = Math.Max(0, info.rcMonitor.Right - info.rcMonitor.Left);
                    var monitorHeight = Math.Max(0, info.rcMonitor.Bottom - info.rcMonitor.Top);
                    if (monitorWidth > 0 && monitorHeight > 0)
                    {
                        var coverageWidth = (double)width / monitorWidth;
                        var coverageHeight = (double)height / monitorHeight;
                        if (coverageWidth >= CoverageThreshold && coverageHeight >= CoverageThreshold)
                        {
                            reason = $"covers {coverageWidth:P0} x {coverageHeight:P0} of the monitor";
                            return true;
                        }

                        reason = $"decorated window covering only {coverageWidth:P0} x {coverageHeight:P0} of the monitor";
                        return false;
                    }
                }
            }

            reason = "decorated window (monitor size unknown)";
            return false;
        }
        catch (Exception ex)
        {
            // Unknown must not block detection.
            reason = $"window style could not be read ({ex.Message})";
            return true;
        }
    }

    /// <summary>
    /// True when the process owns at least one window that is a game presentation surface.
    /// Used as the final gate before the launcher/overlay treats a tracked PID as a game.
    /// </summary>
    public static bool HasGameSurface(int pid, out string reason)
    {
        if (pid <= 0)
        {
            reason = "invalid pid";
            return false;
        }

        var found = false;
        var sawVisibleWindow = false;
        var lastReason = "no window found for the process";

        try
        {
            EnumWindows((hwnd, _) =>
            {
                GetWindowThreadProcessId(hwnd, out var windowPid);
                if ((int)windowPid != pid || !IsWindowVisible(hwnd))
                {
                    return true;
                }

                sawVisibleWindow = true;

                if (IsGameSurfaceWindow(hwnd, out var windowReason))
                {
                    lastReason = windowReason;
                    found = true;
                    return false;
                }

                lastReason = windowReason;
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            reason = $"window enumeration failed ({ex.Message})";
            return true; // unknown must not block
        }

        if (found)
        {
            reason = lastReason;
            return true;
        }

        // No visible window at all (the game is minimised or hidden): unknown, so do not
        // reject. A minimised game is still a game, and the overlay/transparency must not
        // flip to "not in game" just because the user minimised it.
        if (!sawVisibleWindow)
        {
            reason = "no visible window (unknown)";
            return true;
        }

        reason = lastReason;
        return false;
    }
}
