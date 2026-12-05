using System;
using System.Collections.Generic;
using System.Windows;
using IconGrid.Helpers.Hardware;
using IconGrid.Helpers.Launcher;
using IconGrid.Helpers.Skin;
using IconGrid.Models;
using IconGrid.ViewModels.Launcher;

namespace IconGrid.ViewModels
{
    public partial class MainViewModel
    {
        /// <summary>Blueprint chrome block for the overlay settings (cog) button.</summary>
        public OverlayBlock? GamingOverlaySettingsButton =>
            _gamingOverlayBlueprint.Chrome.FirstOrDefault(block =>
                string.Equals(block.Block, "settings", StringComparison.OrdinalIgnoreCase));

        /// <summary>Blueprint chrome block for the overlay close button.</summary>
        public OverlayBlock? GamingOverlayCloseButton =>
            _gamingOverlayBlueprint.Chrome.FirstOrDefault(block =>
                string.Equals(block.Block, "close", StringComparison.OrdinalIgnoreCase));

        /// <summary>Blueprint chrome block for the overlay bar background (eye = hide the bar fill).</summary>
        public OverlayBlock? GamingOverlayBackgroundLayer =>
            _gamingOverlayBlueprint.Chrome.FirstOrDefault(block =>
                string.Equals(block.Block, "background", StringComparison.OrdinalIgnoreCase));

