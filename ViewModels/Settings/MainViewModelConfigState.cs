using IconGrid.Models;

namespace IconGrid.ViewModels.Settings
{
    public class MainViewModelConfigState
    {
        public int IconsPerRow { get; init; }
        public double IconScale { get; init; }
        public bool IsAlwaysOnTop { get; init; }
        public bool ShowScrollButtons { get; init; }
        public bool StartWithWindows { get; init; }
        public StartupLaunchMode StartupLaunchMode { get; init; }
        public double UiScale { get; init; }
        public double GamingOverlayUiScale { get; init; }
        public double GamingOverlayBackgroundHeight { get; init; } = 20;
        public double GamingOverlayFpsResponsiveness { get; init; }
        public bool GamingOverlayTransparentBackground { get; init; }
        public bool GamingOverlayAutoTransparentBackground { get; init; }
        public string GamingOverlayTextColor { get; init; } = "#FFFFFF";
        public string GamingOverlayPositionPreset { get; init; } = "TopRight";
        public bool GamingOverlayShowClock { get; init; } = true;
        public bool GamingOverlayShowNetwork { get; init; } = true;
        public bool GamingOverlayShowCpu { get; init; } = true;
        public bool GamingOverlayShowGpu { get; init; } = true;
        public bool GamingOverlayShowFps { get; init; } = true;
        public bool GamingOverlayShowGpuClock { get; init; } = true;
        public bool GamingOverlayShowFrameTime { get; init; } = true;
        public string GamingOverlaySkinName { get; init; } = GamingOverlaySkin.DefaultName;
        public string GamingOverlaySkinJson { get; init; } = string.Empty;
        public string GamingOverlayBlueprintJson { get; init; } = string.Empty;
        public int GameLauncherAutoBehavior { get; init; }
        public bool AutoShowGamingOverlayOnGameStart { get; init; } = true;
        public bool AutoCloseGamingOverlayOnGameEnd { get; init; }
        public bool RestoreLauncherAfterOverlayClosed { get; init; }
        public bool GpuPowerSavingEnabled { get; init; }
        public int GpuPowerSavingPowerLimitPercent { get; init; } = 70;
        public bool GpuPowerSavingTempLimitEnabled { get; init; } = true;
        public int GpuPowerSavingTempLimitCelsius { get; init; } = 70;
        public int GpuPowerSavingClockLimitPercent { get; init; } = 60;
        public bool GpuUndervoltEnabled { get; init; }
        public int GpuUndervoltGameProfile { get; init; } = 1;
        public int GpuUndervoltIdleProfile { get; init; }
        public int GpuUndervoltTargetClockMhz { get; init; }
        public int GpuUndervoltTargetVoltageMv { get; init; }
        public int GpuUndervoltTargetPowerLimitPercent { get; init; } = 100;
        public int GpuUndervoltCoreOffsetMhz { get; init; }
        public int GpuUndervoltMemoryOffsetMhz { get; init; }
        public bool GpuHotspotAlarmEnabled { get; init; }
        public int GpuHotspotAlarmThresholdC { get; init; } = 100;
        public bool HardwareGaugeTelemetry { get; init; } = true;
        public bool ShowDesktopIcon { get; init; }
        public bool ShowDevOverlay { get; init; }
        public double IconRowSpacing { get; init; }
        public double LastRowPaddingAdjust { get; init; }
        public int CarouselVisibleIcons { get; init; } = 4;
        public bool EnableSlideUpAnimation { get; init; }
        public bool EnableContentScroll { get; init; }
        public string IconViewMode { get; init; } = "Grid";
        public bool RestoreGameResolutionAfterExit { get; init; } = true;
        public int LauncherHideMode { get; init; }
        public int IdleAutoHideDelaySeconds { get; init; }
        public int PeekActivationMode { get; init; }
        public bool AllowMultiMonitorDrag { get; init; }
        public Dictionary<string, double> GamingOverlayResolutionScales { get; init; } = new();
        public int WindowAnimationDurationMs { get; init; }
        public FpsTargetConfig FpsTarget { get; init; } = new();
        public double MonitorPingToNetGap { get; init; } = 4;
        public double MonitorNetToDownloadGap { get; init; } = 4;
        public double MonitorDownloadToUploadGap { get; init; } = 4;
        public double MonitorUploadToCpuGap { get; init; } = 4;
        public double MonitorCpuToGpuGap { get; init; } = 4;
        public bool MonitorDivider0Visible { get; init; } = true;
        public bool MonitorDivider1Visible { get; init; } = true;
        public bool MonitorDivider2Visible { get; init; } = true;
        public bool MonitorDivider3Visible { get; init; } = true;
        public double MonitorDividerGap { get; init; } = 16;
        public double MonitorCpuBarGap { get; init; } = 8;
        public double MonitorGpuBarGap { get; init; } = 8;
        public double MonitorDownloadLabelToValueGap { get; init; } = 4;
        public double MonitorUploadLabelToValueGap { get; init; } = 4;
        public double MonitorDownloadValueToUnitGap { get; init; } = 4;
        public double MonitorUploadValueToUnitGap { get; init; } = 4;
        public double MonitorDownloadValueWidth { get; init; } = 20;
        public double MonitorUploadValueWidth { get; init; } = 20;
        public string MonitorPingTargetMode { get; init; } = "Auto";
        public string MonitorPingCustomTarget { get; init; } = "";
        public string Language { get; init; } = "da";
        public double? WindowLeft { get; init; }
        public double? WindowTop { get; init; }
        public double? SettingsWindowLeft { get; init; }
        public double? SettingsWindowTop { get; init; }
        public double? SettingsWindowWidth { get; init; }
        public double? SettingsWindowHeight { get; init; }
        public bool SettingsWindowIsMaximized { get; init; }
        public double? GamingOverlayWindowLeft { get; init; }
        public double? GamingOverlayWindowTop { get; init; }

