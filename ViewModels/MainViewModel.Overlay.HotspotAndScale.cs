using System;
using System.Collections.Generic;
using IconGrid.Helpers.Hardware;
using IconGrid.Helpers.Launcher;
using IconGrid.Helpers.Skin;
using IconGrid.Models;
using IconGrid.ViewModels.Launcher;

namespace IconGrid.ViewModels
{
    public partial class MainViewModel
    {
        /// <summary>
        /// Compact hotspot warning shown at the left end of the gaming overlay. The state
        /// machine lives in <see cref="GpuHotspotAlertState"/> so the overlay and the Hardware
        /// page can share the same telemetry rules.
        /// </summary>
        public GpuHotspotAlertState GamingOverlayHotspotAlert => _gpuHotspotAlertState;

        public bool GamingOverlayHotspotAlertVisible => _gpuHotspotAlertState.IsVisible;
        public bool GamingOverlayHotspotAlertCritical => _gpuHotspotAlertState.IsCritical;

        public string GamingOverlayHotspotAlertText
        {
            get
            {
                if (!_gpuHotspotAlertState.IsVisible)
                {
                    return string.Empty;
                }

                var hotspot = _gpuHotspotAlertState.HotspotCelsius ?? 0;
                return string.Format(
                    _localizationState.Get(Language, "GamingOverlayHotspotAlertFormat"),
                    hotspot);
            }
        }

        public string GamingOverlayHotspotAlertTooltip
        {
            get
            {
                if (!_gpuHotspotAlertState.IsVisible)
                {
                    return string.Empty;
                }

                return string.Format(
                    _localizationState.Get(Language, "GamingOverlayHotspotAlertTooltipFormat"),
                    _gpuHotspotAlertState.HotspotCelsius ?? 0,
                    _gpuHotspotAlertState.GpuCelsius ?? 0,
                    _gpuHotspotAlertState.DeltaCelsius ?? 0,
                    _gpuHotspotAlertState.ThresholdCelsius);
            }
        }

        /// <summary>
        /// Runs the visual demo used by the "Test hotspot alert" button. The real alarm settings
        /// are untouched, and the demo ends by itself after a few seconds.
        /// </summary>
        public void StartGamingOverlayHotspotAlertDemo()
        {
            _gpuHotspotAlertState.StartDemo(TimeSpan.FromSeconds(8));
            _ = EndGamingOverlayHotspotAlertDemoAsync();
        }

        private async System.Threading.Tasks.Task EndGamingOverlayHotspotAlertDemoAsync()
        {
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(8));
            _gpuHotspotAlertState.Refresh();
        }

        /// <summary>
        /// Opt-in: warn when the GPU hotspot is hot or far above the GPU temperature,
        /// which usually means the cooler lost contact with the chip (paste/pads or
        /// mounting pressure) and the card throttles long before its power limit.
        /// </summary>
        public bool GpuHotspotAlarmEnabled
        {
            get => _gpuHotspotAlarmEnabled;
            set
            {
                if (SetField(ref _gpuHotspotAlarmEnabled, value))
                {
                    _gpuHotspotAlertState.UpdateSettings(_gpuHotspotAlarmEnabled, _gpuHotspotAlarmThresholdC);
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Hot spot alarm threshold in °C (90-105, default 100). The separate
        /// delta warning (hot spot more than 15 °C above the GPU edge) stays active.
        /// </summary>
        public int GpuHotspotAlarmThresholdC
        {
            get => _gpuHotspotAlarmThresholdC;
            set
            {
                var clamped = Math.Clamp(
                    value,
                    MinGpuHotspotAlarmCelsius,
                    MaxGpuHotspotAlarmCelsius);
                if (SetField(ref _gpuHotspotAlarmThresholdC, clamped))
                {
                    _gpuHotspotAlertState.UpdateSettings(_gpuHotspotAlarmEnabled, _gpuHotspotAlarmThresholdC);
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Returns the default overlay scale for a resolution like "3840x2160".
        /// Falls back to the built-in default (100% for every resolution — the scale is
        /// the real physical size; the 1440p=135% legacy default only applied when the
        /// overlay window still compensated for resolution) when the user has not
        /// overridden it.
        /// </summary>
        public double GetGamingOverlayScaleForResolution(string? resolution)
        {
            var key = NormalizeResolutionKey(resolution);
            if (key != null && _gamingOverlayResolutionScales.TryGetValue(key, out var saved))
            {
                return Math.Max(1.0, Math.Min(1.5, saved));
            }

            return GetBuiltInOverlayScaleDefault(key);
        }

        /// <summary>
        /// Stores a user-chosen default overlay scale for a resolution like "3840x2160".
        /// </summary>
        public void SetGamingOverlayScaleForResolution(string? resolution, double scale)
        {
            var key = NormalizeResolutionKey(resolution);
            if (key == null)
                return;

            var clamped = Math.Max(1.0, Math.Min(1.5, scale));
            _gamingOverlayResolutionScales[key] = clamped;
            SaveSettingsToConfig();
        }

        /// <summary>
        /// Removes the user override for a resolution, falling back to the built-in default.
        /// </summary>
        public void RemoveGamingOverlayScaleForResolution(string? resolution)
        {
            var key = NormalizeResolutionKey(resolution);
            if (key == null)
                return;

            if (_gamingOverlayResolutionScales.Remove(key))
            {
                SaveSettingsToConfig();
            }
        }

        /// <summary>
        /// Copies of the per-resolution scales for settings UI display.
        /// </summary>
        public IReadOnlyDictionary<string, double> GamingOverlayResolutionScalesSnapshot =>
            new Dictionary<string, double>(_gamingOverlayResolutionScales);

        private static string? NormalizeResolutionKey(string? resolution)
        {
            var parsed = DisplayResolutionService.ParseResolution(resolution);
            return parsed.HasValue ? $"{parsed.Value.Width}x{parsed.Value.Height}" : null;
        }

        private static double GetBuiltInOverlayScaleDefault(string? key)
        {
            // The overlay scale is the REAL physical size: 100% is the design size
            // (720x44) on every resolution. There is no resolution compensation in
            // the overlay window anymore, so every resolution gets the same default
            // (100%). Users can override per resolution via the settings page or the
            // overlay scale slider.
            _ = key;
            return 1.0;
        }
    }
}
