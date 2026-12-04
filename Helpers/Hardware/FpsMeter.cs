using System;
using System.Threading;

namespace IconGrid.Helpers.Hardware;

/// <summary>
/// Stores and smooths the live FPS values that the elevated hardware-monitor agent receives
/// from the native ETW FPS worker (shared memory, with the state file as fallback).
///
/// <para>The meter does not measure anything itself: it keeps the live value plus an
/// exponentially smoothed trend, and decays both to "--" when the feed goes stale so the
/// launcher and gaming overlay never keep showing a frozen number after a game closes.</para>
///
/// <para>GPU utilisation is deliberately NOT used as an FPS estimate — percentage load has no
/// fixed relationship to frames per second.</para>
/// </summary>
internal sealed class FpsMeter : IDisposable
{
    // 50 Hz. The decay factors below are tuned for a 50 Hz tick (a 2 ms tick decayed FPS to
    // "--" roughly ten times faster than intended and woke the CPU 500 times per second).
    private const int PollIntervalMs = 20;

    // 85% decay per tick when no new data arrives; the live value falls faster than the trend.
    private const double FpsDecayFactor = 0.85;
    private const double LiveFpsDecayFactor = 0.55;
    private const double FpsThreshold = 0.5;
    private const double DefaultResponsiveness = 1.0;
    private static readonly TimeSpan ExternalFeedTimeout = TimeSpan.FromSeconds(2);

    private readonly System.Threading.Timer _pollTimer;
    private readonly Action<string>? _log;
    private readonly object _sync = new();
    private readonly double _emaAlpha;

    private bool _disposed;
    private double _smoothedFps;
    private double _liveFps;
    private double _externalFps = -1;
    private DateTime _lastExternalFeed = DateTime.MinValue;
    private bool _stickyHold; // when true, do not decay — keep the last known value
    private double _lastKnownFps; // cached value for sticky-hold fallback

    public FpsMeter(double responsiveness = DefaultResponsiveness, Action<string>? log = null)
    {
        _log = log;
        _emaAlpha = Math.Max(0.15, Math.Min(1.0, responsiveness));
        _pollTimer = new System.Threading.Timer(PollTimerCallback, null, PollIntervalMs, PollIntervalMs);
    }

    /// <summary>
    /// Feeds a real FPS sample from the native ETW worker. This is the primary data source.
    /// </summary>
    public void SetFps(double fps)
    {
        lock (_sync)
        {
            _externalFps = fps;
            _lastExternalFeed = DateTime.UtcNow;
            _liveFps = fps;
            _smoothedFps = (_smoothedFps * (1.0 - _emaAlpha)) + (fps * _emaAlpha);
            _lastKnownFps = _smoothedFps; // cache for sticky-hold fallback
        }
    }

    /// <summary>
    /// Called when the sticky target holds a game PID but native FPS data is stale. Prevents
    /// the display from decaying to "--" while the game is alive but rendering slowly (for
    /// example while it is in the background).
    /// </summary>
    public void SetStickyHold(bool active)
    {
        lock (_sync)
        {
            _stickyHold = active;
            if (active && _lastKnownFps > FpsThreshold)
            {
                // The poll timer may already have decayed the values while waiting for the
                // next agent snapshot; restore the last known FPS.
                _liveFps = _lastKnownFps;
                _smoothedFps = _lastKnownFps;
                _lastExternalFeed = DateTime.UtcNow; // prevent immediate re-decay
            }
        }
    }

    public FpsSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            return new FpsSnapshot(
                _liveFps,
                _smoothedFps,
                FormatFps(_liveFps),
                FormatFps(_smoothedFps));
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _pollTimer.Dispose();
    }

    /// <summary>
    /// Ticks at 50 Hz: keeps a fresh external feed, holds during sticky-hold, and otherwise
    /// decays the values toward "--".
    /// </summary>
    private void PollTimerCallback(object? state)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            lock (_sync)
            {
                if (_externalFps >= 0 && (DateTime.UtcNow - _lastExternalFeed) <= ExternalFeedTimeout)
                {
                    return;
                }

                if (_stickyHold)
                {
                    return;
                }

                if (_liveFps > FpsThreshold)
                {
                    _liveFps *= LiveFpsDecayFactor;
                    if (_liveFps < FpsThreshold)
                    {
                        _liveFps = 0;
                    }
                }

                if (_smoothedFps > FpsThreshold)
                {
                    _smoothedFps *= FpsDecayFactor;
                    if (_smoothedFps < FpsThreshold)
                    {
                        _smoothedFps = 0;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"[FpsMeter] Error: {ex.Message}");
        }
    }

    private static string FormatFps(double fps)
    {
        return fps <= FpsThreshold ? "--" : Math.Round(fps).ToString("F0");
    }
}

internal readonly record struct FpsSnapshot(
    double LiveFps,
    double SmoothedFps,
    string LiveFpsFormatted,
    string SmoothedFpsFormatted);
