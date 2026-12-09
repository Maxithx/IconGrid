using System;
using System.Diagnostics;
using IconGrid.Helpers.Settings;
using IconGrid.Models;

namespace IconGrid.ViewModels.Settings
{
    public class MainViewModelSettingsPersistence
    {
        private readonly ConfigManager _configManager;

        public MainViewModelSettingsPersistence(ConfigManager configManager)
        {
            _configManager = configManager;
        }

        public void Save(ConfigModel config, MainViewModelSettingsState state)
        {
            try
            {
                config.ContentAreaHeight = state.ContentAreaHeight;
                config.IconsPerRow = state.IconsPerRow;
                config.IconScale = state.IconScale;
                config.UiScale = state.UiScale;
                config.GamingOverlayUiScale = state.GamingOverlayUiScale;
                config.GamingOverlayBackgroundHeight = state.GamingOverlayBackgroundHeight;
                config.GamingOverlayFpsResponsiveness = state.GamingOverlayFpsResponsiveness;
                config.GamingOverlayTransparentBackground = state.GamingOverlayTransparentBackground;
                config.GamingOverlayAutoTransparentBackground = state.GamingOverlayAutoTransparentBackground;
                config.GamingOverlayTextColor = state.GamingOverlayTextColor;
                config.GamingOverlayPositionPreset = state.GamingOverlayPositionPreset;
                config.GamingOverlayShowClock = state.GamingOverlayShowClock;
                config.GamingOverlayShowNetwork = state.GamingOverlayShowNetwork;
                config.GamingOverlayShowCpu = state.GamingOverlayShowCpu;
                config.GamingOverlayShowGpu = state.GamingOverlayShowGpu;
                config.GamingOverlayShowFps = state.GamingOverlayShowFps;
                config.GamingOverlayShowGpuClock = state.GamingOverlayShowGpuClock;
                config.GamingOverlayShowFrameTime = state.GamingOverlayShowFrameTime;
                config.GamingOverlaySkinName = state.GamingOverlaySkinName;
                config.GamingOverlaySkinJson = state.GamingOverlaySkinJson;
                config.GamingOverlayBlueprintJson = state.GamingOverlayBlueprintJson;
                config.GameLauncherAutoBehavior = state.GameLauncherAutoBehavior;
                config.AutoShowGamingOverlayOnGameStart = state.AutoShowGamingOverlayOnGameStart;
                config.AutoCloseGamingOverlayOnGameEnd = state.AutoCloseGamingOverlayOnGameEnd;
                config.RestoreLauncherAfterOverlayClosed = state.RestoreLauncherAfterOverlayClosed;
                config.GpuPowerSavingEnabled = state.GpuPowerSavingEnabled;
                config.GpuPowerSavingPowerLimitPercent = state.GpuPowerSavingPowerLimitPercent;
                config.GpuPowerSavingTempLimitEnabled = state.GpuPowerSavingTempLimitEnabled;
                config.GpuPowerSavingTempLimitCelsius = state.GpuPowerSavingTempLimitCelsius;
                config.GpuPowerSavingClockLimitPercent = state.GpuPowerSavingClockLimitPercent;
                config.GpuUndervoltEnabled = state.GpuUndervoltEnabled;
                config.GpuUndervoltGameProfile = state.GpuUndervoltGameProfile;
                config.GpuUndervoltIdleProfile = state.GpuUndervoltIdleProfile;
                config.GpuUndervoltTargetClockMhz = state.GpuUndervoltTargetClockMhz;
                config.GpuUndervoltTargetVoltageMv = state.GpuUndervoltTargetVoltageMv;
                config.GpuUndervoltTargetPowerLimitPercent = state.GpuUndervoltTargetPowerLimitPercent;
                config.GpuUndervoltCoreOffsetMhz = state.GpuUndervoltCoreOffsetMhz;
                config.GpuUndervoltMemoryOffsetMhz = state.GpuUndervoltMemoryOffsetMhz;
                config.GpuHotspotAlarmEnabled = state.GpuHotspotAlarmEnabled;
                config.GpuHotspotAlarmThresholdC = state.GpuHotspotAlarmThresholdC;
                config.HardwareGaugeTelemetry = state.HardwareGaugeTelemetry;
                config.ShowDesktopIcon = state.ShowDesktopIcon;
                config.IsAlwaysOnTop = state.IsAlwaysOnTop;
                config.ShowScrollButtons = state.ShowScrollButtons;
                config.IsLightTheme = state.IsLightTheme;
                config.StartWithWindows = state.StartWithWindows;
                config.StartupLaunchMode = state.StartupLaunchMode;
                config.ShowDevOverlay = state.ShowDevOverlay;
                config.IconRowSpacing = state.IconRowSpacing;
                config.LastRowPaddingAdjust = state.LastRowPaddingAdjust;
                config.CarouselVisibleIcons = state.CarouselVisibleIcons;
                config.TabNames = state.TabNames;
                config.Language = state.Language;
                config.WindowLeft = state.WindowLeft;
                config.WindowTop = state.WindowTop;
                config.SettingsWindowLeft = state.SettingsWindowLeft;
                config.SettingsWindowTop = state.SettingsWindowTop;
                config.SettingsWindowWidth = state.SettingsWindowWidth;
                config.SettingsWindowHeight = state.SettingsWindowHeight;
                config.SettingsWindowIsMaximized = state.SettingsWindowIsMaximized;
                config.GamingOverlayWindowLeft = state.GamingOverlayWindowLeft;
                config.GamingOverlayWindowTop = state.GamingOverlayWindowTop;
                config.LayoutPreset = state.LayoutPreset;
                config.LayoutSkipMinimized = state.LayoutSkipMinimized;
                config.LayoutCurrentMonitorOnly = state.LayoutCurrentMonitorOnly;
                config.LayoutIconGridSlot = state.LayoutIconGridSlot;
                config.LayoutReserveIconGridSlot = state.LayoutReserveIconGridSlot;
                config.LayoutIconGridSlotOffsetX = state.LayoutIconGridSlotOffsetX;
                config.LayoutIconGridSlotOffsetY = state.LayoutIconGridSlotOffsetY;
                config.LayoutIconGridSlots = state.LayoutIconGridSlots;
                config.LayoutLinks = state.LayoutLinks;
                config.SavedLayouts = state.SavedLayouts;
                config.FavoriteLayoutSlots = state.FavoriteLayoutSlots;
                config.EnableSlideUpAnimation = state.EnableSlideUpAnimation;
                config.EnableContentScroll = state.EnableContentScroll;
                config.IconViewMode = state.IconViewMode;
                config.RestoreGameResolutionAfterExit = state.RestoreGameResolutionAfterExit;
                config.LauncherHideMode = state.LauncherHideMode;
                config.IdleAutoHideDelaySeconds = state.IdleAutoHideDelaySeconds;
                config.PeekActivationMode = state.PeekActivationMode;
                config.AllowMultiMonitorDrag = state.AllowMultiMonitorDrag;
                config.GamingOverlayResolutionScales = state.GamingOverlayResolutionScales;
                config.WindowAnimationDurationMs = state.WindowAnimationDurationMs;
                config.FpsTarget = state.FpsTarget ?? new FpsTargetConfig();
                config.MonitorPingToNetGap = state.MonitorPingToNetGap;
                config.MonitorNetToDownloadGap = state.MonitorNetToDownloadGap;
                config.MonitorDownloadToUploadGap = state.MonitorDownloadToUploadGap;
                config.MonitorUploadToCpuGap = state.MonitorUploadToCpuGap;
                config.MonitorCpuToGpuGap = state.MonitorCpuToGpuGap;
                config.MonitorDivider0Visible = state.MonitorDivider0Visible;
                config.MonitorDivider1Visible = state.MonitorDivider1Visible;
                config.MonitorDivider2Visible = state.MonitorDivider2Visible;
                config.MonitorDivider3Visible = state.MonitorDivider3Visible;
                config.MonitorDividerGap = state.MonitorDividerGap;
                config.MonitorCpuBarGap = state.MonitorCpuBarGap;
                config.MonitorGpuBarGap = state.MonitorGpuBarGap;
                config.MonitorDownloadLabelToValueGap = state.MonitorDownloadLabelToValueGap;
                config.MonitorUploadLabelToValueGap = state.MonitorUploadLabelToValueGap;
                config.MonitorDownloadValueToUnitGap = state.MonitorDownloadValueToUnitGap;
                config.MonitorUploadValueToUnitGap = state.MonitorUploadValueToUnitGap;
                config.MonitorDownloadValueWidth = state.MonitorDownloadValueWidth;
                config.MonitorUploadValueWidth = state.MonitorUploadValueWidth;
                config.MonitorPingTargetMode = state.MonitorPingTargetMode;
                config.MonitorPingCustomTarget = state.MonitorPingCustomTarget;

                _configManager.SaveConfig(config);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to save settings: " + ex);
            }
        }
    }
}
