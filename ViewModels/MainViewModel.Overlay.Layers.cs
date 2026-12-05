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
        /// Layer list for the Skin Studio panel: reverse order so the last (topmost) module is at
        /// the top, like Photoshop/Figma. The items are the same <see cref="OverlayBlock"/> objects,
        /// so selection and editing still target the real blueprint modules.
        /// </summary>
        public IReadOnlyList<OverlayBlock> GamingOverlayLayerItems
        {
            get
            {
                var items = new List<OverlayBlock>();

                // Chrome (action buttons + bar background) is organised like a module: it lives in
                // whichever group it was dropped into.
                var groups = _gamingOverlayBlueprint.Groups;
                var chromeButtons = _gamingOverlayBlueprint.Chrome.Where(block => block.IsButtonLayer).ToList();
                var background = _gamingOverlayBlueprint.Chrome.Where(block => block.IsBackgroundLayer).ToList();

                for (var index = 0; index < groups.Count; index++)
                {
                    var group = groups[index];
                    var header = HeaderFor(group);
                    header.IsGroupHidden = group.IsHidden;
                    header.IsSystemGroupMember = group.IsSystem;
                    items.Add(header);

                    // A collapsed folder shows only its own row (chrome included).
                    if (_collapsedGroups.Contains(group.Id))
                    {
                        continue;
                    }

                    // The overlay chrome behaves like a module for organisation: it lives in the
                    // group it was dropped into (buttons on top, bar background at the bottom).
                    var groupButtons = chromeButtons.Where(chrome => GroupOf(chrome, groups) == group.Id).ToList();
                    var groupBackground = background.Where(chrome => GroupOf(chrome, groups) == group.Id).ToList();

                    foreach (var chrome in groupButtons.Concat(groupBackground))
                    {
                        chrome.IsGroupHidden = group.IsHidden;
                        chrome.IsSystemGroupMember = group.IsSystem;
                    }

                    items.AddRange(groupButtons);

                    var blocks = _gamingOverlayBlueprint.Layout
                        .Where(block => string.Equals(GroupOf(block, groups), group.Id, StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    foreach (var block in blocks)
                    {
                        block.IsGroupHidden = group.IsHidden;
                        block.IsSystemGroupMember = group.IsSystem;
                    }

                    blocks.Reverse();
                    items.AddRange(blocks);
                    items.AddRange(groupBackground);
                }

                return items;
            }
        }

        /// <summary>Layer groups (folders) of the current blueprint.</summary>
        public IReadOnlyList<OverlayLayerGroup> GamingOverlayGroups => _gamingOverlayBlueprint.Groups;

        /// <summary>
        /// Layer group the Skin Studio canvas is designing. Each group is its own overlay bar
        /// (own modules, own width/height), so the canvas only shows the selected group.
        /// </summary>
        private string? _canvasGroupId;

        /// <summary>Vis menu filters: hide one orientation while designing the other.</summary>
        private bool _showHorizontalBars = true;
        private bool _showVerticalBars = true;

        /// <summary>Group shown on the canvas: the selected row, else the standard group.</summary>
        private OverlayLayerGroup? CanvasGroup
        {
            get
            {
                var groups = _gamingOverlayBlueprint.Groups;
                return groups.FirstOrDefault(group =>
                           string.Equals(group.Id, _canvasGroupId, StringComparison.Ordinal))
                       ?? groups.FirstOrDefault();
            }
        }

        /// <summary>Name shown above the canvas (the group being designed).</summary>
        public string GamingOverlayCanvasTitle => CanvasGroup?.Name ?? string.Empty;

        /// <summary>Id of the group being designed (the preview bar filters chrome by it).</summary>
        public string? GamingOverlayCanvasGroupId => CanvasGroup?.Id;

        /// <summary>
        /// True when a layer (module or chrome) belongs to the given group. Used by the preview bar
        /// so the settings/close buttons only appear in the bar of the group that owns them.
        /// </summary>
        public bool GamingOverlayGroupOwns(OverlayBlock? block, string? groupId)
        {
            if (block == null)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(groupId))
            {
                return true;
            }

            var groups = _gamingOverlayBlueprint.Groups;
            return string.Equals(GroupOf(block, groups), groupId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Modules the canvas bar renders: only the visible ones of the canvas group.</summary>
        public IReadOnlyList<OverlayBlock> GamingOverlayCanvasBlocks
        {
            get
            {
                var group = CanvasGroup;
                if (group == null)
                {
                    return Array.Empty<OverlayBlock>();
                }

                var groups = _gamingOverlayBlueprint.Groups;
                return _gamingOverlayBlueprint.Layout
                    .Where(block => block.IsVisible &&
                                    string.Equals(GroupOf(block, groups), group.Id, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
        }

        /// <summary>Fixed bar width for the canvas group; NaN = grow with the modules.</summary>
        public double GamingOverlayCanvasBarWidth =>
            CanvasGroup is { Width: > 0 } group ? group.Width : double.NaN;

        /// <summary>Fixed bar height for the canvas group; NaN = the skin's bar height.</summary>
        public double GamingOverlayCanvasBarHeight =>
            CanvasGroup is { Height: > 0 } group ? group.Height : double.NaN;

        /// <summary>Points the canvas at one group (called when the layer selection changes).</summary>
        public void SetSkinStudioCanvasGroup(string? groupId)
        {
            if (string.Equals(_canvasGroupId, groupId, StringComparison.Ordinal))
            {
                return;
            }

            _canvasGroupId = groupId;
            RaiseCanvasGroupChanged();
        }

        private void RaiseCanvasGroupChanged()
        {
            OnPropertyChanged(nameof(GamingOverlayCanvasTitle));
            OnPropertyChanged(nameof(GamingOverlayCanvasGroupId));
            OnPropertyChanged(nameof(GamingOverlayCanvasBars));
            OnPropertyChanged(nameof(GamingOverlayActiveGroupId));
            OnPropertyChanged(nameof(GamingOverlayActiveGroupName));
            OnPropertyChanged(nameof(GamingOverlayActiveGroupIsVertical));
            OnPropertyChanged(nameof(GamingOverlayLiveBlocks));
            OnPropertyChanged(nameof(GamingOverlayCanvasBlocks));
            OnPropertyChanged(nameof(GamingOverlayCanvasBarWidth));
            OnPropertyChanged(nameof(GamingOverlayCanvasBarHeight));
        }

        /// <summary>
        /// All layer groups as independent bars on the canvas: the standard overlay stays visible
        /// while a new group is being built, each bar at its own stored position. The Vis menu can
        /// hide one orientation (horizontal or vertical) so only the variant being designed shows.
        /// </summary>
        /// <summary>Palette of one group: its own skin when set, otherwise the shared one.</summary>
        /// <remarks>Cached per JSON so the canvas getter does not deserialize on every bind.</remarks>
        private readonly System.Collections.Generic.Dictionary<string, GamingOverlaySkin> _groupSkinCache = new();
        private readonly System.Collections.Generic.Dictionary<string, string> _groupSkinCacheJson = new();

        private GamingOverlaySkin ResolveGroupSkin(OverlayLayerGroup group)
        {
            if (string.IsNullOrWhiteSpace(group.SkinJson))
            {
                return _gamingOverlaySkin;
            }

            if (_groupSkinCacheJson.TryGetValue(group.Id, out var cachedJson) &&
                string.Equals(cachedJson, group.SkinJson, System.StringComparison.Ordinal) &&
                _groupSkinCache.TryGetValue(group.Id, out var cachedSkin))
            {
                return cachedSkin;
            }

            var skin = GamingOverlaySkin.FromJson(group.SkinJson);
            _groupSkinCache[group.Id] = skin;
            _groupSkinCacheJson[group.Id] = group.SkinJson;
            return skin;
        }

        public IReadOnlyList<OverlayCanvasBar> GamingOverlayCanvasBars
        {
            get
            {
                var groups = _gamingOverlayBlueprint.Groups;
                var bars = new List<OverlayCanvasBar>(groups.Count);
                var activeId = ActiveGroup?.Id ?? string.Empty;

                foreach (var group in groups)
                {
                    if (group.IsVertical ? !_showVerticalBars : !_showHorizontalBars)
                    {
                        continue;
                    }

                    var blocks = _gamingOverlayBlueprint.Layout
                        .Where(block => block.IsVisible &&
                                        string.Equals(GroupOf(block, groups), group.Id, StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    var isSelected = string.Equals(group.Id, CanvasGroup?.Id, StringComparison.Ordinal);
                    var isActive = string.Equals(group.Id, activeId, StringComparison.Ordinal);
                    // Each bar previews with its own group palette, so the standard overlay keeps its
                // look while an imported design shows its own colours.
                bars.Add(new OverlayCanvasBar(group, blocks, isSelected, isActive, new OverlayBarPreviewContext(this, ResolveGroupSkin(group))));
                }

                return bars;
            }
        }

        /// <summary>True when horizontal bars are drawn on the canvas (Vis menu).</summary>
        public bool GamingOverlayShowHorizontalBars
        {
            get => _showHorizontalBars;
            set
            {
                if (_showHorizontalBars == value)
                {
                    return;
                }

                _showHorizontalBars = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(GamingOverlayCanvasBars));
            }
        }

        /// <summary>True when vertical bars are drawn on the canvas (Vis menu).</summary>
        public bool GamingOverlayShowVerticalBars
        {
            get => _showVerticalBars;
            set
            {
                if (_showVerticalBars == value)
                {
                    return;
                }

                _showVerticalBars = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(GamingOverlayCanvasBars));
            }
        }

        /// <summary>Group the live in-game overlay renders (empty = the standard group).</summary>
        private OverlayLayerGroup? ActiveGroup
        {
            get
            {
                var groups = _gamingOverlayBlueprint.Groups;
                var activeId = _gamingOverlayBlueprint.ActiveGroupId;

                if (!string.IsNullOrWhiteSpace(activeId))
                {
                    var match = groups.FirstOrDefault(group =>
                        string.Equals(group.Id, activeId, StringComparison.Ordinal));

                    if (match != null)
                    {
                        return match;
                    }
                }

                return groups.FirstOrDefault();
            }
        }

        /// <summary>Id of the group the live overlay draws.</summary>
        public string GamingOverlayActiveGroupId => ActiveGroup?.Id ?? string.Empty;

        /// <summary>Name of the group the live overlay draws (used by the menu / canvas).</summary>
        public string GamingOverlayActiveGroupName => ActiveGroup?.Name ?? string.Empty;

        /// <summary>True when the live group's bar is a vertical column.</summary>
        public bool GamingOverlayActiveGroupIsVertical => ActiveGroup?.IsVertical == true;

        /// <summary>Modules the live in-game overlay renders: the active group only.</summary>
        public IReadOnlyList<OverlayBlock> GamingOverlayLiveBlocks
        {
            get
            {
                var group = ActiveGroup;
                if (group == null)
                {
                    return Array.Empty<OverlayBlock>();
                }

                var groups = _gamingOverlayBlueprint.Groups;
                return GamingOverlayLayoutBlocks
                    .Where(block => string.Equals(GroupOf(block, groups), group.Id, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
        }

        /// <summary>Makes one group the bar that plays in game.</summary>
        public void SetGamingOverlayActiveGroup(string? groupId)
        {
            if (string.IsNullOrWhiteSpace(groupId) ||
                string.Equals(_gamingOverlayBlueprint.ActiveGroupId, groupId, StringComparison.Ordinal))
            {
                return;
            }

            _gamingOverlayBlueprint.ActiveGroupId = groupId;
            CommitBlueprintLayout(_ => { });
            ApplyActiveGroupSkin();
        }

        /// <summary>Switches one group between a horizontal row and a vertical column.</summary>
        public void SetGamingOverlayGroupOrientation(string? groupId, bool vertical)
        {
            var group = _gamingOverlayBlueprint.Groups.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, groupId, StringComparison.Ordinal));

            if (group == null)
            {
                return;
            }

            var orientation = vertical
                ? OverlayLayerGroup.VerticalOrientation
                : OverlayLayerGroup.HorizontalOrientation;

            if (string.Equals(group.Orientation, orientation, StringComparison.Ordinal))
            {
                return;
            }

            group.Orientation = orientation;
            CommitBlueprintLayout(_ => { });
        }

        /// <summary>
        /// Moves one group's bar on the canvas (called while dragging it). Pass commit = false
        /// during the drag and true once to store the position with an undo snapshot.
        /// </summary>
        public void SetGamingOverlayGroupPosition(string? groupId, double x, double y, bool commit)
        {
            var group = _gamingOverlayBlueprint.Groups.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, groupId, StringComparison.Ordinal));

            if (group == null)
            {
                return;
            }

            var clampedX = Math.Clamp(x, OverlayCanvasBar.MinOffset, 3000);
            var clampedY = Math.Clamp(y, OverlayCanvasBar.MinOffset, 3000);

            if (commit)
            {
                if (Math.Abs(group.X - clampedX) < 0.01 && Math.Abs(group.Y - clampedY) < 0.01)
                {
                    return;
                }

                group.X = clampedX;
                group.Y = clampedY;
                CommitBlueprintLayout(_ => { });
                return;
            }

            group.X = clampedX;
            group.Y = clampedY;
        }

        /// <summary>
        /// Sets the fixed bar size of one group (0 = automatic). The canvas uses it as the base
        /// template you design inside, exactly like the standard overlay's bar.
        /// </summary>
        public void SetGamingOverlayGroupBarSize(string? groupId, double width, double height)
        {
            var group = _gamingOverlayBlueprint.Groups.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, groupId, StringComparison.Ordinal));

            if (group == null)
            {
                return;
            }

            width = width <= 0 ? 0 : Math.Clamp(width, 60, 4000);
            height = height <= 0 ? 0 : Math.Clamp(height, 18, 1200);

            if (Math.Abs(group.Width - width) < 0.01 && Math.Abs(group.Height - height) < 0.01)
            {
                return;
            }

            group.Width = width;
            group.Height = height;
            CommitBlueprintLayout(_ => { });
        }

    }
}