        /// <summary>Sets the opacity of one module (0..1, stored in props["opacity"]).</summary>
        public void SetGamingOverlayModuleOpacity(OverlayBlock? block, double opacity)
        {
            if (block == null)
            {
                return;
            }

            var clamped = Math.Max(0.0, Math.Min(1.0, opacity));
            SetGamingOverlayModuleProperty(block, "opacity", clamped.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Applies a code snippet to one module. A snippet is a JSON object of property patches
        /// (for example {"meter":"ring","showPercent":"true"}), so it can only write the same
        /// values as the properties panel — it never executes code. The text is kept on the block
        /// so the Skin Studio can show and reset it later.
        /// </summary>
        public bool TryApplyGamingOverlaySnippet(OverlayBlock? block, string? json, out string error)
        {
            error = string.Empty;

            if (block == null)
            {
                error = "no-module";
                return false;
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "empty";
                return false;
            }

            Newtonsoft.Json.Linq.JObject patch;
            try
            {
                patch = Newtonsoft.Json.Linq.JObject.Parse(json);
            }
            catch
            {
                error = "invalid";
                return false;
            }

            if (patch.Count == 0)
            {
                error = "empty";
                return false;
            }

            var applied = new Dictionary<string, string>();
            foreach (var property in patch.Properties())
            {
                var value = property.Value is Newtonsoft.Json.Linq.JValue scalar
                    ? scalar.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : property.Value.ToString(Newtonsoft.Json.Formatting.None);
                applied[property.Name] = value ?? string.Empty;
            }

            CommitBlueprintLayout(_ =>
            {
                block.Props ??= new Dictionary<string, string>();
                foreach (var pair in applied)
                {
                    if (string.IsNullOrWhiteSpace(pair.Value))
                    {
                        block.Props.Remove(pair.Key);
                    }
                    else
                    {
                        block.Props[pair.Key] = pair.Value;
                    }
                }

                block.Snippet = json.Trim();
            });

            return true;
        }

        /// <summary>
        /// Undoes the last snippet on a module by removing exactly the properties it had set
        /// (read back from the stored snippet text) and clearing the snippet itself.
        /// </summary>
        public void ResetGamingOverlaySnippet(OverlayBlock? block)
        {
            if (block == null)
            {
                return;
            }

            var keys = new List<string>();
            if (!string.IsNullOrWhiteSpace(block.Snippet))
            {
                try
                {
                    keys.AddRange(Newtonsoft.Json.Linq.JObject.Parse(block.Snippet).Properties().Select(p => p.Name));
                }
                catch
                {
                    // Unparsable stored snippet: just drop the text.
                }
            }

            CommitBlueprintLayout(_ =>
            {
                if (block.Props != null)
                {
                    foreach (var key in keys)
                    {
                        block.Props.Remove(key);
                    }
                }

                block.Snippet = null;
            });
        }

        /// <summary>
        /// Niveau B: gives one module its own XAML DataTemplate. The markup is validated before it
        /// is stored, so the overlay only ever sees a template that parsed successfully; everything
        /// else is rejected with an error key ("empty", "too-long", "blocked", "invalid").
        /// </summary>
        public bool TryApplyGamingOverlayTemplate(OverlayBlock? block, string? xaml, out string error)
        {
            error = string.Empty;

            if (block == null)
            {
                error = "no-module";
                return false;
            }

            if (!IconGrid.Helpers.Skin.OverlaySnippetTemplateFactory.TryBuild(xaml, out var template, out error) ||
                template == null)
            {
                return false;
            }

            var text = xaml!.Trim();
            CommitBlueprintLayout(_ => block.Template = text);
            return true;
        }

        /// <summary>Removes a module's custom template so the built-in one renders again.</summary>
        public void ResetGamingOverlayTemplate(OverlayBlock? block)
        {
            if (block == null || string.IsNullOrWhiteSpace(block.Template))
            {
                return;
            }

            CommitBlueprintLayout(_ => block.Template = null);
        }

        /// <summary>
        /// Splits every combined "gauge" module into a separate "usage" meter and a "temp" chip,
        /// so the layer list matches the module library (CPU usage / CPU temp as two layers).
        /// Returns the number of modules that were split.
        /// </summary>
        public int SplitGamingOverlayGaugeModules()
        {
            var split = 0;

            CommitBlueprintLayout(blocks =>
            {
                for (var i = 0; i < blocks.Count; i++)
                {
                    var block = blocks[i];
                    if (!string.Equals(block.Block, "gauge", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // The temperature module keeps the same identity (id/label/colour/hidden/
                    // opacity); the meter module keeps everything else and drops the temp toggle.
                    var tempProps = new Dictionary<string, string>(block.Props ?? new Dictionary<string, string>());

                    block.Block = "usage";
                    block.Props ??= new Dictionary<string, string>();
                    block.Props.Remove("showTemp");

                    blocks.Insert(i + 1, new OverlayBlock { Block = "temp", Props = tempProps });
                    i++;
                    split++;
                }
            });

            return split;
        }

        /// <summary>True when the layout still has combined "gauge" (usage + temp) modules.</summary>
        public bool GamingOverlayHasCombinedGauges =>
            _gamingOverlayBlueprint.Layout.Any(block =>
                string.Equals(block.Block, "gauge", StringComparison.OrdinalIgnoreCase));

        /// <summary>True when a usage meter and a temp chip share the same CPU/GPU id.</summary>
        public bool GamingOverlayHasMergeableGauges
        {
            get
            {
                var temps = new HashSet<string>(
                    _gamingOverlayBlueprint.Layout
                        .Where(block => string.Equals(block.Block, "temp", StringComparison.OrdinalIgnoreCase))
                        .Select(block => block.Id.ToLowerInvariant()));

                return _gamingOverlayBlueprint.Layout.Any(block =>
                    string.Equals(block.Block, "usage", StringComparison.OrdinalIgnoreCase) &&
                    temps.Contains(block.Id.ToLowerInvariant()));
            }
        }

        /// <summary>Label for the studio button: it splits combined gauges, or merges split ones.</summary>
        public string SkinStudioGaugeLayoutActionText =>
            GamingOverlayHasCombinedGauges ? SkinStudioSplitGaugesText : SkinStudioMergeGaugesText;

        /// <summary>
        /// Merges a "usage" meter and the matching "temp" chip (same CPU/GPU id) back into one
        /// combined "gauge" module. Returns the number of merged pairs.
        /// </summary>
        public int MergeGamingOverlayGaugeModules()
        {
            var merged = 0;

            CommitBlueprintLayout(blocks =>
            {
                for (var i = 0; i < blocks.Count; i++)
                {
                    var usage = blocks[i];
                    if (!string.Equals(usage.Block, "usage", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var id = usage.Id;
                    var tempIndex = blocks.FindIndex(candidate =>
                        !ReferenceEquals(candidate, usage) &&
                        string.Equals(candidate.Block, "temp", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));

                    if (tempIndex < 0)
                    {
                        continue;
                    }

                    // Temperature identity + meter settings, and the combined module always shows temp.
                    var props = new Dictionary<string, string>(blocks[tempIndex].Props ?? new Dictionary<string, string>());
                    foreach (var pair in usage.Props ?? new Dictionary<string, string>())
                    {
                        props[pair.Key] = pair.Value;
                    }

                    props["showTemp"] = "true";
                    props["id"] = id;

                    usage.Props = props;
                    usage.Block = "gauge";
                    blocks.RemoveAt(tempIndex);

                    if (tempIndex < i)
                    {
                        i--;
                    }

                    merged++;
                }
            });

            return merged;
        }

        private void CommitBlueprintLayout(Action<List<OverlayBlock>> mutate)
        {
            PushUndoSnapshot();

            // Work on a copy and assign a NEW list: the ItemsControl only refreshes its item
            // containers when the collection instance (or a collection change) is observed.
            var blocks = new List<OverlayBlock>(_gamingOverlayBlueprint.Layout);
            mutate(blocks);
            _gamingOverlayBlueprint.Layout = blocks;

            OnPropertyChanged(nameof(GamingOverlayBlueprint));
            OnPropertyChanged(nameof(GamingOverlayBlueprintJson));
            OnPropertyChanged(nameof(GamingOverlayLayoutBlocks));
            OnPropertyChanged(nameof(GamingOverlayLayerItems));
            OnPropertyChanged(nameof(GamingOverlayGroups));
            OnPropertyChanged(nameof(GamingOverlayFirstGroupHidden));
            OnPropertyChanged(nameof(GamingOverlaySettingsButton));
            OnPropertyChanged(nameof(GamingOverlayCloseButton));
            OnPropertyChanged(nameof(GamingOverlayBackgroundLayer));
            OnPropertyChanged(nameof(GamingOverlayHasCombinedGauges));
            OnPropertyChanged(nameof(GamingOverlayHasMergeableGauges));
            OnPropertyChanged(nameof(SkinStudioGaugeLayoutActionText));
            RaiseCanvasGroupChanged();
            SaveSettingsToConfig();
        }

        /// <summary>
        /// Modules the overlay should render: blueprint order, minus blocks whose data source is
        /// switched off in the "Overlay content" card, with dangling dividers removed.
        /// </summary>
        public IReadOnlyList<OverlayBlock> GamingOverlayLayoutBlocks
        {
            get
            {
                var blocks = new List<OverlayBlock>();
                var groups = _gamingOverlayBlueprint.Groups;
                var defaultGroupId = groups.Count > 0 ? groups[0].Id : "main";

                foreach (var block in _gamingOverlayBlueprint.Layout)
                {
                    if (block == null || !block.IsVisible)
                    {
                        continue;
                    }

                    // The eye on a group folder hides every module inside it.
                    var blockGroupId = string.IsNullOrWhiteSpace(block.GroupId) ? defaultGroupId : block.GroupId;
                    var group = groups.FirstOrDefault(candidate =>
                        string.Equals(candidate.Id, blockGroupId, StringComparison.OrdinalIgnoreCase));

                    if (group is { IsHidden: true })
                    {
                        continue;
                    }

                    if (!IsBlockVisibleBySettings(block))
                    {
                        continue;
                    }

                    // Never render two dividers in a row, and never start with one.
                    if (block.Block == "divider" && (blocks.Count == 0 || blocks[blocks.Count - 1].Block == "divider"))
                    {
                        continue;
                    }

                    blocks.Add(block);
                }

                while (blocks.Count > 0 && blocks[blocks.Count - 1].Block == "divider")
                {
                    blocks.RemoveAt(blocks.Count - 1);
                }

                return blocks;
            }
        }

        private bool IsBlockVisibleBySettings(OverlayBlock block)
        {
            // Only module types the renderer has templates for are rendered. Unknown types are
            // skipped instead of being shown as "IconGrid.Models.OverlayBlock".
            if (block.Block != "clock" && block.Block != "ping" && block.Block != "gauge" &&
                block.Block != "stat" && block.Block != "divider")
            {
                return false;
            }

            return block.Block switch
            {
                "clock" => _gamingOverlayShowClock,
                "ping" => _gamingOverlayShowNetwork,
                "gauge" => block.Id == "gpu" ? _gamingOverlayShowGpu : _gamingOverlayShowCpu,
                "stat" => block.DataKey switch
                {
                    "gpuClock" => GamingOverlayGpuClockVisible,
                    "frameTime" => GamingOverlayFrameTimeVisible,
                    "fps" => _gamingOverlayShowFps,
                    _ => true
                },
                _ => true
            };
        }

        // ---------- Right sidebar: which panels are visible (the tool rail toggles) ----------

        private bool _skinStudioShowLayers = true;
        private bool _skinStudioShowProperties = true;
        private bool _skinStudioShowEditor = true;

        /// <summary>Layer list panel in the Skin Studio sidebar.</summary>
        public bool SkinStudioShowLayers
        {
            get => _skinStudioShowLayers;
            set => SetSkinStudioPanelVisibility(ref _skinStudioShowLayers, value, nameof(SkinStudioShowLayers));
        }

        /// <summary>Properties / bar size panel in the Skin Studio sidebar.</summary>
        public bool SkinStudioShowProperties
        {
            get => _skinStudioShowProperties;
            set => SetSkinStudioPanelVisibility(ref _skinStudioShowProperties, value, nameof(SkinStudioShowProperties));
        }

        /// <summary>Overlay editor panel in the Skin Studio sidebar.</summary>
        public bool SkinStudioShowEditor
        {
            get => _skinStudioShowEditor;
            set => SetSkinStudioPanelVisibility(ref _skinStudioShowEditor, value, nameof(SkinStudioShowEditor));
        }

        private double _skinStudioEditorHeight = 320;

        /// <summary>
        /// Height of the floating overlay editor. Dragging its grip changes this; the editor covers
        /// the panels below instead of shrinking them.
        /// </summary>
        public double SkinStudioEditorHeight
        {
            get => _skinStudioEditorHeight;
            set
            {
                var clamped = Math.Max(160, Math.Min(1400, value));
                if (Math.Abs(_skinStudioEditorHeight - clamped) < 0.5)
                {
                    return;
                }

                _skinStudioEditorHeight = clamped;
                OnPropertyChanged();
            }
        }

        /// <summary>The layers/properties divider only makes sense while both panels are shown.</summary>
        public bool SkinStudioLayersSplitterVisible => _skinStudioShowLayers && _skinStudioShowProperties;

        private double _skinStudioLayersSplit = 1.2 / 2.2;

        /// <summary>
        /// Share of the sidebar taken by the layer list (0.15–0.85). Dragging the divider between
        /// the layer list and the properties panel sets this, so the split follows the user's drag.
        /// </summary>
        public double SkinStudioLayersSplit
        {
            get => _skinStudioLayersSplit;
            set
            {
                var clamped = Math.Clamp(value, 0.15, 0.85);

                if (Math.Abs(_skinStudioLayersSplit - clamped) < 0.001)
                {
                    return;
                }

                _skinStudioLayersSplit = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SkinStudioLayersRowHeight));
                OnPropertyChanged(nameof(SkinStudioPropertiesRowHeight));
            }
        }

        /// <summary>Height of the layer list row, weighted by <see cref="SkinStudioLayersSplit"/>.</summary>
        public GridLength SkinStudioLayersRowHeight =>
            _skinStudioShowLayers
                ? new GridLength(_skinStudioLayersSplit, GridUnitType.Star)
                : new GridLength(0);

        /// <summary>Height of the properties row, the complement of the layer list's weight.</summary>
        public GridLength SkinStudioPropertiesRowHeight =>
            _skinStudioShowProperties
                ? new GridLength(1 - _skinStudioLayersSplit, GridUnitType.Star)
                : new GridLength(0);

        /// <summary>The properties/editor divider needs a panel on each side.</summary>
        public bool SkinStudioEditorSplitterVisible =>
            _skinStudioShowEditor && (_skinStudioShowLayers || _skinStudioShowProperties);

        private void SetSkinStudioPanelVisibility(ref bool field, bool value, string propertyName)
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged(propertyName);
            OnPropertyChanged(nameof(SkinStudioLayersSplitterVisible));
            OnPropertyChanged(nameof(SkinStudioEditorSplitterVisible));
            OnPropertyChanged(nameof(SkinStudioLayersRowHeight));
            OnPropertyChanged(nameof(SkinStudioPropertiesRowHeight));
        }
    }
}
