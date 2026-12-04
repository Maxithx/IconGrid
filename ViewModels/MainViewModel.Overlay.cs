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
        /// Standard corner/edge placement for the gaming overlay, chosen by the user
        /// ("TopLeft".."BottomRight", or "Custom"). The overlay window snaps to this
        /// preset whenever it opens or the display resolution changes — but the user
        /// can still drag the overlay anywhere afterwards (Custom stores that position).
        /// </summary>
        public string GamingOverlayPositionPreset
        {
            get => _gamingOverlayPositionPreset;
            set
            {
                var clamped = string.IsNullOrWhiteSpace(value) ? "TopRight" : value;
                if (SetField(ref _gamingOverlayPositionPreset, clamped))
                {
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Shows the clock block in the gaming overlay. Persisted in config.
        /// </summary>
        public bool GamingOverlayShowClock
        {
            get => _gamingOverlayShowClock;
            set
            {
                if (SetField(ref _gamingOverlayShowClock, value, nameof(GamingOverlayShowClock)))
                {
                    OnPropertyChanged(nameof(GamingOverlayDividerClockNetworkVisible));
                    OnPropertyChanged(nameof(GamingOverlayLayoutBlocks));
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Shows the ping dot + network status block in the gaming overlay. Persisted in config.
        /// </summary>
        public bool GamingOverlayShowNetwork
        {
            get => _gamingOverlayShowNetwork;
            set
            {
                if (SetField(ref _gamingOverlayShowNetwork, value, nameof(GamingOverlayShowNetwork)))
                {
                    OnPropertyChanged(nameof(GamingOverlayDividerClockNetworkVisible));
                    OnPropertyChanged(nameof(GamingOverlayDividerNetworkCpuVisible));
                    OnPropertyChanged(nameof(GamingOverlayLayoutBlocks));
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Shows the CPU block (temperature + usage bar) in the gaming overlay. Persisted in config.
        /// </summary>
        public bool GamingOverlayShowCpu
        {
            get => _gamingOverlayShowCpu;
            set
            {
                if (SetField(ref _gamingOverlayShowCpu, value, nameof(GamingOverlayShowCpu)))
                {
                    OnPropertyChanged(nameof(GamingOverlayDividerNetworkCpuVisible));
                    OnPropertyChanged(nameof(GamingOverlayDividerCpuGpuVisible));
                    OnPropertyChanged(nameof(GamingOverlayLayoutBlocks));
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Shows the GPU block (temperature + usage bar) in the gaming overlay. Persisted in config.
        /// </summary>
        public bool GamingOverlayShowGpu
        {
            get => _gamingOverlayShowGpu;
            set
            {
                if (SetField(ref _gamingOverlayShowGpu, value, nameof(GamingOverlayShowGpu)))
                {
                    OnPropertyChanged(nameof(GamingOverlayGpuClockVisible));
                    OnPropertyChanged(nameof(GamingOverlayDividerCpuGpuVisible));
                    OnPropertyChanged(nameof(GamingOverlayDividerGpuFpsVisible));
                    OnPropertyChanged(nameof(GamingOverlayLayoutBlocks));
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Shows the FPS block in the gaming overlay. Persisted in config.
        /// </summary>
        public bool GamingOverlayShowFps
        {
            get => _gamingOverlayShowFps;
            set
            {
                if (SetField(ref _gamingOverlayShowFps, value, nameof(GamingOverlayShowFps)))
                {
                    OnPropertyChanged(nameof(GamingOverlayFrameTimeVisible));
                    OnPropertyChanged(nameof(GamingOverlayDividerGpuFpsVisible));
                    OnPropertyChanged(nameof(GamingOverlayLayoutBlocks));
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Shows the GPU core clock (MHz/GHz) next to the GPU temperature block.
        /// Persisted in config. Only rendered while the GPU block itself is visible.
        /// </summary>
        public bool GamingOverlayShowGpuClock
        {
            get => _gamingOverlayShowGpuClock;
            set
            {
                if (SetField(ref _gamingOverlayShowGpuClock, value, nameof(GamingOverlayShowGpuClock)))
                {
                    OnPropertyChanged(nameof(GamingOverlayGpuClockVisible));
                    OnPropertyChanged(nameof(GamingOverlayLayoutBlocks));
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>
        /// Shows the frame time (1000 / FPS, in ms) next to the FPS value.
        /// Persisted in config. Only rendered while the FPS block itself is visible.
        /// </summary>
        public bool GamingOverlayShowFrameTime
        {
            get => _gamingOverlayShowFrameTime;
            set
            {
                if (SetField(ref _gamingOverlayShowFrameTime, value, nameof(GamingOverlayShowFrameTime)))
                {
                    OnPropertyChanged(nameof(GamingOverlayFrameTimeVisible));
                    OnPropertyChanged(nameof(GamingOverlayLayoutBlocks));
                    SaveSettingsToConfig();
                }
            }
        }

        /// <summary>GPU clock is part of the GPU block, so the block must be visible too.</summary>
        public bool GamingOverlayGpuClockVisible => _gamingOverlayShowGpu && _gamingOverlayShowGpuClock;

        /// <summary>Frame time is part of the FPS block, so the block must be visible too.</summary>
        public bool GamingOverlayFrameTimeVisible => _gamingOverlayShowFps && _gamingOverlayShowFrameTime;

        // Dividers are only shown BETWEEN two visible blocks, so hiding a block never leaves
        // a dangling "|" at the start/end of the overlay row.
        public bool GamingOverlayDividerClockNetworkVisible => _gamingOverlayShowClock && _gamingOverlayShowNetwork;

        public bool GamingOverlayDividerNetworkCpuVisible => _gamingOverlayShowNetwork && _gamingOverlayShowCpu;

        public bool GamingOverlayDividerCpuGpuVisible => _gamingOverlayShowCpu && _gamingOverlayShowGpu;

        public bool GamingOverlayDividerGpuFpsVisible => _gamingOverlayShowGpu && _gamingOverlayShowFps;

        /// <summary>
        /// Active gaming overlay skin (colours + fonts only — never layout). Bindings inside
        /// GamingOverlayBar read straight from this instance, so editing it updates the overlay and
        /// the settings preview live.
        /// </summary>
        public GamingOverlaySkin GamingOverlaySkin => _gamingOverlaySkin;

        /// <summary>
        /// Applies another skin (preset or imported) onto the active instance and persists it.
        /// Copying into the existing instance keeps all nested bindings alive.
        /// </summary>
        public void ApplyGamingOverlaySkin(GamingOverlaySkin skin, bool save)
        {
            if (skin == null)
            {
                return;
            }

            _gamingOverlaySkin.CopyFrom(skin);

            if (save)
            {
                SaveSettingsToConfig();
            }

            OnPropertyChanged(nameof(GamingOverlaySkin));
        }

        /// <summary>
        /// Persists the current skin after an edit in the Skin Studio page.
        /// </summary>
        public void SaveGamingOverlaySkin() => SaveSettingsToConfig();

    }
}
