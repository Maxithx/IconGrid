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
        /// Data-driven overlay blueprint: paint layers + the modular block layout. The overlay row
        /// renders from this list, so blocks can be reordered/added without touching XAML.
        /// </summary>
        public OverlaySkinBlueprint GamingOverlayBlueprint => _gamingOverlayBlueprint;

        /// <summary>Stable pseudo blocks for the layer-panel group rows (keyed by group id).</summary>
        private readonly Dictionary<string, OverlayBlock> _groupHeaders = new(StringComparer.Ordinal);

        // ---------- Undo for the layer panel ----------

        private const int MaxUndoSnapshots = 40;
        private readonly List<string> _undoSnapshots = new();
        private bool _isRestoringUndo;

        /// <summary>True when there is at least one layer-panel change to undo.</summary>
        public bool CanUndoGamingOverlayLayout => _undoSnapshots.Count > 0;

        /// <summary>Stores the current blueprint JSON before a change, so it can be undone.</summary>
        private void PushUndoSnapshot()
        {
            if (_isRestoringUndo)
            {
                return;
            }

            _undoSnapshots.Add(_gamingOverlayBlueprint.ToJson());
            if (_undoSnapshots.Count > MaxUndoSnapshots)
            {
                _undoSnapshots.RemoveAt(0);
            }

            OnPropertyChanged(nameof(CanUndoGamingOverlayLayout));
        }

        /// <summary>Reverts the last layer-panel change (add/move/delete/group/eye/...).</summary>
        public bool UndoGamingOverlayLayout()
        {
            if (_undoSnapshots.Count == 0)
            {
                return false;
            }

            var json = _undoSnapshots[^1];
            _undoSnapshots.RemoveAt(_undoSnapshots.Count - 1);

            _isRestoringUndo = true;
            try
            {
                _gamingOverlayBlueprint = OverlaySkinBlueprint.FromJson(json);

                OnPropertyChanged(nameof(GamingOverlayBlueprint));
                OnPropertyChanged(nameof(GamingOverlayBlueprintJson));
                OnPropertyChanged(nameof(GamingOverlayLayoutBlocks));
                OnPropertyChanged(nameof(GamingOverlayLayerItems));
                OnPropertyChanged(nameof(GamingOverlayGroups));
                OnPropertyChanged(nameof(GamingOverlaySettingsButton));
                OnPropertyChanged(nameof(GamingOverlayCloseButton));
                OnPropertyChanged(nameof(GamingOverlayBackgroundLayer));
                OnPropertyChanged(nameof(GamingOverlayHasCombinedGauges));
                OnPropertyChanged(nameof(GamingOverlayHasMergeableGauges));
                OnPropertyChanged(nameof(SkinStudioGaugeLayoutActionText));
                SaveSettingsToConfig();
            }
            finally
            {
                _isRestoringUndo = false;
            }

            OnPropertyChanged(nameof(CanUndoGamingOverlayLayout));
            return true;
        }

        /// <summary>JSON of the active blueprint (used by the Skin Studio editor).</summary>
        public string GamingOverlayBlueprintJson => _gamingOverlayBlueprint.ToJson();

        /// <summary>
        /// Replaces the active blueprint. Returns false when the JSON cannot be parsed, so the
        /// editor can show a validation message instead of silently resetting the overlay.
        /// </summary>
        public bool ApplyGamingOverlayBlueprintJson(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            OverlaySkinBlueprint parsed;
            try
            {
                parsed = Newtonsoft.Json.JsonConvert.DeserializeObject<OverlaySkinBlueprint>(json) ?? new OverlaySkinBlueprint();
            }
            catch
            {
                return false;
            }

            if (parsed.Layout == null || parsed.Layout.Count == 0)
            {
                return false;
            }

            _gamingOverlayBlueprint = parsed;
            OnPropertyChanged(nameof(GamingOverlayBlueprint));
            OnPropertyChanged(nameof(GamingOverlayBlueprintJson));
            OnPropertyChanged(nameof(GamingOverlayLayoutBlocks));
            SaveSettingsToConfig();
            return true;
        }

        /// <summary>Restores the built-in classic blueprint (module order of the standard UI).</summary>
        public void ResetGamingOverlayBlueprint()
        {
            _gamingOverlayBlueprint = OverlayBlueprintDefaults.CreateClassic();
            OnPropertyChanged(nameof(GamingOverlayBlueprint));
            OnPropertyChanged(nameof(GamingOverlayBlueprintJson));
            OnPropertyChanged(nameof(GamingOverlayLayoutBlocks));
            RaiseCanvasGroupChanged();
            SaveSettingsToConfig();
        }

        /// <summary>
        /// Explicit save from the Skin Studio File menu. Every edit already autosaves, so this
        /// simply flushes the blueprint to disk again — useful as a deliberate "I am done" action.
        /// </summary>
        public void SaveSkinStudioOverlay()
        {
            OnPropertyChanged(nameof(GamingOverlayBlueprintJson));
            SaveSettingsToConfig();
        }

        // ---------- Module builder operations (Skin Studio) ----------

        /// <summary>
        /// Feeds the overlay's FPS / frame-time slots with simulated values so the Skin Studio
        /// canvas looks alive on an idle PC. Purely a display switch — real telemetry keeps running.
        /// </summary>
        public bool GamingOverlaySimulateTelemetry
        {
            get => SystemMonitor.SimulateOverlayTelemetry;
            set
            {
                if (SystemMonitor.SimulateOverlayTelemetry == value)
                {
                    return;
                }

                SystemMonitor.SimulateOverlayTelemetry = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// Adds a module of the given type at the end of the row, inside <paramref name="groupId"/>.
        /// New layers are never placed in the protected standard group: an explicit request for it
        /// is redirected to the first custom group (a fresh one is created when the user has none).
        /// </summary>
        public OverlayBlock? AddGamingOverlayModule(string blockType, string? id = null, string? groupId = null)
        {
            if (string.IsNullOrWhiteSpace(blockType))
            {
                return null;
            }

            var props = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(id))
            {
                props["id"] = id;
            }

            // Sensible defaults so a freshly added module renders meaningfully.
            switch (blockType)
            {
                case "ping":
                    props["label"] = "Net";
                    props["showDot"] = "true";
                    break;
                case "gauge":
                    props["label"] = string.Equals(id, "gpu", StringComparison.OrdinalIgnoreCase) ? "GPU" : "CPU";
                    props["hasGrid"] = "true";
                    break;
                case "usage":
                    props["id"] = string.Equals(id, "gpu", StringComparison.OrdinalIgnoreCase) ? "gpu" : "cpu";
                    props["label"] = string.Equals(id, "gpu", StringComparison.OrdinalIgnoreCase) ? "GPU" : "CPU";
                    break;
                case "temp":
                    props["id"] = string.Equals(id, "gpu", StringComparison.OrdinalIgnoreCase) ? "gpu" : "cpu";
                    props["label"] = string.Equals(id, "gpu", StringComparison.OrdinalIgnoreCase) ? "GPU" : "CPU";
                    break;
                case "stat" when string.Equals(id, "frameTime", StringComparison.OrdinalIgnoreCase):
                    props["data"] = "frameTime";
                    props["label"] = "FT";
                    break;
                case "stat" when string.Equals(id, "fps", StringComparison.OrdinalIgnoreCase):
                    props["data"] = "fps";
                    props["label"] = "FPS";
                    props["highlight"] = "true";
                    break;
                case "stat":
                    props["data"] = "gpuClock";
                    break;
            }

            props["group"] = ResolveNewModuleGroup(groupId).Id;

            var added = new OverlayBlock { Block = blockType, Props = props };
            CommitBlueprintLayout(blocks => blocks.Add(added));
            return added;
        }

        /// <summary>
        /// Target group for a newly added layer: the requested group unless it is the protected
        /// standard group, otherwise the first custom group, and a brand new one when the user has
        /// no group of their own yet (the standard group stays exactly as shipped).
        /// </summary>
        private OverlayLayerGroup ResolveNewModuleGroup(string? groupId)
        {
            var groups = _gamingOverlayBlueprint.Groups;
            var requested = string.IsNullOrWhiteSpace(groupId)
                ? null
                : groups.FirstOrDefault(group =>
                    string.Equals(group.Id, groupId, StringComparison.OrdinalIgnoreCase));

            if (requested is { IsSystem: false })
            {
                return requested;
            }

            var custom = groups.FirstOrDefault(group => !group.IsSystem);
            return custom ?? AddGamingOverlayGroup();
        }

        public void RemoveGamingOverlayModule(OverlayBlock? block)
        {
            // The standard group is the base of every skin: its layers are never deleted.
            if (block == null || block.IsLocked || IsInSystemGroup(block))
            {
                return;
            }

            CommitBlueprintLayout(blocks => blocks.Remove(block));
        }

        /// <summary>True when a module or chrome block lives in the protected standard group.</summary>
        private bool IsInSystemGroup(OverlayBlock block)
        {
            if (block.IsGroupLayer)
            {
                return block.IsSystemGroup;
            }

            var groups = _gamingOverlayBlueprint.Groups;
            if (groups.Count == 0 || !groups[0].IsSystem)
            {
                return false;
            }

            return string.Equals(GroupOf(block, groups), groups[0].Id, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Moves a module one step left (delta -1) or right (delta +1).</summary>
        public void MoveGamingOverlayModule(OverlayBlock? block, int delta)
        {
            if (block == null || block.IsLocked || delta == 0)
            {
                return;
            }

            CommitBlueprintLayout(blocks =>
            {
                var index = blocks.IndexOf(block);
                var target = index + delta;
                if (index < 0 || target < 0 || target >= blocks.Count)
                {
                    return;
                }

                blocks.RemoveAt(index);
                blocks.Insert(target, block);
            });
        }

        /// <summary>Shows/hides a module without deleting it (props["hidden"]).</summary>
        public void ToggleGamingOverlayModuleHidden(OverlayBlock? block)
        {
            if (block == null)
            {
                return;
            }

            CommitBlueprintLayout(_ =>
            {
                block.Props ??= new Dictionary<string, string>();
                block.Props["hidden"] = block.IsVisible ? "true" : "false";
            });
        }

        /// <summary>
        /// Sets one property on a module (used by the canvas property panel). Empty values remove it.
        /// </summary>
        public void SetGamingOverlayModuleProperty(OverlayBlock? block, string key, string? value)
        {
            if (block == null || string.IsNullOrWhiteSpace(key))
            {
                return;
            }

            CommitBlueprintLayout(_ =>
            {
                block.Props ??= new Dictionary<string, string>();

                if (string.IsNullOrWhiteSpace(value))
                {
                    block.Props.Remove(key);
                }
                else
                {
                    block.Props[key] = value;
                }
            });
        }

    }
}
