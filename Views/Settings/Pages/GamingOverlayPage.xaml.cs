using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using Newtonsoft.Json;
using IconGrid.Helpers.Hardware;
using IconGrid.Helpers.Launcher;
using IconGrid.Helpers.Settings;
using IconGrid.ViewModels;

namespace IconGrid.Views
{
    /// <summary>
    /// One row in the "default overlay scale per resolution" list.
    /// </summary>
    public sealed class ResolutionScaleEntry : INotifyPropertyChanged
    {
        private readonly Action<string, double>? _onScaleChanged;
        private double _scale;

        public string Resolution { get; }

        public double Scale
        {
            get => _scale;
            set
            {
                if (System.Math.Abs(_scale - value) < 0.005)
                    return;

                _scale = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Scale)));
                _onScaleChanged?.Invoke(Resolution, value);
            }
        }

        public ResolutionScaleEntry(string resolution, double scale, Action<string, double>? onScaleChanged)
        {
            Resolution = resolution;
            _scale = scale;
            _onScaleChanged = onScaleChanged;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public partial class GamingOverlayPage : System.Windows.Controls.UserControl, INotifyPropertyChanged
    {
        private const string DefaultLanguage = "da";
        private string _fpsSetupStatusText = "Checking...";
        private string _fpsSetupDetailsText = string.Empty;
        private bool _canRunFpsSetupFix;
        private bool _isFpsSetupReady;
        private bool _fpsSetupFixLaunched;
        private string _currentUserDisplayName = string.Empty;
        private string _currentFpsSetupGroupName = string.Empty;
        private bool _isFpsPipelineTestRunning;
        private MainViewModel? _mainViewModel;
        private string _pageTitleText = "Gaming overlay";
        private string _pageIntroText = string.Empty;
        private string _overlayTransparentBackgroundTitleText = "Transparent background";
        private string _overlayTransparentBackgroundDescriptionText = string.Empty;
        private string _overlayAutoTransparentTitleText = "Transparent while in game";
        private string _overlayAutoTransparentDescriptionText = string.Empty;
        private string _overlayTextColorTitleText = "Text color";
        private string _overlayCustomColorButtonText = "Custom color...";
        private string _overlayScaleTitleText = string.Empty;
        private string _overlayScaleIntroText = string.Empty;
        private string _overlayBackgroundHeightLabel = string.Empty;
        private string _overlayBackgroundHeightDescription = string.Empty;
        private string _fpsSetupTitleText = string.Empty;
        private string _fpsSetupIntroText = string.Empty;
        private string _refreshFpsSetupButtonText = string.Empty;
        private string _gpuPowerSavingStatusText = string.Empty;
        private string _gpuPowerSavingClockLimitMhzText = "—";
        private uint _gpuMaxSmClockMhz;
        private readonly System.Windows.Threading.DispatcherTimer _gpuStatusTimer =
            new() { Interval = System.TimeSpan.FromSeconds(1) };
        private string _runFpsSetupFixButtonText = string.Empty;
        private string _runFpsSetupFixHelpText = string.Empty;
        private string _testFpsPipelineButtonText = string.Empty;
        private string _testFpsPipelineHelpText = string.Empty;
        private string _technicalDetailsTitleText = string.Empty;
        private string _technicalDetailsIntroText = string.Empty;
        private string _readyBadgeText = "Ready";
        private string _resolutionDefaultsTitleText = string.Empty;
        private string _resolutionDefaultsIntroText = string.Empty;
        private string _overlayPositionTitleText = string.Empty;
        private string _overlayPositionIntroText = string.Empty;
        private string _gameAutoBehaviorTitleText = string.Empty;
        private string _gameAutoBehaviorIntroText = string.Empty;
        private string _gameAutoShowTitleText = string.Empty;
        private string _gameAutoShowIntroText = string.Empty;
        private string _gameAutoCloseTitleText = string.Empty;
        private string _gameAutoCloseIntroText = string.Empty;
        private string _restoreLauncherTitleText = string.Empty;
        private string _restoreLauncherIntroText = string.Empty;
        private string _gameLauncherBehaviorTitleText = string.Empty;
        private string _gameLauncherBehaviorIntroText = string.Empty;
        private string _gameResolutionTitleText = string.Empty;
        private string _gameResolutionIntroText = string.Empty;
        private string _overlayPreviewTitleText = string.Empty;
        private string _overlayPreviewIntroText = string.Empty;
        private string _showOverlayButtonText = "Show gaming overlay";
        private string _showOverlayButtonIntroText = string.Empty;
        private string _overlayContentTitleText = string.Empty;
        private string _overlayContentIntroText = string.Empty;
        private string _overlayContentHintText = string.Empty;
        private string _overlayContentClockTitleText = string.Empty;
        private string _overlayContentClockIntroText = string.Empty;
        private string _overlayContentNetworkTitleText = string.Empty;
        private string _overlayContentNetworkIntroText = string.Empty;
        private string _overlayContentCpuTitleText = string.Empty;
        private string _overlayContentCpuIntroText = string.Empty;
        private string _overlayContentGpuTitleText = string.Empty;
        private string _overlayContentGpuIntroText = string.Empty;
        private string _overlayContentFpsTitleText = string.Empty;
        private string _overlayContentFpsIntroText = string.Empty;
        private string _overlayContentGpuClockTitleText = string.Empty;
        private string _overlayContentGpuClockIntroText = string.Empty;
        private string _overlayContentFrameTimeTitleText = string.Empty;
        private string _overlayContentFrameTimeIntroText = string.Empty;
        private List<KeyValuePair<string, string>> _overlayPositionPresetItems = new();
        private List<KeyValuePair<string, string>> _gameLauncherBehaviorItems = new();
        private readonly ObservableCollection<ResolutionScaleEntry> _resolutionScaleEntries = new();

        public GamingOverlayPage()
        {
            InitializeComponent();
            DataContext = this;
            _gpuStatusTimer.Tick += (_, _) => RefreshGpuPowerSavingStatus();
            Loaded += GamingOverlayPage_Loaded;
            Unloaded += GamingOverlayPage_Unloaded;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string FpsSetupStatusText
        {
            get => _fpsSetupStatusText;
            private set => SetField(ref _fpsSetupStatusText, value);
        }

        public string FpsSetupDetailsText
        {
            get => _fpsSetupDetailsText;
            private set => SetField(ref _fpsSetupDetailsText, value);
        }

        public bool CanRunFpsSetupFix
        {
            get => _canRunFpsSetupFix;
            private set => SetField(ref _canRunFpsSetupFix, value);
        }

        public bool IsFpsSetupReady
        {
            get => _isFpsSetupReady;
            private set => SetField(ref _isFpsSetupReady, value);
        }

        public string PageTitleText
        {
            get => _pageTitleText;
            private set => SetField(ref _pageTitleText, value);
        }

        public string PageIntroText
        {
            get => _pageIntroText;
            private set => SetField(ref _pageIntroText, value);
        }

        public string OverlayTransparentBackgroundTitleText
        {
            get => _overlayTransparentBackgroundTitleText;
            private set => SetField(ref _overlayTransparentBackgroundTitleText, value);
        }

        public string OverlayTransparentBackgroundDescriptionText
        {
            get => _overlayTransparentBackgroundDescriptionText;
            private set => SetField(ref _overlayTransparentBackgroundDescriptionText, value);
        }

        public string OverlayAutoTransparentTitleText
        {
            get => _overlayAutoTransparentTitleText;
            private set => SetField(ref _overlayAutoTransparentTitleText, value);
        }

        public string OverlayAutoTransparentDescriptionText
        {
            get => _overlayAutoTransparentDescriptionText;
            private set => SetField(ref _overlayAutoTransparentDescriptionText, value);
        }

        public string OverlayTextColorTitleText
        {
            get => _overlayTextColorTitleText;
            private set => SetField(ref _overlayTextColorTitleText, value);
        }

        public string OverlayCustomColorButtonText
        {
            get => _overlayCustomColorButtonText;
            private set => SetField(ref _overlayCustomColorButtonText, value);
        }

        public string OverlayScaleTitleText
        {
            get => _overlayScaleTitleText;
            private set => SetField(ref _overlayScaleTitleText, value);
        }

        public string OverlayScaleIntroText
        {
            get => _overlayScaleIntroText;
            private set => SetField(ref _overlayScaleIntroText, value);
        }

        /// <summary>Label for the overlay bar background height slider (Overlay size card).</summary>
        public string OverlayBackgroundHeightLabel
        {
            get => _overlayBackgroundHeightLabel;
            private set => SetField(ref _overlayBackgroundHeightLabel, value);
        }

        /// <summary>Help text for the overlay bar background height slider.</summary>
        public string OverlayBackgroundHeightDescription
        {
            get => _overlayBackgroundHeightDescription;
            private set => SetField(ref _overlayBackgroundHeightDescription, value);
        }

        public string FpsSetupTitleText
        {
            get => _fpsSetupTitleText;
            private set => SetField(ref _fpsSetupTitleText, value);
        }

        public string FpsSetupIntroText
        {
            get => _fpsSetupIntroText;
            private set => SetField(ref _fpsSetupIntroText, value);
        }

        public string RefreshFpsSetupButtonText
        {
            get => _refreshFpsSetupButtonText;
            private set => SetField(ref _refreshFpsSetupButtonText, value);
        }

        /// <summary>
        /// Live readout of what the GPU power-saving feature is doing, built from
        /// the status file the elevated monitor agent writes once per second.
        /// </summary>
        public string GpuPowerSavingStatusText
        {
            get => _gpuPowerSavingStatusText;
            private set => SetField(ref _gpuPowerSavingStatusText, value);
        }

        /// <summary>
        /// The clock cap expressed in MHz, derived from the selected percentage and
        /// the card's reported maximum SM clock. The agent owns the actual ceiling.
        /// </summary>
        public string GpuPowerSavingClockLimitMhzText
        {
            get => _gpuPowerSavingClockLimitMhzText;
            private set => SetField(ref _gpuPowerSavingClockLimitMhzText, value);
        }

        public string RunFpsSetupFixButtonText
        {
            get => _runFpsSetupFixButtonText;
            private set => SetField(ref _runFpsSetupFixButtonText, value);
        }

        public string RunFpsSetupFixHelpText
        {
            get => _runFpsSetupFixHelpText;
            private set => SetField(ref _runFpsSetupFixHelpText, value);
        }

        public string TestFpsPipelineButtonText
        {
            get => _testFpsPipelineButtonText;
            private set => SetField(ref _testFpsPipelineButtonText, value);
        }

        public string TestFpsPipelineHelpText
        {
            get => _testFpsPipelineHelpText;
            private set => SetField(ref _testFpsPipelineHelpText, value);
        }

        public string TechnicalDetailsTitleText
        {
            get => _technicalDetailsTitleText;
            private set => SetField(ref _technicalDetailsTitleText, value);
        }

        public string TechnicalDetailsIntroText
        {
            get => _technicalDetailsIntroText;
            private set => SetField(ref _technicalDetailsIntroText, value);
        }

        public string ReadyBadgeText
        {
            get => _readyBadgeText;
            private set => SetField(ref _readyBadgeText, value);
        }

        public ObservableCollection<ResolutionScaleEntry> ResolutionScaleEntries => _resolutionScaleEntries;

        public string ResolutionDefaultsTitleText
        {
            get => _resolutionDefaultsTitleText;
            private set => SetField(ref _resolutionDefaultsTitleText, value);
        }

        public string ResolutionDefaultsIntroText
        {
            get => _resolutionDefaultsIntroText;
            private set => SetField(ref _resolutionDefaultsIntroText, value);
        }

        public string OverlayPositionTitleText
        {
            get => _overlayPositionTitleText;
            private set => SetField(ref _overlayPositionTitleText, value);
        }

        public string OverlayPositionIntroText
        {
            get => _overlayPositionIntroText;
            private set => SetField(ref _overlayPositionIntroText, value);
        }

        public string OverlayPreviewTitleText
        {
            get => _overlayPreviewTitleText;
            private set => SetField(ref _overlayPreviewTitleText, value);
        }

        public string OverlayPreviewIntroText
        {
            get => _overlayPreviewIntroText;
            private set => SetField(ref _overlayPreviewIntroText, value);
        }

        public string ShowOverlayButtonText
        {
            get => _showOverlayButtonText;
            private set => SetField(ref _showOverlayButtonText, value);
        }

        public string ShowOverlayButtonIntroText
        {
            get => _showOverlayButtonIntroText;
            private set => SetField(ref _showOverlayButtonIntroText, value);
        }

        public string OverlayContentTitleText { get => _overlayContentTitleText; private set => SetField(ref _overlayContentTitleText, value); }

        public string OverlayContentIntroText { get => _overlayContentIntroText; private set => SetField(ref _overlayContentIntroText, value); }

        public string OverlayContentHintText { get => _overlayContentHintText; private set => SetField(ref _overlayContentHintText, value); }

        public string OverlayContentClockTitleText { get => _overlayContentClockTitleText; private set => SetField(ref _overlayContentClockTitleText, value); }

        public string OverlayContentClockIntroText { get => _overlayContentClockIntroText; private set => SetField(ref _overlayContentClockIntroText, value); }

        public string OverlayContentNetworkTitleText { get => _overlayContentNetworkTitleText; private set => SetField(ref _overlayContentNetworkTitleText, value); }

        public string OverlayContentNetworkIntroText { get => _overlayContentNetworkIntroText; private set => SetField(ref _overlayContentNetworkIntroText, value); }

        public string OverlayContentCpuTitleText { get => _overlayContentCpuTitleText; private set => SetField(ref _overlayContentCpuTitleText, value); }

        public string OverlayContentCpuIntroText { get => _overlayContentCpuIntroText; private set => SetField(ref _overlayContentCpuIntroText, value); }

        public string OverlayContentGpuTitleText { get => _overlayContentGpuTitleText; private set => SetField(ref _overlayContentGpuTitleText, value); }

        public string OverlayContentGpuIntroText { get => _overlayContentGpuIntroText; private set => SetField(ref _overlayContentGpuIntroText, value); }

        public string OverlayContentFpsTitleText { get => _overlayContentFpsTitleText; private set => SetField(ref _overlayContentFpsTitleText, value); }

        public string OverlayContentFpsIntroText { get => _overlayContentFpsIntroText; private set => SetField(ref _overlayContentFpsIntroText, value); }

        public string OverlayContentGpuClockTitleText { get => _overlayContentGpuClockTitleText; private set => SetField(ref _overlayContentGpuClockTitleText, value); }

        public string OverlayContentGpuClockIntroText { get => _overlayContentGpuClockIntroText; private set => SetField(ref _overlayContentGpuClockIntroText, value); }

        public string OverlayContentFrameTimeTitleText { get => _overlayContentFrameTimeTitleText; private set => SetField(ref _overlayContentFrameTimeTitleText, value); }

        public string OverlayContentFrameTimeIntroText { get => _overlayContentFrameTimeIntroText; private set => SetField(ref _overlayContentFrameTimeIntroText, value); }

        public string GameAutoBehaviorTitleText
        {
            get => _gameAutoBehaviorTitleText;
            private set => SetField(ref _gameAutoBehaviorTitleText, value);
        }

        public string GameAutoBehaviorIntroText
        {
            get => _gameAutoBehaviorIntroText;
            private set => SetField(ref _gameAutoBehaviorIntroText, value);
        }

        public string GameAutoShowTitleText
        {
            get => _gameAutoShowTitleText;
            private set => SetField(ref _gameAutoShowTitleText, value);
        }

        public string GameAutoShowIntroText
        {
            get => _gameAutoShowIntroText;
            private set => SetField(ref _gameAutoShowIntroText, value);
        }

        public string GameAutoCloseTitleText
        {
            get => _gameAutoCloseTitleText;
            private set => SetField(ref _gameAutoCloseTitleText, value);
        }

        public string GameAutoCloseIntroText
        {
            get => _gameAutoCloseIntroText;
            private set => SetField(ref _gameAutoCloseIntroText, value);
        }

        public string RestoreLauncherTitleText
        {
            get => _restoreLauncherTitleText;
            private set => SetField(ref _restoreLauncherTitleText, value);
        }

        public string RestoreLauncherIntroText
        {
            get => _restoreLauncherIntroText;
            private set => SetField(ref _restoreLauncherIntroText, value);
        }

        public string GameLauncherBehaviorTitleText
        {
            get => _gameLauncherBehaviorTitleText;
            private set => SetField(ref _gameLauncherBehaviorTitleText, value);
        }

        public string GameLauncherBehaviorIntroText
        {
            get => _gameLauncherBehaviorIntroText;
            private set => SetField(ref _gameLauncherBehaviorIntroText, value);
        }

        public string GameResolutionTitleText
        {
            get => _gameResolutionTitleText;
            private set => SetField(ref _gameResolutionTitleText, value);
        }

        public string GameResolutionIntroText
        {
            get => _gameResolutionIntroText;
            private set => SetField(ref _gameResolutionIntroText, value);
        }

        /// <summary>
        /// Localized options for the launcher auto-behavior while a game runs.
        /// Key = GameAutoBehaviorMode value ("0"/"1"/"2"), Value = display text.
        /// </summary>
        public List<KeyValuePair<string, string>> GameLauncherBehaviorItems
        {
            get => _gameLauncherBehaviorItems;
            private set => SetField(ref _gameLauncherBehaviorItems, value);
        }

        /// <summary>
        /// Currently selected launcher behavior (forwards to MainViewModel).
        /// </summary>
        public string SelectedGameLauncherBehavior
        {
            get => _mainViewModel?.GameLauncherAutoBehavior.ToString() ?? "0";
            set
            {
                if (_mainViewModel != null && int.TryParse(value, out var parsed))
                {
                    _mainViewModel.GameLauncherAutoBehavior = parsed;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedGameLauncherBehavior)));
                }
            }
        }

        public bool AutoShowGamingOverlayOnGameStart
        {
            get => _mainViewModel?.AutoShowGamingOverlayOnGameStart ?? true;
            set
            {
                if (_mainViewModel != null)
                {
                    _mainViewModel.AutoShowGamingOverlayOnGameStart = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AutoShowGamingOverlayOnGameStart)));
                }
            }
        }

        public bool AutoCloseGamingOverlayOnGameEnd
        {
            get => _mainViewModel?.AutoCloseGamingOverlayOnGameEnd ?? false;
            set
            {
                if (_mainViewModel != null)
                {
                    _mainViewModel.AutoCloseGamingOverlayOnGameEnd = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AutoCloseGamingOverlayOnGameEnd)));
                }
            }
        }

        public bool RestoreLauncherAfterOverlayClosed
        {
            get => _mainViewModel?.RestoreLauncherAfterOverlayClosed ?? false;
            set
            {
                if (_mainViewModel != null)
                {
                    _mainViewModel.RestoreLauncherAfterOverlayClosed = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RestoreLauncherAfterOverlayClosed)));
                }
            }
        }

        /// <summary>
        /// Localized options for the overlay's standard placement preset.
        /// Key = GamingOverlayPositionPreset enum name, Value = display text.
        /// </summary>
        public List<KeyValuePair<string, string>> OverlayPositionPresetItems
        {
            get => _overlayPositionPresetItems;
            private set => SetField(ref _overlayPositionPresetItems, value);
        }

        /// <summary>
        /// Currently selected standard placement preset (forwards to MainViewModel).
        /// </summary>
        public string SelectedOverlayPositionPreset
        {
            get => _mainViewModel?.GamingOverlayPositionPreset ?? "TopRight";
            set
            {
                if (_mainViewModel != null)
                {
                    _mainViewModel.GamingOverlayPositionPreset = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedOverlayPositionPreset)));
                }
            }
        }

        private void GamingOverlayPage_Loaded(object sender, System.Windows.RoutedEventArgs e)
        {
            AttachMainViewModel();
            RefreshLocalizedText();
            RefreshResolutionScales();
            RefreshFpsSetupStatus();
            RefreshGpuPowerSavingStatus();
            _gpuStatusTimer.Start();
        }

        private void RefreshResolutionScales()
        {
            if (_mainViewModel == null)
                return;

            _resolutionScaleEntries.Clear();
            foreach (var resolution in DisplayResolutionService.GetSupportedResolutions())
            {
                var parsed = DisplayResolutionService.ParseResolution(resolution);
                if (!parsed.HasValue)
                    continue;

                // Only show common gaming resolutions: 1920x1080 up to 4096x2160.
                var width = parsed.Value.Width;
                var height = parsed.Value.Height;
                if (width < 1920 || height < 1080 || width > 4096 || height > 2160)
                    continue;

                var entry = new ResolutionScaleEntry(
                    resolution,
                    _mainViewModel.GetGamingOverlayScaleForResolution(resolution),
                    (res, scale) => _mainViewModel?.SetGamingOverlayScaleForResolution(res, scale));
                _resolutionScaleEntries.Add(entry);
            }
        }

        private void GamingOverlayPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _gpuStatusTimer.Stop();

            if (_mainViewModel != null)
            {
                _mainViewModel.PropertyChanged -= MainViewModel_PropertyChanged;
                _mainViewModel = null;
            }
        }

        private void RefreshFpsSetupButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            RefreshFpsSetupStatus();
        }

        private async void TestFpsPipelineButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (_isFpsPipelineTestRunning || _mainViewModel == null)
            {
                return;
            }

            _isFpsPipelineTestRunning = true;
            var viewModel = _mainViewModel;
            var previousSimulation = viewModel.GamingOverlaySimulateTelemetry;
            var previousShowFps = viewModel.GamingOverlayShowFps;
            var previousShowFrameTime = viewModel.GamingOverlayShowFrameTime;

            try
            {
                FpsSetupStatusText = "Testing ETW + overlay simulation...";
                FpsSetupDetailsText = "Starting ETW probe...";

                string probeResult;
                try
                {
                    probeResult = await System.Threading.Tasks.Task.Run(() => FpsSetupService.RunProbe());
                }
                catch (Exception ex)
                {
                    probeResult = ex.ToString();
                }

                FpsSetupDetailsText = probeResult +
                    "\n\nShowing the gaming overlay with simulated FPS/FT for 10 seconds...";

                viewModel.GamingOverlayShowFps = true;
                viewModel.GamingOverlayShowFrameTime = true;
                viewModel.GamingOverlaySimulateTelemetry = true;
                viewModel.RequestShowGamingOverlay();

                await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex)
            {
                // async void: an exception here would reach the global handler and shut the
                // whole launcher down. Report it in the details box instead.
                FpsSetupDetailsText = $"FPS pipeline test failed: {ex.Message}";
            }
            finally
            {
                viewModel.GamingOverlaySimulateTelemetry = previousSimulation;
                viewModel.GamingOverlayShowFps = previousShowFps;
                viewModel.GamingOverlayShowFrameTime = previousShowFrameTime;
                _isFpsPipelineTestRunning = false;
                RefreshFpsSetupStatus();
            }
        }

        private void GpuPowerSavingRefreshButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            RefreshGpuPowerSavingStatus();
        }

        private void RefreshGpuPowerSavingStatus()
        {
            var viewModel = _mainViewModel;
            if (viewModel == null)
            {
                return;
            }

            try
            {
                var statePath = System.IO.Path.Combine(
                    new ConfigManager().BaseDirectory,
                    "gpu-power-saving-state.json");

                if (!File.Exists(statePath))
                {
                    _gpuMaxSmClockMhz = 0;
                    UpdateGpuPowerSavingClockLimitMhzText();
                    GpuPowerSavingStatusText = viewModel.GpuPowerSavingStatusNoData;
                    return;
                }

                var state = JsonConvert.DeserializeObject<GpuPowerSavingState>(File.ReadAllText(statePath));
                if (state == null)
                {
                    _gpuMaxSmClockMhz = 0;
                    UpdateGpuPowerSavingClockLimitMhzText();
                    GpuPowerSavingStatusText = viewModel.GpuPowerSavingStatusNoData;
                    return;
                }

                _gpuMaxSmClockMhz = state.MaxSmClockMhz;
                UpdateGpuPowerSavingClockLimitMhzText();

                if (!state.Available)
                {
                    GpuPowerSavingStatusText = viewModel.GpuPowerSavingStatusUnavailable;
                    return;
                }

                var header = state.LowPowerProfileApplied
                    ? viewModel.GpuPowerSavingStatusActive
                    : viewModel.GpuPowerSavingStatusInactive;

                var ceiling = state.ClockCeilingMhz > 0 ? state.ClockCeilingMhz.ToString() : "–";

                var lines = new List<string>
                {
                    header,
                    string.Format(
                        viewModel.GpuPowerSavingStatusFormat,
                        state.CurrentTempC,
                        state.SmClockMhz.ToString(),
                        ceiling,
                        System.Math.Round(state.PowerDrawMw / 1000.0),
                        state.FanPercent,
                        System.Math.Round(state.PowerLimitMw / 1000.0),
                        System.Math.Round(state.MinPowerLimitMw / 1000.0),
                        System.Math.Round(state.MaxPowerLimitMw / 1000.0)),
                    FormatGpuSample(
                        viewModel.GpuPowerSavingSampleFocusFormat,
                        viewModel.GpuPowerSavingSampleNever,
                        state.GameInFocusSample),
                    FormatGpuSample(
                        viewModel.GpuPowerSavingSampleBackgroundFormat,
                        viewModel.GpuPowerSavingSampleNever,
                        state.GameNotInFocusSample)
                };

                if (!string.IsNullOrWhiteSpace(state.Message))
                {
                    lines.Add(state.Message);
                }

                GpuPowerSavingStatusText = string.Join(System.Environment.NewLine, lines);
            }
            catch
            {
                GpuPowerSavingStatusText = viewModel.GpuPowerSavingStatusNoData;
            }
        }

        /// <summary>
        /// Converts the percentage slider into the corresponding clock in MHz using
        /// the maximum SM clock reported by the elevated GPU agent.
        /// </summary>
        private void UpdateGpuPowerSavingClockLimitMhzText()
        {
            var percent = _mainViewModel?.GpuPowerSavingClockLimitPercent ?? 0;
            if (percent <= 0 || _gpuMaxSmClockMhz == 0)
            {
                GpuPowerSavingClockLimitMhzText = "—";
                return;
            }

            var mhz = (int)System.Math.Round(_gpuMaxSmClockMhz * (percent / 100.0));
            var format = _mainViewModel?.GpuPowerSavingClockLimitMhzFormat;
            GpuPowerSavingClockLimitMhzText = string.IsNullOrWhiteSpace(format)
                ? $"{mhz} MHz"
                : string.Format(format, mhz);
        }

        /// <summary>
        /// Formats one "measured with/without the game in focus" line. The sample is
        /// null until the agent has observed a game session in that focus state.
        /// </summary>
        private static string FormatGpuSample(string format, string never, GpuPowerSample? sample)
        {
            if (sample == null)
            {
                return never;
            }

            return string.Format(
                format,
                sample.TempC,
                sample.SmClockMhz.ToString(),
                System.Math.Round(sample.PowerDrawMw / 1000.0),
                sample.FanPercent,
                sample.CapturedAtUtc.ToLocalTime().ToString("HH:mm:ss"));
        }

        private void OverlayColorSwatch_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is System.Windows.FrameworkElement element &&
                element.Tag is string hex &&
                _mainViewModel != null)
            {
                _mainViewModel.GamingOverlayTextColor = hex;
            }
        }

        private void OverlayCustomColorButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (_mainViewModel == null)
                return;

            using var dialog = new System.Windows.Forms.ColorDialog();
            try
            {
                dialog.Color = System.Drawing.ColorTranslator.FromHtml(_mainViewModel.GamingOverlayTextColor);
            }
            catch
            {
                dialog.Color = System.Drawing.Color.White;
            }

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                _mainViewModel.GamingOverlayTextColor = ToHex(dialog.Color);
            }
        }

        private static string ToHex(System.Drawing.Color color)
        {
            return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        }

        private void RunFpsSetupFixButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (!CanRunFpsSetupFix || string.IsNullOrWhiteSpace(_currentUserDisplayName))
            {
                return;
            }

            // Give the one-time automatic repair another chance the next time the
            // app starts with missing access.
            FpsSetupService.ResetAutoFixAttempt();

            var launched = EtwAccessRequirements.TryLaunchElevatedSetup(_currentUserDisplayName, _currentFpsSetupGroupName);
            if (!launched)
            {
                System.Windows.MessageBox.Show(
                    "Could not launch the elevated setup command. Try the suggested command manually from an administrator PowerShell window.",
                    "IconGrid",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            _fpsSetupFixLaunched = true;

            System.Windows.MessageBox.Show(
                "The admin setup command was launched. Restart IconGrid afterwards and test FPS: IconGrid's FPS agent runs elevated, " +
                "so FPS normally works right away without signing out.\n\n" +
                "If FPS still shows --, sign out and back in once — the group membership only reaches the Windows token at sign-in.",
                "IconGrid",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private void RefreshFpsSetupStatus()
        {
            var result = FpsSetupService.RunCheck();
            _currentUserDisplayName = result.UserDisplayName;
            _currentFpsSetupGroupName = result.GroupDisplayName;

            var language = _mainViewModel?.Language;
            var isDanish = !string.IsNullOrWhiteSpace(language) &&
                           string.Equals(language, "da", System.StringComparison.OrdinalIgnoreCase);

            CanRunFpsSetupFix = !result.IsUserInGroup;
            IsFpsSetupReady = result.EtwReady || result.IsUserInGroup;

            if (result.IsUserInGroup)
            {
                _fpsSetupFixLaunched = false;
            }

            if (_fpsSetupFixLaunched && !result.EtwReady && !result.IsUserInGroup)
            {
                // The elevated fix ran, but a Windows group change only reaches the
                // user token at sign-in, so this page can still see the old token.
                FpsSetupStatusText = isDanish
                    ? "Fix kørt — genstart IconGrid og test. Log kun ud/ind hvis FPS stadig er --"
                    : "Fix was run — restart IconGrid and test. Sign out/in only if FPS still shows --";
            }
            else if (result.EtwReady)
            {
                FpsSetupStatusText = isDanish
                    ? "FPS-adgang virker — ingen log ud/ind nødvendig"
                    : "FPS access works — no sign-out needed";
            }
            else if (result.IsUserInGroup)
            {
                FpsSetupStatusText = isDanish
                    ? "Brugeren er i ydelsesloggen, men ETW-testen fejlede"
                    : "User is in Performance Log Users, but the ETW test failed";
            }
            else
            {
                FpsSetupStatusText = isDanish
                    ? "Adgang til ydelsesloggen mangler"
                    : "Performance Log Users access is missing";
            }

            var probeLine = !result.ProbeRan
                ? (isDanish ? "ETW-test: kunne ikke køre" : "ETW test: could not run")
                : result.ProbeSucceeded
                    ? (isDanish ? "ETW-test: OK" : "ETW test: OK")
                    : (isDanish ? "ETW-test: fejlede" : "ETW test: failed");

            FpsSetupDetailsText =
                $"{(isDanish ? "Bruger" : "User")}: {result.UserDisplayName}\n" +
                $"{(isDanish ? "Gruppe" : "Group")}: {result.GroupDisplayName}\n" +
                $"{(isDanish ? "Bruger i gruppen" : "User in group")}: {result.IsUserInGroup}\n" +
                $"{(isDanish ? "IconGrid kører forhøjet" : "IconGrid process elevated")}: {result.IsProcessElevated}\n" +
                $"{(isDanish ? "Forhøjet FPS-agent med ETW" : "Elevated FPS agent with ETW")}: {result.IsElevatedAgentEtwActive}\n" +
                $"{probeLine}\n" +
                $"{(isDanish ? "FPS klar" : "FPS ready")}: {result.EtwReady}\n\n" +
                $"{(isDanish ? "Foreslået kommando" : "Suggested command")}:\n{result.SuggestedAddCommand}" +
                (string.IsNullOrWhiteSpace(result.ProbeOutput)
                    ? string.Empty
                    : $"\n\nETW {(isDanish ? "test-output" : "probe output")}:\n{result.ProbeOutput}");
        }

        private void AttachMainViewModel()
        {
            var next = Window.GetWindow(this)?.DataContext as MainViewModel;
            if (ReferenceEquals(_mainViewModel, next))
            {
                return;
            }

            if (_mainViewModel != null)
            {
                _mainViewModel.PropertyChanged -= MainViewModel_PropertyChanged;
            }

            _mainViewModel = next;

            if (_mainViewModel != null)
            {
                _mainViewModel.PropertyChanged += MainViewModel_PropertyChanged;
            }

            // The VM may have been null when the XAML initially read these properties,
            // so they returned fallback values ("TopRight", "0", false...). Now that the
            // VM is attached, push the REAL persisted values to the UI — otherwise the
            // page shows stale fallbacks (e.g. "TopRight") while the overlay correctly
            // uses the actual config (e.g. "TopCenter").
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedGameLauncherBehavior)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AutoShowGamingOverlayOnGameStart)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AutoCloseGamingOverlayOnGameEnd)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RestoreLauncherAfterOverlayClosed)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedOverlayPositionPreset)));
        }

        private void MainViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (string.Equals(e.PropertyName, nameof(MainViewModel.Language), System.StringComparison.Ordinal))
            {
                RefreshLocalizedText();
                UpdateGpuPowerSavingClockLimitMhzText();
            }

            // Keep the page's bound properties in sync when the VIEW MODEL changes the
            // value (e.g. the overlay settings change from another dialog/session).
            // Without this, the settings page would keep showing a stale selection while
            // the overlay window uses the new (different) placement.
            if (string.Equals(e.PropertyName, nameof(MainViewModel.GamingOverlayPositionPreset), System.StringComparison.Ordinal))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedOverlayPositionPreset)));
            }
            else if (string.Equals(e.PropertyName, nameof(MainViewModel.GameLauncherAutoBehavior), System.StringComparison.Ordinal))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedGameLauncherBehavior)));
            }
            else if (string.Equals(e.PropertyName, nameof(MainViewModel.AutoShowGamingOverlayOnGameStart), System.StringComparison.Ordinal))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AutoShowGamingOverlayOnGameStart)));
            }
            else if (string.Equals(e.PropertyName, nameof(MainViewModel.AutoCloseGamingOverlayOnGameEnd), System.StringComparison.Ordinal))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AutoCloseGamingOverlayOnGameEnd)));
            }
            else if (string.Equals(e.PropertyName, nameof(MainViewModel.RestoreLauncherAfterOverlayClosed), System.StringComparison.Ordinal))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RestoreLauncherAfterOverlayClosed)));
            }
            else if (string.Equals(e.PropertyName, nameof(MainViewModel.GpuPowerSavingClockLimitPercent), System.StringComparison.Ordinal))
            {
                UpdateGpuPowerSavingClockLimitMhzText();
            }
        }

        private void RefreshLocalizedText()
        {
            var language = _mainViewModel?.Language;
            if (string.IsNullOrWhiteSpace(language))
            {
                language = DefaultLanguage;
            }

            if (string.Equals(language, "da", System.StringComparison.OrdinalIgnoreCase))
            {
                PageTitleText = "Gaming overlay";
                PageIntroText = "Dedikeret indstillingsside til gaming overlayet. Hold den adskilt fra de normale launcher-indstillinger.";
                OverlayTransparentBackgroundTitleText = "Transparent baggrund";
                OverlayTransparentBackgroundDescriptionText = "Gør gaming overlayets baggrund gennemsigtig, så kun tekst og indikatorer vises oven på spillet.";
                OverlayAutoTransparentTitleText = "Kun gennemsigtig under spil";
                OverlayAutoTransparentDescriptionText = "Gør baggrunden gennemsigtig kun mens et spil kører. Når spillet lukkes, kommer baggrunden automatisk tilbage.";
                OverlayTextColorTitleText = "Tekstfarve";
                OverlayCustomColorButtonText = "Brugerdefineret farve...";
                OverlayScaleTitleText = "Overlay størrelse";
                OverlayScaleIntroText = "Juster overlayets fysiske størrelse og standard scale per opløsning. Træk i sliders her, eller brug overlayets egen slider — begge gemmer automatisk.";
                OverlayBackgroundHeightLabel = "Overlay baggrundshøjde";
                OverlayBackgroundHeightDescription = "Højden på gaming overlayets baggrundsbjælke i px (før overlay-skalering). Standard er 20 px.";
                FpsSetupTitleText = "FPS setup status";
                FpsSetupIntroText = "FPS via ETW kræver adgang til ydelsesloggen. Installeren tilføjer den installerede bruger automatisk og tester FPS-adgangen med det samme — IconGrids FPS-agent kører forhøjet, så FPS virker normalt uden at du skal logge af og på. Her kan du se den faktiske ETW-test og køre fixet manuelt.";
                RefreshFpsSetupButtonText = "Opdater FPS setup-status";
                RunFpsSetupFixButtonText = "Kør FPS setup-fix (Admin)";
                RunFpsSetupFixHelpText = "Bruges til portable ZIP eller hvis installationen ikke kunne tilføje brugeren til Brugere af ydelseslog.";
                TestFpsPipelineButtonText = "Test FPS-pipeline";
                TestFpsPipelineHelpText = "Kører ETW-testen og viser derefter gaming overlayet med simulerede FPS/FT-værdier i 10 sekunder.";
                TechnicalDetailsTitleText = "Tekniske detaljer";
                TechnicalDetailsIntroText = "Vis den tekniske ETW-status og den foreslåede kommando.";
                ReadyBadgeText = "Klar";
                ResolutionDefaultsTitleText = "Standard scale per opløsning";
                ResolutionDefaultsIntroText = "Vælg den standard overlay-scale IconGrid bruger, når skærmen skifter til hver opløsning. Juster sliders her, eller træk i overlayets egen slider — begge steder gemmer som standard.";
                OverlayPositionTitleText = "Standard placering";
                OverlayPositionIntroText = "Vælg hvor gaming overlayet skal placeres på skærmen. Ved opløsningsskift (spil start/luk) springer overlayet tilbage til denne placering. Trækker du selv overlayet til en anden position, skifter valget automatisk til 'Brugerdefineret', og den position huskes.";
                OverlayPositionPresetItems = new List<KeyValuePair<string, string>>
                {
                    new("TopLeft", "Top venstre"),
                    new("TopCenter", "Top midt"),
                    new("TopRight", "Top højre"),
                    new("BottomLeft", "Bund venstre"),
                    new("BottomCenter", "Bund midt"),
                    new("BottomRight", "Bund højre"),
                    new("Custom", "Brugerdefineret")
                };
                GameAutoBehaviorTitleText = "Automatisk under spil";
                GameAutoBehaviorIntroText = "Vælg hvad IconGrid gør med launcher'n og gaming overlayet, når et spil startes fra launcher'n.";
                GameAutoShowTitleText = "Vis gaming overlay automatisk ved spilstart";
                GameAutoShowIntroText = "Gaming overlayet åbner automatisk og placeres ved din valgte standardplacering, når et spil startes.";
                GameAutoCloseTitleText = "Luk gaming overlay når spillet lukkes";
                GameAutoCloseIntroText = "Gaming overlayet lukkes automatisk, når spillet afsluttes.";
                RestoreLauncherTitleText = "Genåbn launcher når overlayet lukkes";
                RestoreLauncherIntroText = "Launcher'n åbnes igen, hvis den blev skjult eller minimeret for spillet, når gaming overlayet lukkes.";
                GameLauncherBehaviorTitleText = "Launcher-adfærd under spil";
                GameLauncherBehaviorIntroText = "Vælg hvad der sker med launcher-vinduet, mens et spil kører.";
                GameLauncherBehaviorItems = new List<KeyValuePair<string, string>>
                {
                    new("0", "Gør intet"),
                    new("1", "Auto-skjul (glider ned)"),
                    new("2", "Minimer til proceslinjen")
                };
                GameResolutionTitleText = "Spilopløsning";
                GameResolutionIntroText = "Vælg hvilken skærmopløsning IconGrid skal skifte til, før et spil startes fra dine genveje.";
                OverlayPreviewTitleText = "Sådan ser overlayet ud";
                OverlayPreviewIntroText = "Live forhåndsvisning af det rigtige gaming overlay. Tallene opdateres, mens du er på siden, og visningen følger dit tema, din tekstfarve og din overlay-størrelse.";
                ShowOverlayButtonText = "Vis gaming overlay";
                ShowOverlayButtonIntroText = "Åbn overlayet med det samme — også uden at et spil kører. Automatisk visning ved spilstart er uændret.";
                OverlayContentTitleText = "Overlay-indhold";
                OverlayContentIntroText = "Vælg hvilke oplysninger gaming overlayet skal vise.";
                OverlayContentHintText = "Ændringerne slår igennem med det samme — også i forhåndsvisningen ovenfor. Skjuler du alt, vises kun overlayets egne knapper.";
                OverlayContentClockTitleText = "Ur";
                OverlayContentClockIntroText = "Klokkeslæt yderst til venstre i overlayet.";
                OverlayContentNetworkTitleText = "Netværk og ping";
                OverlayContentNetworkIntroText = "Ping-indikator og netværksstatus.";
                OverlayContentCpuTitleText = "CPU";
                OverlayContentCpuIntroText = "CPU-temperatur og belastningsbar.";
                OverlayContentGpuTitleText = "GPU";
                OverlayContentGpuIntroText = "GPU-temperatur og belastningsbar.";
                OverlayContentFpsTitleText = "FPS";
                OverlayContentFpsIntroText = "Live FPS fra FPS-pipelinen.";
                OverlayContentGpuClockTitleText = "GPU-ur (core MHz)";
                OverlayContentGpuClockIntroText = "GPU-core-klokfrekvens ved siden af GPU-temperaturen. Kræver at GPU vises.";
                OverlayContentFrameTimeTitleText = "Frametid";
                OverlayContentFrameTimeIntroText = "Frame time i millisekunder (1000 / FPS) vist som \"FT: x.xms\" foran FPS-tallet. Kræver at FPS vises.";
            }
            else
            {
                PageTitleText = "Gaming overlay";
                PageIntroText = "Dedicated settings page for the gaming overlay. Keep this separate from the standard launcher settings.";
                OverlayTransparentBackgroundTitleText = "Transparent background";
                OverlayTransparentBackgroundDescriptionText = "Make the gaming overlay background transparent so only text and indicators show on top of the game.";
                OverlayAutoTransparentTitleText = "Transparent while in game";
                OverlayAutoTransparentDescriptionText = "Only make the background transparent while a game is running. When the game closes, the background automatically returns.";
                OverlayTextColorTitleText = "Text color";
                OverlayCustomColorButtonText = "Custom color...";
                OverlayScaleTitleText = "Overlay scale";
                OverlayScaleIntroText = "Adjust the overlay's physical size and default scale per resolution. Drag any slider here, or use the overlay's own slider — both save automatically.";
                OverlayBackgroundHeightLabel = "Overlay background height";
                OverlayBackgroundHeightDescription = "Height of the gaming overlay bar background in px (before overlay scaling). Default is 20 px.";
                FpsSetupTitleText = "FPS setup status";
                FpsSetupIntroText = "IconGrid FPS via ETW needs performance-log access. The installer adds the installing user automatically and tests FPS access right away — IconGrid's FPS agent runs elevated, so FPS normally works without signing out. Check the real ETW test result here or run the fix manually.";
                RefreshFpsSetupButtonText = "Refresh FPS setup status";
                RunFpsSetupFixButtonText = "Run FPS setup fix (Admin)";
                RunFpsSetupFixHelpText = "Use this for the portable ZIP or if installation could not add the user to Performance Log Users.";
                TestFpsPipelineButtonText = "Test FPS pipeline";
                TestFpsPipelineHelpText = "Runs the ETW probe, then shows the gaming overlay with simulated FPS/FT values for 10 seconds.";
                TechnicalDetailsTitleText = "Technical details";
                TechnicalDetailsIntroText = "Show the technical ETW status and the suggested command.";
                ReadyBadgeText = "Ready";
                ResolutionDefaultsTitleText = "Default scale per resolution";
                ResolutionDefaultsIntroText = "Choose the default overlay scale IconGrid uses when the display switches to each resolution. Adjust any slider here, or drag the overlay's own slider — both save as the default.";
                OverlayPositionTitleText = "Default position";
                OverlayPositionIntroText = "Choose where the gaming overlay sits on screen. When the display resolution changes (game start/exit), the overlay snaps back to this placement. Dragging the overlay somewhere else switches the choice to 'Custom' automatically and remembers that position.";
                OverlayPositionPresetItems = new List<KeyValuePair<string, string>>
                {
                    new("TopLeft", "Top left"),
                    new("TopCenter", "Top center"),
                    new("TopRight", "Top right"),
                    new("BottomLeft", "Bottom left"),
                    new("BottomCenter", "Bottom center"),
                    new("BottomRight", "Bottom right"),
                    new("Custom", "Custom")
                };
                GameAutoBehaviorTitleText = "Automatic while in game";
                GameAutoBehaviorIntroText = "Choose what IconGrid does with the launcher and gaming overlay when a game starts from the launcher.";
                GameAutoShowTitleText = "Show gaming overlay automatically on game start";
                GameAutoShowIntroText = "The gaming overlay opens automatically at your chosen default position when a game starts.";
                GameAutoCloseTitleText = "Close gaming overlay when the game exits";
                GameAutoCloseIntroText = "The gaming overlay closes automatically when the game ends.";
                RestoreLauncherTitleText = "Reopen launcher when the overlay closes";
                RestoreLauncherIntroText = "The launcher is restored if it was hidden or minimized for the game when the gaming overlay closes.";
                GameLauncherBehaviorTitleText = "Launcher behavior while in game";
                GameLauncherBehaviorIntroText = "Choose what happens to the launcher window while a game is running.";
                GameLauncherBehaviorItems = new List<KeyValuePair<string, string>>
                {
                    new("0", "Do nothing"),
                    new("1", "Auto-hide (slide down)"),
                    new("2", "Minimize to taskbar")
                };
                GameResolutionTitleText = "Game resolution";
                GameResolutionIntroText = "Choose which display resolution IconGrid should switch to before launching a game from your shortcuts.";
                OverlayPreviewTitleText = "Overlay preview";
                OverlayPreviewIntroText = "Live preview of the real gaming overlay. The values update while you are on this page, and the preview follows your theme, text color and overlay scale.";
                ShowOverlayButtonText = "Show gaming overlay";
                ShowOverlayButtonIntroText = "Open the overlay right now — even without a game running. Automatic showing on game start is unchanged.";
                OverlayContentTitleText = "Overlay content";
                OverlayContentIntroText = "Choose which information the gaming overlay shows.";
                OverlayContentHintText = "Changes take effect immediately — also in the preview above. If you hide everything, only the overlay's own buttons remain.";
                OverlayContentClockTitleText = "Clock";
                OverlayContentClockIntroText = "Time of day on the far left of the overlay.";
                OverlayContentNetworkTitleText = "Network and ping";
                OverlayContentNetworkIntroText = "Ping indicator and network status.";
                OverlayContentCpuTitleText = "CPU";
                OverlayContentCpuIntroText = "CPU temperature and usage bar.";
                OverlayContentGpuTitleText = "GPU";
                OverlayContentGpuIntroText = "GPU temperature and usage bar.";
                OverlayContentFpsTitleText = "FPS";
                OverlayContentFpsIntroText = "Live FPS from the FPS pipeline.";
                OverlayContentGpuClockTitleText = "GPU clock (core MHz)";
                OverlayContentGpuClockIntroText = "GPU core clock shown next to the GPU temperature. Requires GPU to be visible.";
                OverlayContentFrameTimeTitleText = "Frame time";
                OverlayContentFrameTimeIntroText = "Frame time in milliseconds (1000 / FPS) shown as \"FT: x.xms\" before the FPS value. Requires FPS to be visible.";
            }
        }

        private void SetField(ref string field, string value, [CallerMemberName] string? propertyName = null)
        {
            if (string.Equals(field, value, System.StringComparison.Ordinal))
            {
                return;
            }

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private void SetField(ref bool field, bool value, [CallerMemberName] string? propertyName = null)
        {
            if (field == value)
            {
                return;
            }

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (Equals(field, value))
            {
                return;
            }

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private void ShowOverlayButton_Click(object sender, RoutedEventArgs e)
        {
            // Manual preview/show of the gaming overlay. This only asks the launcher window to
            // open the overlay — it never touches the "automatic while in game" pipeline
            // (GameLaunched / GameExited / launcher hide mode stay exactly as configured).
            _mainViewModel?.RequestShowGamingOverlay();
        }

        private void GameResolutionCardExpander_Expanded(object sender, RoutedEventArgs e)
        {
            // Refresh shortcuts and current resolution when the user opens
            // the Game Resolution section — external games (e.g. COD from
            // Battle.net) are registered AFTER the page first loads.
            if (sender is System.Windows.Controls.Expander expander &&
                expander.Content is GameResolutionPage page)
            {
                page.RefreshShortcuts();
                page.RefreshCurrentResolution();
            }
        }
    }
}
