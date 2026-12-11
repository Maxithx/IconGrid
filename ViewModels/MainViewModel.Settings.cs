using IconGrid.Helpers.Hardware;
using IconGrid.Helpers.Settings;
using IconGrid.Helpers.Skin;
using IconGrid.Models;
using IconGrid.ViewModels.Settings;

namespace IconGrid.ViewModels
{
    public partial class MainViewModel
    {
        private ResourceMonitorViewModel? _resourceMonitor;

        /// <summary>
        /// Page-local view model for the Resources page (disk &amp; network monitor).
        /// Created lazily; its polling only runs while the page is visible.
        /// </summary>
        public ResourceMonitorViewModel ResourceMonitor => _resourceMonitor ??= new ResourceMonitorViewModel(this);

        private void ApplyConfig(ConfigModel config)
        {
            var state = MainViewModelConfigState.FromConfig(config);

            _iconsPerRow = state.IconsPerRow;
            _icon_scale = state.IconScale;
            _isAlwaysOnTop = state.IsAlwaysOnTop;
            _showScrollButtons = state.ShowScrollButtons;
            _themeState.ApplyConfig(config);
            _startWithWindows = state.StartWithWindows;
            // Restore the stored mode instead of hardcoding TaskScheduler: the save path
            // writes this field back to config, so hardcoding silently rewrote a
            // configured "Registry" mode on the first settings change.
            _startupLaunchMode = state.StartupLaunchMode;
            _uiScale = state.UiScale;
            _gamingOverlayUiScale = state.GamingOverlayUiScale <= 0 ? 1.0 : Math.Max(1.0, Math.Min(1.5, state.GamingOverlayUiScale));
            _gamingOverlayBackgroundHeight = state.GamingOverlayBackgroundHeight <= 0 ? GamingOverlayDefaultBackgroundHeight : state.GamingOverlayBackgroundHeight;
            _gamingOverlayFpsResponsiveness = state.GamingOverlayFpsResponsiveness <= 0 ? 1.0 : Math.Max(0.15, Math.Min(1.0, state.GamingOverlayFpsResponsiveness));
            _gamingOverlayTransparentBackground = state.GamingOverlayTransparentBackground;
            _gamingOverlayAutoTransparentBackground = state.GamingOverlayAutoTransparentBackground;
            _gamingOverlayTextColor = string.IsNullOrWhiteSpace(state.GamingOverlayTextColor) ? "#FFFFFF" : state.GamingOverlayTextColor;
            _gamingOverlayPositionPreset = string.IsNullOrWhiteSpace(state.GamingOverlayPositionPreset) ? "TopRight" : state.GamingOverlayPositionPreset;
            _gamingOverlayShowClock = state.GamingOverlayShowClock;
            _gamingOverlayShowNetwork = state.GamingOverlayShowNetwork;
            _gamingOverlayShowCpu = state.GamingOverlayShowCpu;
            _gamingOverlayShowGpu = state.GamingOverlayShowGpu;
            _gamingOverlayShowFps = state.GamingOverlayShowFps;
            _gamingOverlayShowGpuClock = state.GamingOverlayShowGpuClock;
            _gamingOverlayShowFrameTime = state.GamingOverlayShowFrameTime;
            _gamingOverlaySkin = GamingOverlaySkin.FromJson(state.GamingOverlaySkinJson);
            _gamingOverlaySkin.Name = state.GamingOverlaySkinName;
            _gamingOverlayBlueprint = OverlaySkinBlueprint.FromJson(state.GamingOverlayBlueprintJson);
            _gameLauncherAutoBehavior = state.GameLauncherAutoBehavior;
            _autoShowGamingOverlayOnGameStart = state.AutoShowGamingOverlayOnGameStart;
            _autoCloseGamingOverlayOnGameEnd = state.AutoCloseGamingOverlayOnGameEnd;
            _restoreLauncherAfterOverlayClosed = state.RestoreLauncherAfterOverlayClosed;
            _gpuPowerSavingEnabled = state.GpuPowerSavingEnabled;
            _gpuPowerSavingPowerLimitPercent = Math.Clamp(
                state.GpuPowerSavingPowerLimitPercent,
                NvmlGpuLimitController.MinPowerLimitPercent,
                NvmlGpuLimitController.MaxPowerLimitPercent);
            _gpuPowerSavingTempLimitEnabled = state.GpuPowerSavingTempLimitEnabled;
            _gpuPowerSavingTempLimitCelsius = Math.Clamp(
                state.GpuPowerSavingTempLimitCelsius,
                NvmlGpuLimitController.MinTempLimitCelsius,
                NvmlGpuLimitController.MaxTempLimitCelsius);
            _gpuPowerSavingClockLimitPercent = Math.Clamp(
                state.GpuPowerSavingClockLimitPercent,
                NvmlGpuLimitController.MinClockLimitPercent,
                NvmlGpuLimitController.MaxClockLimitPercent);
            _gpuUndervoltEnabled = state.GpuUndervoltEnabled;
            _gpuUndervoltGameProfile = Math.Clamp(state.GpuUndervoltGameProfile, 0, 9);
            _gpuUndervoltIdleProfile = Math.Clamp(state.GpuUndervoltIdleProfile, 0, 9);
            _gpuUndervoltTargetClockMhz = Math.Clamp(state.GpuUndervoltTargetClockMhz, 0, 2100);
            _gpuUndervoltTargetVoltageMv = state.GpuUndervoltTargetVoltageMv <= 0
                ? 0
                : Math.Clamp(state.GpuUndervoltTargetVoltageMv, 825, 1050);
            _gpuUndervoltTargetPowerLimitPercent = Math.Clamp(
                state.GpuUndervoltTargetPowerLimitPercent,
                70,
                100);
            _gpuUndervoltCoreOffsetMhz = Math.Clamp(
                state.GpuUndervoltCoreOffsetMhz,
                MinGpuUndervoltCoreOffsetMhz,
                MaxGpuUndervoltCoreOffsetMhz);
            _gpuUndervoltMemoryOffsetMhz = Math.Clamp(
                state.GpuUndervoltMemoryOffsetMhz,
                MinGpuUndervoltMemoryOffsetMhz,
                MaxGpuUndervoltMemoryOffsetMhz);
            _gpuHotspotAlarmEnabled = state.GpuHotspotAlarmEnabled;
            _hardwareGaugeTelemetry = state.HardwareGaugeTelemetry;
            _gpuHotspotAlarmThresholdC = Math.Clamp(
                state.GpuHotspotAlarmThresholdC,
                MinGpuHotspotAlarmCelsius,
                MaxGpuHotspotAlarmCelsius);
            _restoreGameResolutionAfterExit = state.RestoreGameResolutionAfterExit;
            _launcherHideMode = state.LauncherHideMode;
            _idleAutoHideDelaySeconds = state.IdleAutoHideDelaySeconds;
            _peekActivationMode = state.PeekActivationMode;
            // Persisted in config since the launcher-drag work; the field used to be
            // write-only (saved by the ViewModel state but never restored here), so the
            // "drag across monitors" toggle was silently lost on every restart.
            _allowMultiMonitorDrag = state.AllowMultiMonitorDrag;
            _gamingOverlayResolutionScales = state.GamingOverlayResolutionScales ?? new Dictionary<string, double>();
            _showDesktopIcon = state.ShowDesktopIcon;
            _showDevOverlay = state.ShowDevOverlay;
            _layoutMeasurements.ApplyMeasurementState(state.IconRowSpacing, state.LastRowPaddingAdjust, state.IconViewMode, state.CarouselVisibleIcons);
            _enableSlideUpAnimation = state.EnableSlideUpAnimation;
            _enableContentScroll = state.EnableContentScroll;
            _monitorPingToNetGap = state.MonitorPingToNetGap;
            _monitorNetToDownloadGap = state.MonitorNetToDownloadGap;
            _monitorDownloadToUploadGap = state.MonitorDownloadToUploadGap;
            _monitorUploadToCpuGap = state.MonitorUploadToCpuGap;
            _monitorCpuToGpuGap = state.MonitorCpuToGpuGap;
            _monitorDivider0Visible = state.MonitorDivider0Visible;
            _monitorDivider1Visible = state.MonitorDivider1Visible;
            _monitorDivider2Visible = state.MonitorDivider2Visible;
            _monitorDivider3Visible = state.MonitorDivider3Visible;
            _monitorDividerGap = state.MonitorDividerGap;
            _monitorCpuBarGap = state.MonitorCpuBarGap;
            _monitorGpuBarGap = state.MonitorGpuBarGap;
            _monitorDownloadLabelToValueGap = state.MonitorDownloadLabelToValueGap;
            _monitorUploadLabelToValueGap = state.MonitorUploadLabelToValueGap;
            _monitorDownloadValueToUnitGap = state.MonitorDownloadValueToUnitGap;
            _monitorUploadValueToUnitGap = state.MonitorUploadValueToUnitGap;
            _monitorDownloadValueWidth = state.MonitorDownloadValueWidth;
            _monitorUploadValueWidth = state.MonitorUploadValueWidth;
            _monitorPingTargetMode = NormalizePingTargetMode(state.MonitorPingTargetMode);
            _monitorPingCustomTarget = state.MonitorPingCustomTarget ?? "";
            // Apply ping target to SystemMonitor so it takes effect immediately on next Update().
            _systemMonitor.ConfigurePingTarget(ParsePingTargetMode(_monitorPingTargetMode), _monitorPingCustomTarget);
            _windowAnimationDurationMs = state.WindowAnimationDurationMs;
            _language = state.Language;
            _windowStateStore.ApplyConfig(
                state.WindowLeft,
                state.WindowTop,
                state.SettingsWindowLeft,
                state.SettingsWindowTop,
                state.SettingsWindowWidth,
                state.SettingsWindowHeight,
                state.SettingsWindowIsMaximized,
                state.GamingOverlayWindowLeft,
                state.GamingOverlayWindowTop);
            _fpsTarget = state.FpsTarget ?? new FpsTargetConfig();
            _layoutState.ApplyConfig(config);
            NotifyConfigApplied();

            // Every group owns a palette. Groups saved before per-group skins existed adopt the
            // palette that was loaded from config, so switching bars can never carry the look of
            // another bar over.
            foreach (var overlayGroup in _gamingOverlayBlueprint.Groups)
            {
                if (string.IsNullOrWhiteSpace(overlayGroup.SkinJson))
                {
                    // The shipped group always starts from the shipped palette: it must never
                    // inherit the colours of a design that was imported earlier.
                    overlayGroup.SkinJson = overlayGroup.IsSystem
                        ? GamingOverlaySkin.CreateDefault().ToJson()
                        : _gamingOverlaySkin.ToJson();
                }
            }

            // Older blueprints left the group property empty on the shipped modules, which only
            // works as long as the system group stays first in the list. Pin it explicitly.
            var systemGroupForBlocks = _gamingOverlayBlueprint.Groups.FirstOrDefault(candidate => candidate.IsSystem);
            if (systemGroupForBlocks != null)
            {
                foreach (var blueprintBlock in _gamingOverlayBlueprint.Layout)
                {
                    blueprintBlock.Props ??= new System.Collections.Generic.Dictionary<string, string>();
                    if (string.IsNullOrWhiteSpace(blueprintBlock.GroupId))
                    {
                        blueprintBlock.Props["group"] = systemGroupForBlocks.Id;
                    }
                }
            }

            // Restore the palette of whichever bar is active (a group may carry its own skin).
            ApplyActiveGroupSkin();
        }