        public static MainViewModelConfigState FromConfig(ConfigModel config)
        {
            return new MainViewModelConfigState
            {
                IconsPerRow = config.IconsPerRow < 4 ? 4 : config.IconsPerRow,
                IconScale = NormalizeRange(config.IconScale, 0.82, 1.5, 1.0),
                IsAlwaysOnTop = config.IsAlwaysOnTop,
                ShowScrollButtons = config.ShowScrollButtons,
                StartWithWindows = config.StartWithWindows,
                StartupLaunchMode = config.StartupLaunchMode,
                UiScale = NormalizeRange(config.UiScale, 0.8, 1.0, 1.0),
                GamingOverlayUiScale = NormalizeRange(config.GamingOverlayUiScale, 1.0, 1.5, 1.0),
                GamingOverlayBackgroundHeight = NormalizeOverlayBackgroundHeight(config.GamingOverlayBackgroundHeight),
                GamingOverlayFpsResponsiveness = NormalizeRange(config.GamingOverlayFpsResponsiveness, 0.15, 0.95, 0.78),
                GamingOverlayTransparentBackground = config.GamingOverlayTransparentBackground,
                GamingOverlayAutoTransparentBackground = config.GamingOverlayAutoTransparentBackground,
                GamingOverlayTextColor = string.IsNullOrWhiteSpace(config.GamingOverlayTextColor) ? "#FFFFFF" : config.GamingOverlayTextColor,
                GamingOverlayPositionPreset = string.IsNullOrWhiteSpace(config.GamingOverlayPositionPreset) ? "TopRight" : config.GamingOverlayPositionPreset,
                GamingOverlayShowClock = config.GamingOverlayShowClock,
                GamingOverlayShowNetwork = config.GamingOverlayShowNetwork,
                GamingOverlayShowCpu = config.GamingOverlayShowCpu,
                GamingOverlayShowGpu = config.GamingOverlayShowGpu,
                GamingOverlayShowFps = config.GamingOverlayShowFps,
                GamingOverlayShowGpuClock = config.GamingOverlayShowGpuClock,
                GamingOverlayShowFrameTime = config.GamingOverlayShowFrameTime,
                GamingOverlaySkinName = string.IsNullOrWhiteSpace(config.GamingOverlaySkinName) ? GamingOverlaySkin.DefaultName : config.GamingOverlaySkinName,
                GamingOverlaySkinJson = config.GamingOverlaySkinJson ?? string.Empty,
                GamingOverlayBlueprintJson = config.GamingOverlayBlueprintJson ?? string.Empty,
                GameLauncherAutoBehavior = config.GameLauncherAutoBehavior,
                AutoShowGamingOverlayOnGameStart = config.AutoShowGamingOverlayOnGameStart,
                AutoCloseGamingOverlayOnGameEnd = config.AutoCloseGamingOverlayOnGameEnd,
                RestoreLauncherAfterOverlayClosed = config.RestoreLauncherAfterOverlayClosed,
                GpuPowerSavingEnabled = config.GpuPowerSavingEnabled,
                GpuPowerSavingPowerLimitPercent = config.GpuPowerSavingPowerLimitPercent,
                GpuPowerSavingTempLimitEnabled = config.GpuPowerSavingTempLimitEnabled,
                GpuPowerSavingTempLimitCelsius = config.GpuPowerSavingTempLimitCelsius,
                GpuPowerSavingClockLimitPercent = config.GpuPowerSavingClockLimitPercent,
                GpuUndervoltEnabled = config.GpuUndervoltEnabled,
                GpuUndervoltGameProfile = config.GpuUndervoltGameProfile,
                GpuUndervoltIdleProfile = config.GpuUndervoltIdleProfile,
                GpuUndervoltTargetClockMhz = config.GpuUndervoltTargetClockMhz,
                GpuUndervoltTargetVoltageMv = config.GpuUndervoltTargetVoltageMv,
                GpuUndervoltTargetPowerLimitPercent = config.GpuUndervoltTargetPowerLimitPercent,
                GpuUndervoltCoreOffsetMhz = config.GpuUndervoltCoreOffsetMhz,
                GpuUndervoltMemoryOffsetMhz = config.GpuUndervoltMemoryOffsetMhz,
                GpuHotspotAlarmEnabled = config.GpuHotspotAlarmEnabled,
                GpuHotspotAlarmThresholdC = config.GpuHotspotAlarmThresholdC,
                HardwareGaugeTelemetry = config.HardwareGaugeTelemetry,
                ShowDesktopIcon = config.ShowDesktopIcon,
                ShowDevOverlay = config.ShowDevOverlay,
                IconRowSpacing = NormalizeRange(config.IconRowSpacing, -50, 50, 0),
                LastRowPaddingAdjust = Math.Max(-20, Math.Min(20, config.LastRowPaddingAdjust)),
                CarouselVisibleIcons = Math.Max(1, Math.Min(12, config.CarouselVisibleIcons)),
                EnableSlideUpAnimation = config.EnableSlideUpAnimation,
                EnableContentScroll = config.EnableContentScroll,
                IconViewMode = string.Equals(config.IconViewMode, "Carousel", StringComparison.OrdinalIgnoreCase) ? "Carousel" : "Grid",
                RestoreGameResolutionAfterExit = config.RestoreGameResolutionAfterExit,
                LauncherHideMode = Math.Clamp(config.LauncherHideMode, 0, 3),
                IdleAutoHideDelaySeconds = Math.Max(1, Math.Min(10, config.IdleAutoHideDelaySeconds)),
                PeekActivationMode = config.PeekActivationMode == 1 ? 1 : 0,
                AllowMultiMonitorDrag = config.AllowMultiMonitorDrag,
                GamingOverlayResolutionScales = config.GamingOverlayResolutionScales ?? new Dictionary<string, double>(),
                WindowAnimationDurationMs = Math.Clamp(config.WindowAnimationDurationMs, 0, 1000),
                FpsTarget = config.FpsTarget ?? new FpsTargetConfig(),
                Language = string.IsNullOrWhiteSpace(config.Language) ? "da" : config.Language,
                WindowLeft = config.WindowLeft,
                WindowTop = config.WindowTop,
                SettingsWindowLeft = config.SettingsWindowLeft,
                SettingsWindowTop = config.SettingsWindowTop,
                SettingsWindowWidth = config.SettingsWindowWidth,
                SettingsWindowHeight = config.SettingsWindowHeight,
                SettingsWindowIsMaximized = config.SettingsWindowIsMaximized,
                GamingOverlayWindowLeft = config.GamingOverlayWindowLeft,
                GamingOverlayWindowTop = config.GamingOverlayWindowTop,
                MonitorPingToNetGap = NormalizeRange(config.MonitorPingToNetGap, -20, 30, 4),
                MonitorNetToDownloadGap = NormalizeRange(config.MonitorNetToDownloadGap, -20, 30, 4),
                MonitorDownloadToUploadGap = NormalizeRange(config.MonitorDownloadToUploadGap, -20, 30, 4),
                MonitorUploadToCpuGap = NormalizeRange(config.MonitorUploadToCpuGap, -20, 30, 4),
                MonitorCpuToGpuGap = NormalizeRange(config.MonitorCpuToGpuGap, -20, 30, 4),
                MonitorDivider0Visible = config.MonitorDivider0Visible,
                MonitorDivider1Visible = config.MonitorDivider1Visible,
                MonitorDivider2Visible = config.MonitorDivider2Visible,
                MonitorDivider3Visible = config.MonitorDivider3Visible,
                MonitorDividerGap = NormalizeRange(config.MonitorDividerGap, 0, 30, 16),
                MonitorCpuBarGap = NormalizeRange(config.MonitorCpuBarGap, 0, 30, 8),
                MonitorGpuBarGap = NormalizeRange(config.MonitorGpuBarGap, 0, 30, 8),
                MonitorDownloadLabelToValueGap = NormalizeRange(config.MonitorDownloadLabelToValueGap, 0, 30, 4),
                MonitorUploadLabelToValueGap = NormalizeRange(config.MonitorUploadLabelToValueGap, 0, 30, 4),
                MonitorDownloadValueToUnitGap = NormalizeRange(config.MonitorDownloadValueToUnitGap, 0, 30, 4),
                MonitorUploadValueToUnitGap = NormalizeRange(config.MonitorUploadValueToUnitGap, 0, 30, 4),
                MonitorDownloadValueWidth = NormalizeRange(config.MonitorDownloadValueWidth, 0, 120, 20),
                MonitorUploadValueWidth = NormalizeRange(config.MonitorUploadValueWidth, 0, 120, 20),
                // Ping target: whitelist to known values. Unknown / missing -> "Auto".
                MonitorPingTargetMode = NormalizePingMode(config.MonitorPingTargetMode),
                MonitorPingCustomTarget = config.MonitorPingCustomTarget ?? ""
            };
        }

