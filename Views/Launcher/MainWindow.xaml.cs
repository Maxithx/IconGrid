using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;
using System.Drawing;
using System.Windows.Threading;
using IconGrid.Helpers;
using IconGrid.Helpers.Hardware;
using IconGrid.Helpers.Settings;
using IconGrid.Models;
using IconGrid.ViewModels;
using IconGrid.ViewModels.Launcher;
using Microsoft.VisualBasic;
using Microsoft.Win32;
using RadioButton = System.Windows.Controls.RadioButton;
using Forms = System.Windows.Forms;

namespace IconGrid.Views.Launcher
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _viewModel;
        private readonly PawnIoWarningController _pawnIoWarningController;
        private readonly MonitorPollingController _monitorPollingController;
        private readonly LauncherWindowInterop _windowInterop;
        private LauncherWindowModeController? _windowModeController;
        private DevOverlayController? _devOverlayController;
        private LauncherDragDropHelper? _dragDropHelper;
        private LauncherShortcutActions? _shortcutActions;
        private LayoutMenuController? _layoutMenuController;
        private bool _isAnimatingHeight = true;
        private readonly DispatcherTimer? _autoHideTimer;
        private static readonly string PowerShellPath = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe");
        private const uint MONITOR_DEFAULTTONEAREST = 2;

        private bool _skipSavingLocation;
        private bool _isShuttingDown;

        /// <summary>
        /// When the gaming overlay was last closed. The overlay's close button sits at almost the
        /// same screen position as the launcher's own close button, and the launcher is restored
        /// under the cursor when the overlay closes — a click that lands on the launcher X right
        /// after that is the tail of the overlay click, not a request to quit IconGrid.
        /// </summary>
        private DateTime _overlayClosedAtUtc = DateTime.MinValue;

        /// <summary>
        /// Coalesces launcher position saves. Dragging and the slide-up animation raise
        /// LocationChanged dozens of times per second, and every save serializes the whole
        /// config and rewrites config.json through the atomic writer. One write after the
        /// window has settled keeps the same result at a fraction of the I/O.
        /// </summary>
        private readonly DispatcherTimer _positionSaveDebounce;

        private double _lastLoggedLeft = double.NaN;
        private double _lastLoggedTop = double.NaN;
        private readonly SettingsWindowCoordinator _settingsWindowCoordinator = new();
        private readonly GamingOverlayWindowCoordinator _gamingOverlayWindowCoordinator = new();
        private readonly TrayIconController _trayIcon;

        public MainWindow()
        {
            InitializeComponent();
            var baseTitle = Title ?? string.Empty;

            _viewModel = new MainViewModel();
            _trayIcon = new TrayIconController(LogTrace);
            _trayIcon.RestoreRequested += (_, _) => Dispatcher.BeginInvoke(new Action(RestoreFromTray));
            _trayIcon.SettingsRequested += (_, _) => Dispatcher.BeginInvoke(new Action(OpenSettingsFromTray));
            _trayIcon.ExitRequested += (_, _) => Dispatcher.BeginInvoke(new Action(ExitApplication));
            StateChanged += (_, _) =>
            {
                // Central place for the tray icon: any minimisation of a launcher that has no
                // taskbar button (the floating bar) puts IconGrid in the notification area.
                // The game "minimise to taskbar" flow keeps ShowInTaskbar = true, so it still
                // gets a taskbar button and no tray icon.
                if (WindowState == WindowState.Minimized && !ShowInTaskbar)
                {
                    ShowTrayIcon();
                }
                else
                {
                    _trayIcon.Hide();
                }
            };
            _pawnIoWarningController = new PawnIoWarningController(_viewModel);
            _monitorPollingController = new MonitorPollingController(_viewModel);
            _windowInterop = new LauncherWindowInterop(this, _viewModel, baseTitle, LogTrace);
            DataContext = _viewModel;
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;
            ThemeHelper.ThemeChanged += ThemeHelper_ThemeChanged;
            SizeChanged += (_, _) => Dispatcher.BeginInvoke(UpdateHeaderHeightFromVisuals, DispatcherPriority.Background);
            _shortcutActions = new LauncherShortcutActions(
                this,
                _viewModel,
                PowerShellPath,
                ShowInputBox);
            _shortcutActions.LoadWindowsShortcuts();
            _shortcutActions.RefreshWindowsShortcutIcons();
            _shortcutActions.ApplyWindowsShortcutLanguage();
            _layoutMenuController = new LayoutMenuController(
                this,
                _viewModel,
                () => _windowInterop.Handle,
                LogTrace,
                ShowGamingOverlay,
                RefreshLayoutCardSelection);

            _autoHideTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _autoHideTimer.Tick += AutoHideTimer_Tick;

            _positionSaveDebounce = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(400)
            };
            _positionSaveDebounce.Tick += (_, _) =>
            {
                _positionSaveDebounce.Stop();
                SaveLauncherPositionNow();
            };
            _windowModeController = new LauncherWindowModeController(
                this,
                _viewModel,
                _autoHideTimer,
                _monitorPollingController.SetPollingEnabled);
            _devOverlayController = new DevOverlayController(this, _viewModel);
            _dragDropHelper = new LauncherDragDropHelper(_viewModel, IsOverLauncherTile);

            _viewModel.GameLaunched += OnGameLaunched;
            _viewModel.GameExited += OnGameExited;
            _viewModel.ShowGamingOverlayRequested += OnShowGamingOverlayRequested;
            _gamingOverlayWindowCoordinator.OverlayClosed += OnGamingOverlayClosed;

            // Monitor hot-plug / resolution / scaling changes: the launcher must not stay on a
            // screen that no longer exists (dock undocked, second monitor unplugged). Re-apply
            // the work-area rules above instead of waiting for the next restart.
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
            Closed += (_, _) => Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;

            _monitorPollingController.Start();
            _pawnIoWarningController.Update();
            LogTrace($"MainWindow created. Elevated={IsCurrentProcessElevated()}");

            ResizeMode = ResizeMode.NoResize;

            _windowInterop.ApplyDynamicIcon();
            _devOverlayController.Initialize();
        }

        private bool IsOverLauncherTile(DependencyObject? obj)
        {
            while (obj != null)
            {
                if (obj is System.Windows.Controls.Button btn && btn.DataContext is LauncherItem)
                {
                    return true;
                }

                obj = VisualTreeHelper.GetParent(obj);
            }

            return false;
        }

        private void ThemeHelper_ThemeChanged(object? sender, ThemeSnapshot e)
        {
            // Ensure icon updates when Windows accent/theme changes while the app is running.
            Dispatcher.BeginInvoke(() => _ = _windowInterop.RefreshTaskbarIconAsync(), DispatcherPriority.Background);
        }
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            _windowInterop.Initialize();

            // Capture measured header height once layout is available.
            Dispatcher.BeginInvoke(UpdateHeaderHeightFromVisuals, DispatcherPriority.Loaded);
        }
        private void EnterFullMode()
        {
            _windowModeController?.EnterFullMode();
        }

        /// <summary>
        /// Applies the saved size and position before the window is shown, so the
        /// first visible frame is already at the final location instead of jumping
        /// there from the small startup size.
        /// </summary>
        public void PrepareForShow()
        {
            _windowModeController?.PrepareForShow();
        }

        /// <summary>
        /// Called when a second IconGrid launch asks this (the running) instance to
        /// come to the foreground. Part of the single-instance guard: the second
        /// process exits instead of becoming a duplicate launcher/agent.
        /// </summary>
        public void ActivateFromSecondInstance()
        {
            try
            {
                _trayIcon.Hide();
                if (WindowState == WindowState.Minimized)
                {
                    ShowInTaskbar = false;
                    WindowState = WindowState.Normal;
                }

                Show();
                EnterFullMode();
                Activate();
            }
            catch (Exception ex)
            {
                LogTrace($"ActivateFromSecondInstance failed: {ex}");
            }
        }

        private void ClampWindowToWorkArea()
        {
            _windowModeController?.ClampWindowToWorkArea();
        }

        /// <summary>
        /// Raised by Windows on display hot-plug, resolution change and scaling change. The
        /// launcher may now sit on a monitor that no longer exists, so the position is
        /// re-validated: fully clamped inside a screen when multi-monitor dragging is off,
        /// otherwise only rescued when it no longer touches any screen.
        /// </summary>
        private void SystemEvents_DisplaySettingsChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    LogTrace("[Launcher] Display settings changed; re-validating window position.");
                    _viewModel.NotifyWorkAreaChanged();

                    if (_viewModel.AllowMultiMonitorDrag)
                    {
                        _windowModeController?.EnsureVisibleOnSomeMonitor();
                    }
                    else
                    {
                        _windowModeController?.ClampWindowToWorkArea();
                    }
                }
                catch (Exception ex)
                {
                    LogTrace($"[Launcher] Display-settings reposition failed: {ex.Message}");
                }
            }), DispatcherPriority.Background);
        }

        private void LogTrace(string message)
        {
            try
            {
                var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var folder = Path.Combine(appData, "IconGrid");
                Directory.CreateDirectory(folder);
                var logPath = Path.Combine(folder, "trace.log");
                var line = $"[{DateTime.Now:O}] {message}{Environment.NewLine}";
                File.AppendAllText(logPath, line);
            }
            catch
            {
                // ignore logging issues
            }
        }

        private static bool IsCurrentProcessElevated()
        {
            try
            {
                using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                var principal = new System.Security.Principal.WindowsPrincipal(identity);
                return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            EnterFullMode();
            Dispatcher.BeginInvoke(UpdateHeaderHeightFromVisuals, DispatcherPriority.Background);

        }

        private void Window_Activated(object sender, EventArgs e)
        {
            _skipSavingLocation = false;
        }

        private void Window_Deactivated(object sender, EventArgs e)
        {
            _skipSavingLocation = true;
        }

        private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // no-op; we no longer need to reset positions after WinKey
        }

        private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (string.Equals(e.PropertyName, nameof(MainViewModel.IsOverlayOpen), StringComparison.OrdinalIgnoreCase))
            {
                // If overlay is closing, we want to suppress the window height animation that would normally fire.
                if (!_viewModel.IsOverlayOpen)
                {
                    _isAnimatingHeight = false;
                }
            }

            if (string.Equals(e.PropertyName, nameof(MainViewModel.Language), StringComparison.OrdinalIgnoreCase))
            {
                _shortcutActions?.LoadWindowsShortcuts();
                _shortcutActions?.ApplyWindowsShortcutLanguage();
            }

            // Handle Dynamic Layout when icon panel expands/collapses
            if (string.Equals(e.PropertyName, nameof(MainViewModel.WindowDesiredHeightEffective), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.PropertyName, nameof(MainViewModel.WindowDesiredWidth), StringComparison.OrdinalIgnoreCase))
            {
                var durationMs = (_viewModel.EnableSlideUpAnimation && _isAnimatingHeight) ? _viewModel.WindowAnimationDurationMs : 0;
                var duration = TimeSpan.FromMilliseconds(durationMs);
                var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };

                if (string.Equals(e.PropertyName, nameof(MainViewModel.WindowDesiredHeightEffective), StringComparison.OrdinalIgnoreCase))
                {
                    var heightAnim = new DoubleAnimation(_viewModel.WindowDesiredHeightEffective, duration) { EasingFunction = ease };
                    this.BeginAnimation(HeightProperty, heightAnim);
                }
                else // Width
                {
                    // Animate width change with a shorter duration
                    var widthAnim = new DoubleAnimation(_viewModel.WindowDesiredWidth, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease };
                    this.BeginAnimation(WidthProperty, widthAnim);
                }

                // Reset the flag so subsequent height changes are animated again.
                _isAnimatingHeight = true;
            }

        if (string.Equals(e.PropertyName, nameof(MainViewModel.LayoutIconGridSlot), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(e.PropertyName, nameof(MainViewModel.LayoutPreset), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(e.PropertyName, nameof(MainViewModel.AccentBrush), StringComparison.OrdinalIgnoreCase))
        {
            // Keep the layout card highlighting in sync when preset or slot changes.
            Dispatcher.BeginInvoke(RefreshLayoutCardSelection, DispatcherPriority.Input);
        }

        if (string.Equals(e.PropertyName, nameof(MainViewModel.LayoutReserveIconGridSlot), StringComparison.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(RefreshLayoutCardSelection, DispatcherPriority.Input);
        }

        if (string.Equals(e.PropertyName, nameof(MainViewModel.ShowDevOverlay), StringComparison.OrdinalIgnoreCase))
        {
            _devOverlayController?.UpdateVisibility();
        }

        if (string.Equals(e.PropertyName, nameof(MainViewModel.LauncherHideMode), StringComparison.OrdinalIgnoreCase))
        {
            _windowModeController?.ApplyIdleHideMode();
        }

        if (string.Equals(e.PropertyName, nameof(MainViewModel.IsSettingsWindowOpen), StringComparison.OrdinalIgnoreCase))
        {
            if (!_viewModel.IsSettingsWindowOpen)
            {
                // Settings window just closed — mouse is likely outside the launcher.
                // Restart the idle auto-hide timer so it can fire naturally.
                _windowModeController?.HandleMouseLeave();
            }
        }

        if (string.Equals(e.PropertyName, nameof(MainViewModel.AccentBrush), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(e.PropertyName, nameof(MainViewModel.IsLightTheme), StringComparison.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => _ = _windowInterop.RefreshTaskbarIconAsync(), DispatcherPriority.Background);
        }
    }

    private void UpdateHeaderHeightFromVisuals()
    {
        try
        {
            var top = TopBarGrid?.ActualHeight ?? 0;
            var tabs = TabsBorder?.ActualHeight ?? 0;
            var measured = top + tabs;
            _viewModel.SetHeaderHeight(measured);
        }
        catch (Exception ex)
        {
            LogTrace($"UpdateHeaderHeightFromVisuals failed: {ex}");
        }
    }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            MinimizeToTray();
        }

        /// <summary>
        /// Minimises the launcher into the notification area instead of the taskbar. IconGrid
        /// is a floating bar with no taskbar button, so a tray icon is the only way back (and it
        /// is what users expect from a minimised launcher).
        /// </summary>
        private void MinimizeToTray()
        {
            try
            {
                // No taskbar button: the tray icon is the only way back. The StateChanged
                // handler shows it as soon as the window is actually minimised.
                ShowInTaskbar = false;
                WindowState = WindowState.Minimized;
                LogTrace("Launcher minimised to the tray.");
            }
            catch (Exception ex)
            {
                LogTrace($"MinimizeToTray failed: {ex.Message}");
            }
        }

        private void ShowTrayIcon()
        {
            _trayIcon.Show(
                _viewModel.TrayTooltip,
                _viewModel.TrayShowLauncherLabel,
                _viewModel.TraySettingsLabel,
                _viewModel.TrayExitLabel);
        }

        /// <summary>
        /// Restores the launcher from the tray icon (left click or "open" menu item).
        /// </summary>
        private void RestoreFromTray()
        {
            try
            {
                _trayIcon.Hide();
                ShowInTaskbar = false;
                Show();
                if (WindowState == WindowState.Minimized)
                {
                    WindowState = WindowState.Normal;
                }

                EnterFullMode();
                Activate();
                Topmost = true;
                Topmost = false;
                LogTrace("Launcher restored from the tray.");
            }
            catch (Exception ex)
            {
                LogTrace($"RestoreFromTray failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Tray "settings" entry: restore the launcher first so the settings window is not
        /// opened from a hidden owner, then open the settings window.
        /// </summary>
        private void OpenSettingsFromTray()
        {
            RestoreFromTray();
            MoreButton_Click(this, new RoutedEventArgs());
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            // See _overlayClosedAtUtc: ignore the click that is really the tail of the overlay's
            // own close click, otherwise the launcher (and the whole app) quits by accident.
            if (DateTime.UtcNow - _overlayClosedAtUtc < TimeSpan.FromMilliseconds(700))
            {
                LogTrace("[Launcher] Ignoring close button click right after the gaming overlay closed.");
                return;
            }

            ExitApplication();
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            // If the launcher is idle-hidden, a click on the peek strip should show it
            // instead of starting a drag.
            if (_windowModeController?.IsIdleHideActive == true && _windowModeController.IsHidden)
            {
                _windowModeController.PeekStripClicked();
                e.Handled = true;
                return;
            }

            DragMove();

            // Clamp to work area after drag so the user can't pull the window
            // entirely off-screen. Multi-monitor drag bypasses clamping when
            // the AllowMultiMonitorDrag flag is set.
            if (!_viewModel.AllowMultiMonitorDrag)
            {
                _windowModeController?.ClampWindowToWorkArea();
            }
        }




        private void RefreshLayoutCardSelection()
        {
            try
            {
                var accent = _viewModel.AccentBrush;
                var normal = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(31, 41, 55));
                var dim = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(156, 163, 175));

                if (LayoutCardsHost == null)
                    return;

                foreach (var child in LayoutCardsHost.Children)
                {
                    if (child is Border card)
                    {
                        foreach (var button in FindVisualChildren<System.Windows.Controls.Button>(card))
                        {
                            if (button.Tag is not string tag)
                                continue;

                            if (tag.Contains("Link"))
                            {
                                var linkParts = tag.Split('|');
                                if (linkParts.Length == 4 && int.TryParse(linkParts[2], out var la) && int.TryParse(linkParts[3], out var lb))
                                {
                                    var active = _viewModel.LayoutLinks.TryGetValue(_viewModel.LayoutPreset, out var link) && link.Length == 2 && link[0] == la && link[1] == lb;
                                    button.Background = active ? accent : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225));
                                    button.BorderBrush = active ? accent : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184));
                                    if (button.Content is TextBlock tb)
                                    {
                                        tb.Foreground = active ? System.Windows.Media.Brushes.White : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42));
                                    }
                                }
                            }
                                else
                                {
                                    if (!int.TryParse(tag, out var slot))
                                        continue;

                                    var slotEnabled = _viewModel.LayoutReserveIconGridSlot;
                                    button.IsEnabled = slotEnabled;
                                    button.Opacity = slotEnabled ? 1 : 0.6;

                                    // Highlight purely by selected slot so user clicks always show.
                                    var isMatch = slotEnabled && slot == _viewModel.LayoutIconGridSlot;

                                    // Use app accent for selected so it matches the logo color.
                                    var selectedBg = _viewModel.AccentBrush as System.Windows.Media.SolidColorBrush
                                                    ?? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(37, 99, 235));
                                    var unselectedBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(31, 41, 55)); // dark tile
                                    var unselectedBorder = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 32, 48));

                                    button.Background = isMatch ? selectedBg : unselectedBg;
                                button.BorderBrush = isMatch ? selectedBg : unselectedBorder;
                                button.BorderThickness = isMatch ? new System.Windows.Thickness(2) : new System.Windows.Thickness(0);
                                button.Foreground = System.Windows.Media.Brushes.White;

                                        if (button.Content is TextBlock tb)
                                        {
                                            var showIg = slotEnabled && isMatch;
                                            tb.Text = showIg ? "IG" : $"{slot + 1}";
                                        }
                                    }
                                }
                            }
                }
            }
            catch
            {
                // best effort
            }
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject depObj) where T : DependencyObject
        {
            if (depObj == null)
                yield break;

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(depObj); i++)
            {
                var child = VisualTreeHelper.GetChild(depObj, i);
                if (child is T t)
                    yield return t;

                foreach (var descendant in FindVisualChildren<T>(child))
                    yield return descendant;
            }
        }

        internal void ArrangeWindowsFromPreset(string presetName)
        {
            _layoutMenuController?.ArrangeWindowsFromPreset(presetName);
        }

        /// <summary>Starts the daily update check (see <see cref="ViewModels.MainViewModel"/>).</summary>
        public void StartAutomaticUpdateCheck()
        {
            _viewModel?.StartAutomaticUpdateCheck();
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // The OS close (X) must NEVER leave a headless launcher process behind.
            // ShutdownMode is OnExplicitShutdown, so merely closing the window kept
            // the process (and with it the ELEVATED hardware-monitor agent plus the
            // native FPS agent) alive. The next launch then could not take over the
            // agent mutex and inherited the stale FPS target, which made the gaming
            // overlay appear at startup with no game running.
            //
            // Route X through the exact same behaviour as the in-app close button:
            // exit completely, which also stops the elevated hardware-monitor agent
            // and the native FPS worker.
            if (!_isShuttingDown)
            {
                // Same "tail of the overlay close click" problem as CloseButton_Click: a WM_CLOSE
                // that lands within 700 ms of the overlay closing must not quit IconGrid.
                if (DateTime.UtcNow - _overlayClosedAtUtc < TimeSpan.FromMilliseconds(700))
                {
                    LogTrace("[Launcher] Ignoring window close right after the gaming overlay closed.");
                    e.Cancel = true;
                    return;
                }

                e.Cancel = true;
                ExitApplication();
                return;
            }

            _monitorPollingController.Stop();
            _autoHideTimer?.Stop();

            // Flush a pending position save so the debounce window cannot swallow the last
            // move before shutdown.
            if (_positionSaveDebounce.IsEnabled)
            {
                _positionSaveDebounce.Stop();
                SaveLauncherPositionNow();
            }

            // Same for a coalesced settings save: the last slider/checkbox change must land.
            _viewModel?.FlushPendingSettingsSave();

            HardwareMonitorTaskManager.SignalCurrentAgentToStop(LogTrace);
            if (_viewModel != null)
            {
                _viewModel.GameLaunched -= OnGameLaunched;
                _viewModel.GameExited -= OnGameExited;
                _viewModel.ShowGamingOverlayRequested -= OnShowGamingOverlayRequested;
                _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
                _viewModel.SystemMonitor.Dispose();
            }

            _gamingOverlayWindowCoordinator.OverlayClosed -= OnGamingOverlayClosed;
            _pawnIoWarningController.Close();
            _settingsWindowCoordinator.Close();
            _gamingOverlayWindowCoordinator.Close();
            ThemeHelper.ThemeChanged -= ThemeHelper_ThemeChanged;
            _windowInterop.Cleanup();
        }

        private void ExitApplication()
        {
            // Trace the caller so an accidental quit (e.g. a stray click on the launcher X right
            // after the gaming overlay closed) can be diagnosed from the trace log.
            LogTrace($"[Launcher] ExitApplication requested. Caller={new System.Diagnostics.StackTrace().GetFrame(1)?.GetMethod()?.Name}");

            // Allow Window_Closing to perform the real teardown.
            _isShuttingDown = true;

            _monitorPollingController.Stop();
            _autoHideTimer?.Stop();
            HardwareMonitorTaskManager.SignalCurrentAgentToStop(LogTrace);
            _pawnIoWarningController.Close();
            _settingsWindowCoordinator.Close();
            _gamingOverlayWindowCoordinator.Close();
            _trayIcon.Dispose();
            _windowInterop.Cleanup();
            var application = System.Windows.Application.Current;
            var windows = application?.Windows;
            if (windows != null)
            {
                foreach (var window in windows.OfType<System.Windows.Window>().ToList())
                {
                    if (window != this)
                    {
                        window.Close();
                    }
                }
            }
            application?.Shutdown();
            System.Environment.Exit(0);
        }

        // Ensure clicking a tab sets SelectedTab on the VM and closes overlays.
        private void TabToggle_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not RadioButton rb || rb.DataContext is not string tabName)
                return;

            _viewModel.IsSettingsOpen = false;

            // If the animation feature is enabled, handle the toggle/expand logic.
            if (_viewModel.EnableSlideUpAnimation)
            {
                // If the same tab is clicked, toggle the panel's visibility.
                if (string.Equals(_viewModel.SelectedTab, tabName, StringComparison.OrdinalIgnoreCase))
                {
                    _viewModel.IsIconPanelExpanded = !_viewModel.IsIconPanelExpanded;
                }
                else
                {
                    // If a different tab is clicked, always expand the panel and switch tabs.
                    _viewModel.IsIconPanelExpanded = true;
                    _viewModel.SelectedTab = tabName;
                }
            }
            else
            {
                // Default behavior when animation is disabled: just switch tabs.
                _viewModel.IsIconPanelExpanded = true; // Ensure it's always expanded
                if (!string.Equals(_viewModel.SelectedTab, tabName, StringComparison.OrdinalIgnoreCase))
                {
                    _viewModel.SelectedTab = tabName;
                }
            }
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);

            var moved = double.IsNaN(_lastLoggedLeft)
                        || Math.Abs(Left - _lastLoggedLeft) > 0.5
                        || Math.Abs(Top - _lastLoggedTop) > 0.5;
            if (moved)
            {
                LogTrace($"OnLocationChanged skip={_skipSavingLocation}, pos={Left:F1},{Top:F1}, size={Width:F1}x{Height:F1}, state={WindowState}");
                _lastLoggedLeft = Left;
                _lastLoggedTop = Top;
            }

            if (WindowState == WindowState.Normal)
            {
                if (!_skipSavingLocation)
                {
                    // Restart the debounce window: one config write after the window has
                    // stopped moving, instead of one per LocationChanged event.
                    _positionSaveDebounce.Stop();
                    _positionSaveDebounce.Start();
                }
            }
        }

        /// <summary>
        /// Writes the current launcher position to the config exactly once. Called by the
        /// debounce timer and on shutdown (so the last position is never lost).
        /// </summary>
        private void SaveLauncherPositionNow()
        {
            if (_skipSavingLocation || WindowState != WindowState.Normal)
            {
                return;
            }

            _viewModel.SaveWindowPosition(Left, Top);
        }
    }
}