        private void ApplyDefaultSettingsState()
        {
            _iconsPerRow = 4;
            _layoutMeasurements.ApplyMeasurementState(0, 0, "Grid");
            _icon_scale = 1.0;
            _uiScale = 1.0;
            _gamingOverlayUiScale = 1.0;
            _gamingOverlayBackgroundHeight = GamingOverlayDefaultBackgroundHeight;
            _gamingOverlayFpsResponsiveness = 1.0;
            _gamingOverlayTransparentBackground = false;
            _gamingOverlayAutoTransparentBackground = false;
            _gamingOverlayTextColor = "#FFFFFF";
            _gamingOverlayPositionPreset = "TopRight";
            _gamingOverlayShowClock = true;
            _gamingOverlayShowNetwork = true;
            _gamingOverlayShowCpu = true;
            _gamingOverlayShowGpu = true;
            _gamingOverlayShowFps = true;
            _gamingOverlayShowGpuClock = true;
            _gamingOverlayShowFrameTime = true;
            _gamingOverlaySkin = GamingOverlaySkin.CreateDefault();
            _gamingOverlayBlueprint = OverlayBlueprintDefaults.CreateClassic();
            _gameLauncherAutoBehavior = 0;
            _autoShowGamingOverlayOnGameStart = true;
            _autoCloseGamingOverlayOnGameEnd = false;
            _restoreLauncherAfterOverlayClosed = false;
            _gpuPowerSavingEnabled = false;
            _gpuPowerSavingPowerLimitPercent = 70;
            _gpuPowerSavingTempLimitEnabled = true;
            _gpuPowerSavingTempLimitCelsius = 70;
            _gpuPowerSavingClockLimitPercent = 60;
            _gpuUndervoltEnabled = false;
            _gpuUndervoltGameProfile = 1;
            _gpuUndervoltIdleProfile = 0;
            _gpuUndervoltTargetClockMhz = 0;
            _gpuUndervoltTargetVoltageMv = 925;
            _gpuUndervoltTargetPowerLimitPercent = 100;
            _gpuUndervoltCoreOffsetMhz = 0;
            _gpuUndervoltMemoryOffsetMhz = 0;
            _gpuHotspotAlarmEnabled = false;
            _gpuHotspotAlarmThresholdC = 100;
            _gpuHotspotAlertState?.UpdateSettings(_gpuHotspotAlarmEnabled, _gpuHotspotAlarmThresholdC);
            _restoreGameResolutionAfterExit = true;
            _launcherHideMode = 0;
            _idleAutoHideDelaySeconds = 2;
            _peekActivationMode = 0;
            _allowMultiMonitorDrag = false;
            _gamingOverlayResolutionScales = new Dictionary<string, double>();
            _isAlwaysOnTop = false;
            _showScrollButtons = true;
            _enableContentScroll = true;
            _startWithWindows = false;
            _startupLaunchMode = StartupLaunchMode.TaskScheduler;
            _showDevOverlay = false;
            _language = "da";
            _themeState.SetIsLightTheme(true);
            _windowAnimationDurationMs = 250;
            _fpsTarget = new FpsTargetConfig();
        }