        /// <summary>
        /// Guards the persisted gaming overlay background height. 20 px is the design
        /// default; values outside 20-120 px (0 from an old/hand-edited config, or
        /// absurd values) fall back to the default so the overlay bar stays visible.
        /// NaN is caught explicitly: every comparison against NaN is false, so a bare
        /// range check would let NaN through into the overlay window height.
        /// </summary>
        private static double NormalizeOverlayBackgroundHeight(double raw)
        {
            return NormalizeRange(raw, 20, 120, MainViewModel.GamingOverlayDefaultBackgroundHeight);
        }

        /// <summary>
        /// Clamps a persisted number to the range its runtime setter accepts.
        /// NaN and the infinities fall back to <paramref name="fallback"/>: a NaN that
        /// reaches the layout math turns into a NaN window/Thickness size, which makes
        /// WPF throw during measure/arrange.
        /// </summary>
        private static double NormalizeRange(double raw, double min, double max, double fallback)
        {
            if (double.IsNaN(raw) || double.IsInfinity(raw))
                return fallback;

            return Math.Max(min, Math.Min(max, raw));
        }

        private static string NormalizePingMode(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Auto";
            return raw switch
            {
                "Auto" => "Auto",
                "Gateway" => "Gateway",
                "Cloudflare" => "Cloudflare",
                "Google" => "Google",
                "Custom" => "Custom",
                _ => "Auto"
            };
        }
    }
}
