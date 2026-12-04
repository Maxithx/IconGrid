using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using IconGrid.ViewModels;

namespace IconGrid.Helpers
{
    /// <summary>
    /// Owns the periodic hardware-monitor polling that previously lived in MainWindow.xaml.cs:
    /// the 2-second DispatcherTimer, the re-entrancy guard, and the enable/disable callback
    /// used by the window-mode controller when switching full/floating mode.
    /// </summary>
    public sealed class MonitorPollingController
    {
        private static readonly TimeSpan NormalInterval = TimeSpan.FromSeconds(2);

        // While the first hardware snapshot is missing (agent still starting, LibreHardwareMonitor
        // initialising, or the UAC prompt still pending) poll quickly so CPU/GPU temperatures show
        // up the moment the agent writes its first snapshot instead of up to 2 seconds later.
        private static readonly TimeSpan WarmupInterval = TimeSpan.FromMilliseconds(400);
        private static readonly TimeSpan WarmupDuration = TimeSpan.FromSeconds(45);

        private readonly MainViewModel _viewModel;
        private readonly DispatcherTimer _monitorTimer;
        private DateTime _startedUtc = DateTime.MinValue;
        private int _monitorUpdateRunning;

        public MonitorPollingController(MainViewModel viewModel)
        {
            _viewModel = viewModel;
            _monitorTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2)
            };
            _monitorTimer.Tick += MonitorTimer_Tick;
        }

        /// <summary>
        /// Starts periodic polling and performs an immediate refresh. Call once on startup.
        /// </summary>
        public void Start()
        {
            _startedUtc = DateTime.UtcNow;
            ApplyInterval();
            _monitorTimer.Start();
            QueueUpdate();
        }

        /// <summary>
        /// Enables or disables periodic polling. Kept for the window-mode controller so full
        /// mode polls the monitor while floating mode does not.
        /// </summary>
        public void SetPollingEnabled(bool enabled)
        {
            if (enabled)
            {
                if (!_monitorTimer.IsEnabled)
                {
                    _startedUtc = DateTime.UtcNow;
                    ApplyInterval();
                    _monitorTimer.Start();
                    QueueUpdate();
                }
            }
            else
            {
                _monitorTimer.Stop();
            }
        }

        /// <summary>
        /// Stops periodic polling. Call on shutdown.
        /// </summary>
        public void Stop()
        {
            _monitorTimer.Stop();
        }

        private void MonitorTimer_Tick(object? sender, EventArgs e)
        {
            QueueUpdate();
        }

        /// <summary>
        /// Runs one monitor refresh on a worker thread.
        ///
        /// <para><see cref="SystemMonitor.Update"/> is deliberately blocking: it pings up to
        /// four targets with a 200 ms timeout each, so on an offline machine it can take
        /// ~800 ms. It must therefore never run on the UI thread. The immediate refreshes from
        /// <see cref="Start"/> and <see cref="SetPollingEnabled"/> used to call it synchronously
        /// (both run on the dispatcher), which could freeze the launcher at startup and when the
        /// window switched back from floating mode while the network was unreachable.</para>
        /// </summary>
        private void QueueUpdate()
        {
            if (Interlocked.CompareExchange(ref _monitorUpdateRunning, 1, 0) == 1)
            {
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    _viewModel.SystemMonitor.Update();
                }
                catch (Exception)
                {
                    // A failed refresh must never take the launcher down; the next tick retries.
                }
                finally
                {
                    Interlocked.Exchange(ref _monitorUpdateRunning, 0);

                    // Back to the normal 2 s cadence once the first temperatures are in.
                    try
                    {
                        _monitorTimer.Dispatcher.BeginInvoke(new Action(ApplyInterval));
                    }
                    catch
                    {
                        // The dispatcher is gone during shutdown.
                    }
                }
            });
        }

        /// <summary>
        /// Uses the fast warm-up cadence until the first CPU/GPU temperatures arrive (or the
        /// warm-up window expires), then returns to the normal 2 s poll.
        /// </summary>
        private void ApplyInterval()
        {
            var interval = IsWarmingUp() ? WarmupInterval : NormalInterval;
            if (_monitorTimer.Interval != interval)
            {
                _monitorTimer.Interval = interval;
            }
        }

        private bool IsWarmingUp()
        {
            if (DateTime.UtcNow - _startedUtc > WarmupDuration)
            {
                return false;
            }

            var monitor = _viewModel.SystemMonitor;
            return string.Equals(monitor.CpuTemp, "--", StringComparison.Ordinal)
                || string.Equals(monitor.GpuTemp, "--", StringComparison.Ordinal);
        }

    }
}