        private ConfigModel LoadConfiguredState()
        {
            var config = _configManager.LoadConfig();
            config.EnsureTabNames();
            ApplyConfig(config);
            return config;
        }

        // Sliders and numeric boxes call SaveSettingsToConfig on every tick. Writing
        // config.json (~25 KB: temp file + atomic replace) per tick meant dozens of writes
        // per second while dragging, so writes are coalesced: at most one every
        // SettingsSaveCoalesceMs, with a trailing write so the final value always lands.
        private const int SettingsSaveCoalesceMs = 500;
        private DateTime _lastSettingsSaveUtc = DateTime.MinValue;
        private System.Windows.Threading.DispatcherTimer? _settingsSaveTimer;

        private void SaveSettingsToConfig()
        {
            if (_isInitializing || _tabsState == null || Items == null)
                return;

            if (DateTime.UtcNow - _lastSettingsSaveUtc < TimeSpan.FromMilliseconds(SettingsSaveCoalesceMs))
            {
                ScheduleTrailingSettingsSave();
                return;
            }

            PersistSettingsToConfig();
        }

        private void ScheduleTrailingSettingsSave()
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher == null)
            {
                PersistSettingsToConfig();
                return;
            }

            if (_settingsSaveTimer != null)
            {
                // Already scheduled: the pending write will pick up the newest values.
                return;
            }

