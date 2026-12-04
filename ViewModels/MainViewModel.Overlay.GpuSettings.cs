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
        /// Launcher behavior while a game is running: 0=None, 1=AutoHide, 2=MinimizeToTaskbar.
        /// Persisted in config.
        /// </summary>
        public int GameLauncherAutoBehavior
        {
            get => _gameLauncherAutoBehavior;
            set
            {
                var clamped = Math.Max(0, Math.Min(2, value));
                if (SetField(ref _gameLauncherAutoBehavior, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Automatically show the gaming overlay when a game starts (positioned at the
        /// chosen "Default position"). Persisted in config.
        /// </summary>
        public bool AutoShowGamingOverlayOnGameStart
        {
            get => _autoShowGamingOverlayOnGameStart;
            set
            {
                if (SetField(ref _autoShowGamingOverlayOnGameStart, value))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Automatically close the gaming overlay when the game exits. Persisted in config.
        /// </summary>
        public bool AutoCloseGamingOverlayOnGameEnd
        {
            get => _autoCloseGamingOverlayOnGameEnd;
            set
            {
                if (SetField(ref _autoCloseGamingOverlayOnGameEnd, value))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Restore the main launcher (if it was hidden/minimized for a game) when the
        /// gaming overlay is closed — manually or automatically. Persisted in config.
        /// </summary>
        public bool RestoreLauncherAfterOverlayClosed
        {
            get => _restoreLauncherAfterOverlayClosed;
            set
            {
                if (SetField(ref _restoreLauncherAfterOverlayClosed, value))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Opt-in: lower the NVIDIA power limit (and optionally the temperature
        /// limit) while a game session is running but the game window is not in
        /// the foreground. The elevated monitor agent applies and restores it.
        /// Persisted in config.
        /// </summary>
        public bool GpuPowerSavingEnabled
        {
            get => _gpuPowerSavingEnabled;
            set
            {
                if (SetField(ref _gpuPowerSavingEnabled, value))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Power limit percentage (of the card's default) used while the game is
        /// in the background. Clamped to the range the NVML controller supports.
        /// </summary>
        public int GpuPowerSavingPowerLimitPercent
        {
            get => _gpuPowerSavingPowerLimitPercent;
            set
            {
                var clamped = Math.Clamp(
                    value,
                    NvmlGpuLimitController.MinPowerLimitPercent,
                    NvmlGpuLimitController.MaxPowerLimitPercent);
                if (SetField(ref _gpuPowerSavingPowerLimitPercent, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Apply the temperature limit together with the power limit. The value
        /// maps to the same driver knob MSI Afterburner calls "Temp Limit".
        /// </summary>
        public bool GpuPowerSavingTempLimitEnabled
        {
            get => _gpuPowerSavingTempLimitEnabled;
            set
            {
                if (SetField(ref _gpuPowerSavingTempLimitEnabled, value))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Temperature limit in degrees Celsius used while the game is in the
        /// background. Only ever applied when it is lower than the current value.
        /// </summary>
        public int GpuPowerSavingTempLimitCelsius
        {
            get => _gpuPowerSavingTempLimitCelsius;
            set
            {
                var clamped = Math.Clamp(
                    value,
                    NvmlGpuLimitController.MinTempLimitCelsius,
                    NvmlGpuLimitController.MaxTempLimitCelsius);
                if (SetField(ref _gpuPowerSavingTempLimitCelsius, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Direct SM clock cap while the game is in the background, as a
        /// percentage of the card's maximum clock. Applied immediately when the
        /// low-power profile activates; the temperature governor may step further
        /// down, but never above this percentage.
        /// </summary>
        public int GpuPowerSavingClockLimitPercent
        {
            get => _gpuPowerSavingClockLimitPercent;
            set
            {
                var clamped = Math.Clamp(
                    value,
                    NvmlGpuLimitController.MinClockLimitPercent,
                    NvmlGpuLimitController.MaxClockLimitPercent);
                if (SetField(ref _gpuPowerSavingClockLimitPercent, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Opt-in "GPU undervolt" effect while the game window has focus: the elevated
        /// agent locks the GPU clock at the highest value that keeps the card at or
        /// below the temperature target. On Turing the core voltage follows the clock
        /// (V/F curve), so the lower clock also means a lower voltage — the same
        /// thermal win as an undervolt, without touching the voltage directly.
        /// </summary>
        public bool GpuUndervoltEnabled
        {
            get => _gpuUndervoltEnabled;
            set
            {
                if (SetField(ref _gpuUndervoltEnabled, value))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>Afterburner profile used while a game session is running (0 = none).</summary>
        /// <summary>
        /// Forces the two profile ComboBoxes to re-evaluate their SelectedValue.
        /// WPF binds SelectedValue before the asynchronous profile list exists and
        /// does not select again when the items arrive.
        /// </summary>
        public void NotifyGpuUndervoltProfileSelections()
        {
            OnPropertyChanged(nameof(GpuUndervoltGameProfile));
            OnPropertyChanged(nameof(GpuUndervoltIdleProfile));
        }

        public int GpuUndervoltGameProfile
        {
            get => _gpuUndervoltGameProfile;
            set
            {
                var clamped = Math.Clamp(value, 0, 9);
                if (SetField(ref _gpuUndervoltGameProfile, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Afterburner profile applied when no game is running. 0 keeps whatever
        /// profile is active, so the user can leave their own desktop profile alone.
        /// </summary>
        public int GpuUndervoltIdleProfile
        {
            get => _gpuUndervoltIdleProfile;
            set
            {
                var clamped = Math.Clamp(value, 0, 9);
                if (SetField(ref _gpuUndervoltIdleProfile, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Clock ceiling of the generated undervolt curve. The elevated agent locks the
        /// SM clock to this value while the game has focus, so the card cannot boost
        /// above the clock the user selected (0 = no in-game ceiling).
        /// </summary>
        public int GpuUndervoltTargetClockMhz
        {
            get => _gpuUndervoltTargetClockMhz;
            set
            {
                var clamped = value <= 0 ? 0 : Math.Clamp(value, 300, 2100);
                if (SetField(ref _gpuUndervoltTargetClockMhz, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Voltage (mV) where the flattened part of the generated curve starts.
        /// 0 keeps the stock voltage; the UI limits user choices to 825-1050 mV.
        /// </summary>
        public int GpuUndervoltTargetVoltageMv
        {
            get => _gpuUndervoltTargetVoltageMv;
            set
            {
                var clamped = value <= 0 ? 0 : Math.Clamp(value, 825, 1050);
                if (SetField(ref _gpuUndervoltTargetVoltageMv, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Afterburner power limit (percent) written when the curve is saved to a
        /// profile. 70-100 % keeps it within the card's supported range.
        /// </summary>
        public int GpuUndervoltTargetPowerLimitPercent
        {
            get => _gpuUndervoltTargetPowerLimitPercent;
            set
            {
                var clamped = Math.Clamp(value, 70, 100);
                if (SetField(ref _gpuUndervoltTargetPowerLimitPercent, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Extra core clock offset (MHz) stored in the generated Afterburner profile.
        /// 0 keeps the stock curve; the range is deliberately conservative.
        /// </summary>
        public int GpuUndervoltCoreOffsetMhz
        {
            get => _gpuUndervoltCoreOffsetMhz;
            set
            {
                var clamped = Math.Clamp(
                    value,
                    MinGpuUndervoltCoreOffsetMhz,
                    MaxGpuUndervoltCoreOffsetMhz);
                if (SetField(ref _gpuUndervoltCoreOffsetMhz, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Extra memory clock offset (MHz) stored in the generated Afterburner profile.
        /// 0 keeps the stock memory clock; the range is deliberately conservative.
        /// </summary>
        public int GpuUndervoltMemoryOffsetMhz
        {
            get => _gpuUndervoltMemoryOffsetMhz;
            set
            {
                var clamped = Math.Clamp(
                    value,
                    MinGpuUndervoltMemoryOffsetMhz,
                    MaxGpuUndervoltMemoryOffsetMhz);
                if (SetField(ref _gpuUndervoltMemoryOffsetMhz, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }
    }
}
