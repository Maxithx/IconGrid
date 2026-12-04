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
        /// <summary>True when the first group (the standard overlay) is hidden via its folder eye.</summary>
        public bool GamingOverlayFirstGroupHidden =>
            _gamingOverlayBlueprint.Groups.Count > 0 && _gamingOverlayBlueprint.Groups[0].IsHidden;

        /// <summary>
        /// Stable pseudo block that represents a group row in the layer panel, so selecting and
        /// renaming a group keeps working while the list is rebuilt after every edit.
        /// </summary>
        private OverlayBlock HeaderFor(OverlayLayerGroup group)
        {
            if (!_groupHeaders.TryGetValue(group.Id, out var header))
            {
                header = new OverlayBlock { Block = "group" };
                _groupHeaders[group.Id] = header;
            }

            header.Props = new Dictionary<string, string>
            {
                // "group" is the key OverlayBlock.GroupId reads, so group actions (rename/delete)
                // work for the header row exactly like they do for a module.
                ["group"] = group.Id,
                ["name"] = group.Name,
                ["hidden"] = group.IsHidden ? "true" : "false",
                ["collapsed"] = _collapsedGroups.Contains(group.Id) ? "true" : "false",
                ["locked"] = group.IsLocked ? "true" : "false",
                ["system"] = group.IsSystem ? "true" : "false"
            };

            return header;
        }

        /// <summary>Group folders the user collapsed in the layer panel (not persisted).</summary>
        private readonly HashSet<string> _collapsedGroups = new(StringComparer.Ordinal);

        /// <summary>
        /// Chrome layers (settings button, close button, bar background) are real layers that live in
        /// a group, just like modules — but they are single instances in the blueprint because the
        /// overlay has exactly one set of action buttons. The module library offers them so a new
        /// group can own them too; adding one moves it into that group.
        /// </summary>
        public bool AddGamingOverlayChromeModule(string kind, string? groupId)
        {
            var blockName = (kind ?? string.Empty).Trim().ToLowerInvariant();
            if (blockName != "settings" && blockName != "close" && blockName != "background")
            {
                return false;
            }

            var target = ResolveNewModuleGroup(groupId);
            var chrome = _gamingOverlayBlueprint.Chrome;

            var existing = chrome.FirstOrDefault(block =>
                string.Equals(block.Block, blockName, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                var groups = _gamingOverlayBlueprint.Groups;
                if (string.Equals(GroupOf(existing, groups), target.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                CommitBlueprintLayout(_ =>
                {
                    existing.Props ??= new Dictionary<string, string>();
                    existing.Props["group"] = target.Id;
                });

                return true;
            }

            var added = new OverlayBlock
            {
                Block = blockName,
                Props = new Dictionary<string, string> { ["group"] = target.Id }
            };

            CommitBlueprintLayout(_ => _gamingOverlayBlueprint.Chrome.Add(added));

            return true;
        }

        /// <summary>Eye on a group folder: hides or shows every module inside it.</summary>
        public void ToggleGamingOverlayGroupHidden(OverlayBlock? header)
        {
            if (header is not { IsGroupLayer: true })
            {
                return;
            }

            var group = _gamingOverlayBlueprint.Groups.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, header.GroupId, StringComparison.Ordinal));

            if (group == null)
            {
                return;
            }

            group.IsHidden = !group.IsHidden;
            CommitBlueprintLayout(_ => { });
        }

        /// <summary>Expands/collapses a group folder in the layer panel.</summary>
        public void ToggleGamingOverlayGroupCollapsed(OverlayBlock? header)
        {
            if (header is not { IsGroupLayer: true } || string.IsNullOrWhiteSpace(header.GroupId))
            {
                return;
            }

            if (!_collapsedGroups.Remove(header.GroupId))
            {
                _collapsedGroups.Add(header.GroupId);
            }

            OnPropertyChanged(nameof(GamingOverlayLayerItems));
        }

        /// <summary>
        /// Toggles the padlock of the selected layer row: a locked module cannot be moved,
        /// regrouped or deleted, and a locked folder cannot be deleted.
        /// </summary>
        public void ToggleGamingOverlayLock(OverlayBlock? row)
        {
            if (row == null)
            {
                return;
            }

            if (row.IsGroupLayer)
            {
                var group = _gamingOverlayBlueprint.Groups.FirstOrDefault(candidate =>
                    string.Equals(candidate.Id, row.GroupId, StringComparison.Ordinal));

                if (group == null)
                {
                    return;
                }

                group.IsLocked = !group.IsLocked;
                CommitBlueprintLayout(_ => { });
                return;
            }

            SetGamingOverlayModuleProperty(row, "locked", row.IsLocked ? null : "true");
        }

        /// <summary>Creates an empty layer group (a folder for a new/custom overlay).</summary>
        public OverlayLayerGroup AddGamingOverlayGroup(string? name = null)
        {
            var groups = new List<OverlayLayerGroup>(_gamingOverlayBlueprint.Groups);
            var group = new OverlayLayerGroup
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = string.IsNullOrWhiteSpace(name)
                    ? $"Group {groups.Count + 1}"
                    : name.Trim(),
                // Stagger new bars so they do not land on top of the standard overlay.
                Y = groups.Count == 0 ? 0 : groups.Max(candidate => candidate.Y) + 70
            };

            groups.Add(group);
            CommitBlueprintLayout(_ => _gamingOverlayBlueprint.Groups = groups);
            OnPropertyChanged(nameof(GamingOverlayGroups));
            return group;
        }

        /// <summary>Renames one layer group.</summary>
        public void RenameGamingOverlayGroup(string? groupId, string? name)
        {
            if (string.IsNullOrWhiteSpace(groupId) || string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            var group = _gamingOverlayBlueprint.Groups
                .FirstOrDefault(candidate => string.Equals(candidate.Id, groupId, StringComparison.Ordinal));

            if (group == null || string.Equals(group.Name, name.Trim(), StringComparison.Ordinal))
            {
                return;
            }

            group.Name = name.Trim();
            CommitBlueprintLayout(_ => { });
        }

        /// <summary>Group a block belongs to (empty group prop = the first group).</summary>
        private static string GroupOf(OverlayBlock block, IReadOnlyList<OverlayLayerGroup> groups)
        {
            if (!string.IsNullOrWhiteSpace(block.GroupId))
            {
                return block.GroupId;
            }

            return groups.Count > 0 ? groups[0].Id : "main";
        }

        /// <summary>Moves a module into another layer group (empty id = the first group).</summary>
        public void SetGamingOverlayModuleGroup(OverlayBlock? block, string? groupId)
        {
            // A layer of the standard group cannot be moved out of it (that would make it
            // deletable and break the shipped telemetry layout).
            if (block == null || block.IsLocked || block.IsGroupLayer || IsInSystemGroup(block))
            {
                return;
            }

            SetGamingOverlayModuleProperty(block, "group", string.IsNullOrWhiteSpace(groupId) ? null : groupId);
        }

        /// <summary>
        /// Drag &amp; drop inside the layer panel: puts <paramref name="block"/> right above
        /// <paramref name="target"/> (adopting its group when they differ).
        /// The panel lists modules in reverse layout order, so "above in the panel" means
        /// "after the target" in the layout list.
        /// </summary>
        public void MoveGamingOverlayModuleBefore(OverlayBlock? block, OverlayBlock? target, bool placeBelow = false)
        {
            if (block == null || target == null || block == target ||
                block.IsLocked || target.IsLocked ||
                block.IsGroupLayer || target.IsGroupLayer || block.IsChromeButton || target.IsChromeButton)
            {
                return;
            }

            CommitBlueprintLayout(blocks =>
            {
                if (!blocks.Contains(block) || !blocks.Contains(target))
                {
                    return;
                }

                var targetGroup = target.GroupId;
                if (!string.Equals(block.GroupId, targetGroup, StringComparison.OrdinalIgnoreCase))
                {
                    block.Props ??= new Dictionary<string, string>();
                    if (string.IsNullOrWhiteSpace(targetGroup))
                    {
                        block.Props.Remove("group");
                    }
                    else
                    {
                        block.Props["group"] = targetGroup;
                    }
                }

                blocks.Remove(block);
                var targetIndex = blocks.IndexOf(target);

                // The panel lists modules in reverse layout order: "above the target in the panel"
                // means after it in the layout, "below" means before it.
                var insertAt = placeBelow ? targetIndex : targetIndex + 1;
                blocks.Insert(Math.Max(0, Math.Min(insertAt, blocks.Count)), block);
            });
        }

        /// <summary>
        /// Deletes a layer group. Its modules are moved to the first remaining group so no layer is
        /// lost, and the last group can never be removed (every module needs a folder).
        /// </summary>
        public bool RemoveGamingOverlayGroup(string? groupId)
        {
            if (string.IsNullOrWhiteSpace(groupId))
            {
                return false;
            }

            var groups = _gamingOverlayBlueprint.Groups;
            if (groups.Count <= 1)
            {
                return false;
            }

            if (groups.Any(candidate =>
                    string.Equals(candidate.Id, groupId, StringComparison.Ordinal) && candidate.IsLocked))
            {
                return false;
            }

            var group = groups.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, groupId, StringComparison.Ordinal));

            // The standard group is the base of every skin: it can never be removed, not even
            // when the user created other groups and moved modules out of it.
            if (group == null || group.IsSystem)
            {
                return false;
            }

            var remaining = groups.Where(candidate => !ReferenceEquals(candidate, group)).ToList();
            var fallbackId = remaining[0].Id;
            var defaultGroupId = groups[0].Id;

            CommitBlueprintLayout(blocks =>
            {
                foreach (var block in blocks)
                {
                    var blockGroup = string.IsNullOrWhiteSpace(block.GroupId) ? defaultGroupId : block.GroupId;
                    if (!string.Equals(blockGroup, groupId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    block.Props ??= new Dictionary<string, string>();
                    block.Props["group"] = fallbackId;
                }

                // The chrome rows are organised like modules, so they move to the fallback group too.
                foreach (var chrome in _gamingOverlayBlueprint.Chrome)
                {
                    if (string.Equals(chrome.GroupId, groupId, StringComparison.OrdinalIgnoreCase))
                    {
                        chrome.Props ??= new Dictionary<string, string>();
                        chrome.Props["group"] = fallbackId;
                    }
                }

                _gamingOverlayBlueprint.Groups = remaining;
            });

            _groupHeaders.Remove(groupId);
            OnPropertyChanged(nameof(GamingOverlayGroups));
            return true;
        }

    }
}
