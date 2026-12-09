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
                NotifyBlueprintReplaced();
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

        /// <summary>Name of the group the last AI import was written into (for the status line).</summary>
        public string LastAiSnippetGroupName { get; private set; } = string.Empty;

        /// <summary>
        /// Id of the group the last AI import was written into. The Skin Studio selects that
        /// folder row (and scrolls it into view) so a new group is actually visible after import.
        /// </summary>
        public string LastAiSnippetGroupId { get; private set; } = string.Empty;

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
                // Parse first so a syntax error is reported instead of silently falling back.
                Newtonsoft.Json.Linq.JObject.Parse(json);
            }
            catch
            {
                return false;
            }

            // FromJson runs the blueprint migrations (chrome buttons, layer groups, FPS divider),
            // so an imported document always ends up with the same guarantees as a saved one.
            parsed = OverlaySkinBlueprint.FromJson(json);

            if (parsed.Layout == null || parsed.Layout.Count == 0)
            {
                return false;
            }

            // Push an undo snapshot first: an import replaces every module at once, so a hand-written
            // or AI-generated document must be revertible like any other layout change.
            PushUndoSnapshot();
            _gamingOverlayBlueprint = parsed;
            NotifyBlueprintReplaced();
            return true;
        }

        /// <summary>
        /// Restores the shipped "Night Ops" classic overlay: the standard group gets the classic
        /// modules and palette back and becomes the live bar again. Groups the user built (imported
        /// snippets, test designs) are kept, so a reset never throws away anyone's work.
        /// </summary>
        public void ResetGamingOverlayBlueprint()
        {
            var classic = OverlayBlueprintDefaults.CreateClassic();

            // "Reset to classic" must restore the shipped palette as well: without this the bar
            // kept whatever colours the previous design left behind (the standard group had no
            // palette of its own, so it inherited the leftover one).
            var classicSkin = GamingOverlaySkin.CreateDefault();
            _gamingOverlaySkin.CopyFrom(classicSkin);
            OnPropertyChanged(nameof(GamingOverlaySkin));

            var groups = _gamingOverlayBlueprint.Groups;
            var systemGroup = groups.FirstOrDefault(candidate => candidate.IsSystem);

            if (systemGroup == null)
            {
                // No shipped group left (older or hand-edited config): take the factory document.
                _gamingOverlayBlueprint = classic;
                systemGroup = classic.Groups.FirstOrDefault(candidate => candidate.IsSystem);
            }
            else
            {
                var systemId = systemGroup.Id;

                // Modules of every other group stay exactly as they are; only the shipped row is rebuilt.
                var otherGroups = _gamingOverlayBlueprint.Layout
                    .Where(block => !string.Equals(GroupOf(block, groups), systemId, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var classicBlocks = classic.Layout;
                foreach (var block in classicBlocks)
                {
                    block.Props ??= new Dictionary<string, string>();
                    block.Props["group"] = systemId;
                }

                _gamingOverlayBlueprint.Layout = otherGroups.Concat(classicBlocks).ToList();

                // The shipped group itself: classic name, horizontal row, no fixed size, classic palette.
                systemGroup.Name = OverlayLayerGroup.DefaultName;
                systemGroup.Orientation = OverlayLayerGroup.HorizontalOrientation;
                systemGroup.Width = 0;
                systemGroup.Height = 0;
                systemGroup.SkinJson = classicSkin.ToJson();

                // The document-level design (painted background stack and colours) is part of "classic".
                _gamingOverlayBlueprint.Theme = classic.Theme;
                _gamingOverlayBlueprint.Layers = classic.Layers;
            }

            if (systemGroup != null)
            {
                // The classic bar plays again, and the canvas goes back to it.
                _gamingOverlayBlueprint.ActiveGroupId = systemGroup.Id;
                SetSkinStudioCanvasGroup(systemGroup.Id);
            }

            NotifyBlueprintReplaced();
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

        /// <summary>
        /// Everything that depends on the active blueprint. Replacing the blueprint instance
        /// without raising all of these left the layer panel, the group list and the pinned
        /// chrome buttons showing the previous skin - only three properties used to be raised.
        /// </summary>
        private void NotifyBlueprintReplaced()
        {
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
            RaiseCanvasGroupChanged();
            SaveSettingsToConfig();
        }

        private const string AiSnippetInstructions =
            "ICONGRID OVERLAY SKIN - editing guide. This document has three parts. " +
            "'Blueprint' is the bar you are editing (one layer group): Layout[] is its module row " +
            "(array order = left to right), " +
            "Chrome[] holds the pinned background/settings/close items, Groups[] are layer-panel folders " +
            "(Groups[0] is the protected standard group), Theme carries the palette and font, and Layers[] " +
            "is the painted background stack (types: solid, gradient, camo, pattern, image, scanlines - " +
            "'Source' may name an image file). " +
            "'Skin' holds the global look the bar renders from: BarColor, PopupColor, TextColor, AccentColor " +
            "(FPS), CpuColor, GpuColor, FontFamily, CornerRadius, Opacity, PatternKind and the pattern colours. " +
            "'_standardOverlay' is the shipped overlay for reference - do not copy it back verbatim. " +
            "You may freely change colours (#RRGGBB), fonts, sizes, opacities, order and the 'Props' of each " +
            "module. Common Props: meter = bar|ring|segments|text, meterColor, meterWidth, meterHeight, " +
            "showPercent, showTemp, label, highlight, hidden, color. Do not invent new block types or ids. " +
            "An import adds the Blueprint as a NEW group and leaves the standard overlay untouched; " +
            "the Skin palette is shared by every group, so colour edits there are informational only. " +
            "Answer with valid JSON in exactly the same shape (Blueprint and Skin), without comments.";

        /// <summary>
        /// The complete skin - the global look (Skin), every layer, module, group and the theme
        /// colours (Blueprint) plus the shipped overlay as a reference (_standardOverlay) and a
        /// short editing guide - as one JSON document meant to be handed to an AI together with a
        /// design request and pasted back. Unknown keys are ignored on import, so the text can
        /// round-trip unchanged.
        /// </summary>
        public string BuildGamingOverlayAiSnippet()
        {
            // Export the group the user is working on (the one selected in the layer panel), not
            // the whole blueprint with the active group's palette - otherwise selecting the
            // Wraeclast bar and pressing "load current" handed back the standard overlay's look.
            var groups = _gamingOverlayBlueprint.Groups;
            var group = CanvasGroup ?? ActiveGroup ?? (groups.Count > 0 ? groups[0] : null);
            var skin = group != null ? ResolveGroupSkin(group) : _gamingOverlaySkin;

            var blueprintJson = Newtonsoft.Json.Linq.JObject.Parse(_gamingOverlayBlueprint.ToJson());

            if (group != null)
            {
                var groupBlocks = _gamingOverlayBlueprint.Layout
                    .Where(block => string.Equals(GroupOf(block, groups), group.Id, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                blueprintJson["Name"] = group.Name;
                blueprintJson["Layout"] = Newtonsoft.Json.Linq.JArray.FromObject(groupBlocks);
                blueprintJson["Groups"] = Newtonsoft.Json.Linq.JArray.FromObject(new[] { group });
                blueprintJson["ActiveGroupId"] = group.Id;
            }

            var root = new Newtonsoft.Json.Linq.JObject
            {
                // The design comes first and the shipped overlay last, so opening the editor at the
                // top shows the palette and modules you are working on (not the reference).
                new Newtonsoft.Json.Linq.JProperty("_aiInstructions", AiSnippetInstructions),
                new Newtonsoft.Json.Linq.JProperty("Blueprint", blueprintJson),
                new Newtonsoft.Json.Linq.JProperty("Skin", Newtonsoft.Json.Linq.JObject.Parse(skin.ToJson())),
                new Newtonsoft.Json.Linq.JProperty("_standardOverlay", Newtonsoft.Json.Linq.JObject.Parse(OverlayBlueprintDefaults.CreateClassic().ToJson())),
            };

            return root.ToString(Newtonsoft.Json.Formatting.Indented);
        }

        /// <summary>
        /// Applies a document produced by <see cref="BuildGamingOverlayAiSnippet"/>: the
        /// 'Blueprint' part replaces every layer, and an optional 'Skin' part updates the global
        /// colours and font. A plain blueprint (older documents, or a hand-written one) is still
        /// accepted. Pushes an undo snapshot first, so a bad import can be reverted with
        /// <see cref="UndoGamingOverlayLayout"/>.
        /// </summary>
        public bool TryApplyGamingOverlayAiSnippet(string? json, out string error)
        {
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = SkinStudioAiSnippetEmptyText;
                return false;
            }

            Newtonsoft.Json.Linq.JObject root;
            try
            {
                root = Newtonsoft.Json.Linq.JObject.Parse(json);
            }
            catch (Exception ex)
            {
                error = string.Format(SkinStudioAiSnippetInvalidFormat, ex.Message);
                return false;
            }

            // New format wraps the skin parts in named properties; older snippets are the
            // blueprint itself, so fall back to the root object.
            var blueprintToken = root["Blueprint"] ?? root;

            OverlaySkinBlueprint parsed;
            try
            {
                // FromJson applies the same migrations as a saved blueprint (chrome, groups, divider).
                parsed = OverlaySkinBlueprint.FromJson(blueprintToken.ToString());
            }
            catch (Exception ex)
            {
                error = string.Format(SkinStudioAiSnippetInvalidFormat, ex.Message);
                return false;
            }

            if (parsed.Layout == null || parsed.Layout.Count == 0)
            {
                error = SkinStudioAiSnippetNoModulesText;
                return false;
            }

            // Parse the skin BEFORE touching the blueprint: a broken Skin section must not leave
            // a half-applied import behind.
            GamingOverlaySkin? importedSkin = null;
            if (root["Skin"] is Newtonsoft.Json.Linq.JObject skinObject)
            {
                try
                {
                    importedSkin = GamingOverlaySkin.FromJson(skinObject.ToString());
                }
                catch (Exception ex)
                {
                    error = string.Format(SkinStudioAiSnippetInvalidFormat, ex.Message);
                    return false;
                }
            }

            PushUndoSnapshot();

            // The shipped overlay must stay intact, so an import is materialised as its OWN group
            // (a second bar) instead of restyling the standard one. Re-importing a document with
            // the same name updates that group instead of stacking another copy on the canvas.
            var current = _gamingOverlayBlueprint;
            var groups = new List<OverlayLayerGroup>(current.Groups);
            var groupName = string.IsNullOrWhiteSpace(parsed.Name)
                ? SkinStudioAiSnippetGroupFallbackName
                : parsed.Name.Trim();

            var target = groups.FirstOrDefault(candidate =>
                !candidate.IsSystem &&
                string.Equals(candidate.Name, groupName, StringComparison.OrdinalIgnoreCase));

            if (target == null)
            {
                // Place the new bar below every existing bar (bar heights are auto, so use a
                // fixed gap that is visible even for a tall vertical bar).
                var lowest = 0.0;
                foreach (var existingGroup in groups)
                {
                    var bottom = existingGroup.Y + Math.Max(0, existingGroup.Height);
                    if (bottom > lowest)
                    {
                        lowest = bottom;
                    }
                }

                target = new OverlayLayerGroup
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Name = groupName,
                    Y = groups.Count == 0 ? 0 : lowest + 90
                };
                groups.Add(target);
            }

            // Modules already belonging to this group are replaced; every other group (including
            // the protected standard one) keeps exactly the modules it has.
            // The shipped group is untouchable: its modules are always kept, whatever their group
            // property says, and only modules of the target group are replaced.
            var systemGroup = groups.FirstOrDefault(candidate => candidate.IsSystem);
            var systemGroupId = systemGroup?.Id ?? string.Empty;

            var kept = new List<OverlayBlock>();
            foreach (var block in current.Layout)
            {
                var blockGroup = GroupOf(block, groups);
                var belongsToSystem = systemGroupId.Length > 0 && string.Equals(blockGroup, systemGroupId, StringComparison.OrdinalIgnoreCase);
                var belongsToTarget = string.Equals(blockGroup, target.Id, StringComparison.OrdinalIgnoreCase);

                if (belongsToSystem || !belongsToTarget)
                {
                    kept.Add(block);
                }
            }

            foreach (var block in parsed.Layout)
            {
                block.Props ??= new Dictionary<string, string>();
                block.Props["group"] = target.Id;
                kept.Add(block);
            }

            current.Groups = groups;
            current.Layout = kept;
            current.Theme = parsed.Theme;
            current.Layers = parsed.Layers;
            current.Name = parsed.Name;
            current.SkinId = parsed.SkinId;

            // An import only adds a design: it must never take over the live overlay. The bar that
            // plays in game stays what the user activated (the classic one by default); the new
            // group is only selected on the canvas so the imported design is visible right away.
            // Activating it is an explicit File menu action.
            SetSkinStudioCanvasGroup(target.Id);
            LastAiSnippetGroupName = target.Name;
            LastAiSnippetGroupId = target.Id;
            // The document's palette belongs to the group it was imported into, so the standard
            // overlay keeps its own look and switching bars swaps the whole style.
            if (importedSkin != null)
            {
                target.SkinJson = importedSkin.ToJson();
            }

            ApplyActiveGroupSkin();

            // The palette (GamingOverlaySkin) is global: it paints every group, so applying the
            // document's Skin would restyle the standard overlay as well. It is deliberately left
            // alone here - an import only adds the module design as its own group.
            error = string.Empty;

            NotifyBlueprintReplaced();
            return true;
        }

        /// <summary>
        /// The overlay as a portable file document: the shared palette (Skin) plus the complete
        /// blueprint (every group, module, layer and the theme). Written by the Skin Studio File
        /// menu and read back through the same import path the AI snippet uses.
        /// </summary>
        public string BuildGamingOverlayFileDocument()
        {
            var root = new Newtonsoft.Json.Linq.JObject
            {
                new Newtonsoft.Json.Linq.JProperty("Format", "IconGridOverlaySkin"),
                new Newtonsoft.Json.Linq.JProperty("Version", 1),
                new Newtonsoft.Json.Linq.JProperty("Skin", Newtonsoft.Json.Linq.JObject.Parse(_gamingOverlaySkin.ToJson())),
                new Newtonsoft.Json.Linq.JProperty("Blueprint", Newtonsoft.Json.Linq.JObject.Parse(_gamingOverlayBlueprint.ToJson())),
            };

            return root.ToString(Newtonsoft.Json.Formatting.Indented);
        }
    }
}