            _settingsSaveTimer = new System.Windows.Threading.DispatcherTimer(
                System.Windows.Threading.DispatcherPriority.Background,
                dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(SettingsSaveCoalesceMs)
            };
            _settingsSaveTimer.Tick += (_, _) =>
            {
                _settingsSaveTimer?.Stop();
                _settingsSaveTimer = null;
                PersistSettingsToConfig();
            };
            _settingsSaveTimer.Start();
        }

        /// <summary>Writes any pending coalesced settings change immediately (app shutdown).</summary>
        public void FlushPendingSettingsSave()
        {
            if (_settingsSaveTimer == null)
            {
                return;
            }

            _settingsSaveTimer.Stop();
            _settingsSaveTimer = null;
            PersistSettingsToConfig();
        }

        private void PersistSettingsToConfig()
        {
            _lastSettingsSaveUtc = DateTime.UtcNow;

            var state = new MainViewModelSettingsState
            {
                ContentAreaHeight = _layoutMeasurements.CalculateContentAreaHeight(CurrentItemCount, IconsPerRow, EffectiveIconScale, _enableContentScroll),
                IconsPerRow = _iconsPerRow,
                IconScale = _icon_scale,
                UiScale = _uiScale,
                GamingOverlayUiScale = _gamingOverlayUiScale,
                GamingOverlayBackgroundHeight = _gamingOverlayBackgroundHeight,
                GamingOverlayFpsResponsiveness = _gamingOverlayFpsResponsiveness,
                GamingOverlayTransparentBackground = _gamingOverlayTransparentBackground,
                GamingOverlayAutoTransparentBackground = _gamingOverlayAutoTransparentBackground,
                GamingOverlayTextColor = _gamingOverlayTextColor,
                GamingOverlayPositionPreset = _gamingOverlayPositionPreset,
                GamingOverlayShowClock = _gamingOverlayShowClock,
                GamingOverlayShowNetwork = _gamingOverlayShowNetwork,
                GamingOverlayShowCpu = _gamingOverlayShowCpu,
                GamingOverlayShowGpu = _gamingOverlayShowGpu,
                GamingOverlayShowFps = _gamingOverlayShowFps,
                GamingOverlayShowGpuClock = _gamingOverlayShowGpuClock,
                GamingOverlayShowFrameTime = _gamingOverlayShowFrameTime,
                GamingOverlaySkinName = _gamingOverlaySkin.Name,
                GamingOverlaySkinJson = _gamingOverlaySkin.ToJson(),
                GamingOverlayBlueprintJson = _gamingOverlayBlueprint.ToJson(),
                GameLauncherAutoBehavior = _gameLauncherAutoBehavior,
                AutoShowGamingOverlayOnGameStart = _autoShowGamingOverlayOnGameStart,
                AutoCloseGamingOverlayOnGameEnd = _autoCloseGamingOverlayOnGameEnd,
                RestoreLauncherAfterOverlayClosed = _restoreLauncherAfterOverlayClosed,
                GpuPowerSavingEnabled = _gpuPowerSavingEnabled,
                GpuPowerSavingPowerLimitPercent = _gpuPowerSavingPowerLimitPercent,
                GpuPowerSavingTempLimitEnabled = _gpuPowerSavingTempLimitEnabled,
                GpuPowerSavingTempLimitCelsius = _gpuPowerSavingTempLimitCelsius,
                GpuPowerSavingClockLimitPercent = _gpuPowerSavingClockLimitPercent,
                GpuUndervoltEnabled = _gpuUndervoltEnabled,
                GpuUndervoltGameProfile = _gpuUndervoltGameProfile,
                GpuUndervoltIdleProfile = _gpuUndervoltIdleProfile,
                GpuUndervoltTargetClockMhz = _gpuUndervoltTargetClockMhz,
                GpuUndervoltTargetVoltageMv = _gpuUndervoltTargetVoltageMv,
                GpuUndervoltTargetPowerLimitPercent = _gpuUndervoltTargetPowerLimitPercent,
                GpuUndervoltCoreOffsetMhz = _gpuUndervoltCoreOffsetMhz,
                GpuUndervoltMemoryOffsetMhz = _gpuUndervoltMemoryOffsetMhz,
                GpuHotspotAlarmEnabled = _gpuHotspotAlarmEnabled,
                GpuHotspotAlarmThresholdC = _gpuHotspotAlarmThresholdC,
                HardwareGaugeTelemetry = _hardwareGaugeTelemetry,
                ShowDesktopIcon = _showDesktopIcon,
                IsAlwaysOnTop = _isAlwaysOnTop,
                ShowScrollButtons = _showScrollButtons,
                IsLightTheme = _themeState.IsLightTheme,
                StartWithWindows = _startWithWindows,
                StartupLaunchMode = _startupLaunchMode,
                ShowDevOverlay = _showDevOverlay,
                IconRowSpacing = _layoutMeasurements.IconRowSpacing,
                LastRowPaddingAdjust = _layoutMeasurements.LastRowPaddingAdjust,
                CarouselVisibleIcons = _layoutMeasurements.CarouselVisibleIcons,
                TabNames = Tabs.ToList(),
                Language = _language,
                EnableSlideUpAnimation = _enableSlideUpAnimation,
                EnableContentScroll = _enableContentScroll,
                IconViewMode = _layoutMeasurements.IconViewMode,
                RestoreGameResolutionAfterExit = _restoreGameResolutionAfterExit,
                LauncherHideMode = _launcherHideMode,
                IdleAutoHideDelaySeconds = _idleAutoHideDelaySeconds,
                PeekActivationMode = _peekActivationMode,
                AllowMultiMonitorDrag = _allowMultiMonitorDrag,
                GamingOverlayResolutionScales = _gamingOverlayResolutionScales,
                WindowAnimationDurationMs = _windowAnimationDurationMs,
                FpsTarget = _fpsTarget,
                MonitorPingToNetGap = _monitorPingToNetGap,
                MonitorNetToDownloadGap = _monitorNetToDownloadGap,
                MonitorDownloadToUploadGap = _monitorDownloadToUploadGap,
                MonitorUploadToCpuGap = _monitorUploadToCpuGap,
                MonitorCpuToGpuGap = _monitorCpuToGpuGap,
                MonitorDivider0Visible = _monitorDivider0Visible,
                MonitorDivider1Visible = _monitorDivider1Visible,
                MonitorDivider2Visible = _monitorDivider2Visible,
                MonitorDivider3Visible = _monitorDivider3Visible,
                MonitorDividerGap = _monitorDividerGap,
                MonitorCpuBarGap = _monitorCpuBarGap,
                MonitorGpuBarGap = _monitorGpuBarGap,
                MonitorDownloadLabelToValueGap = _monitorDownloadLabelToValueGap,
                MonitorUploadLabelToValueGap = _monitorUploadLabelToValueGap,
                MonitorDownloadValueToUnitGap = _monitorDownloadValueToUnitGap,
                MonitorUploadValueToUnitGap = _monitorUploadValueToUnitGap,
                MonitorDownloadValueWidth = _monitorDownloadValueWidth,
                MonitorUploadValueWidth = _monitorUploadValueWidth,
                MonitorPingTargetMode = _monitorPingTargetMode,
                MonitorPingCustomTarget = _monitorPingCustomTarget,
            };

            _layoutState.ApplyToSettingsState(state);
            _windowStateStore.ApplyToSettingsState(state);
            _settingsPersistence.Save(_config, state);
        }

        private bool _hardwareGaugeTelemetry = true;

        /// <summary>
        /// Hardware page presentation: live telemetry as gauges (true) or as the classic metric
        /// chips (false). Persisted so the page looks the same after a restart.
        /// </summary>
        public bool HardwareGaugeTelemetry
        {
            get => _hardwareGaugeTelemetry;
            set
            {
                if (SetField(ref _hardwareGaugeTelemetry, value))
                {
                    SaveSettingsToConfig();
                }
            }
        }
    }
}