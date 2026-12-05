using System;
using System.Collections.Generic;
using System.Windows;
using IconGrid.Models;

namespace IconGrid.ViewModels
{
    /// <summary>
    /// One overlay bar on the Skin Studio canvas: a layer group with its own modules, its own
    /// position and its own bar size. Every group is an independent bar, so the standard overlay
    /// and the bar being built stay visible at the same time.
    /// </summary>
    public sealed class OverlayCanvasBar
    {
        /// <summary>Canvas origin (DIPs): the base position every group offset is added to.</summary>
        public const double OriginLeft = 24;
        public const double OriginTop = 24;

        /// <summary>How far a bar may be dragged past the origin (keeps it on the canvas).</summary>
        public const double MinOffset = -24;

        public OverlayCanvasBar(
            OverlayLayerGroup group,
            IReadOnlyList<OverlayBlock> blocks,
            bool isSelected,
            bool isActive,
            OverlayBarPreviewContext previewContext)
        {
            Group = group;
            Blocks = blocks;
            IsSelected = isSelected;
            IsActive = isActive;
            PreviewContext = previewContext;
        }

        /// <summary>Bar DataContext: the view model plus this group's own palette.</summary>
        public OverlayBarPreviewContext PreviewContext { get; }

        public OverlayLayerGroup Group { get; }

        public IReadOnlyList<OverlayBlock> Blocks { get; }

        public bool IsSelected { get; }

        /// <summary>True for the group the live in-game overlay renders.</summary>
        public bool IsActive { get; }

        /// <summary>True when this group's bar stacks its modules in a column.</summary>
        public bool IsVertical => Group.IsVertical;

        public string GroupId => Group.Id;

        /// <summary>Label shown above the bar: name plus orientation and live marker.</summary>
        public string Title
        {
            get
            {
                var suffix = IsVertical ? "  ▮ vertical" : "  ▬ horizontal";
                return IsActive ? $"{Group.Name}{suffix}  • LIVE" : $"{Group.Name}{suffix}";
            }
        }

        public double CanvasLeft => OriginLeft + Group.X;

        public double CanvasTop => OriginTop + Group.Y;

        /// <summary>Fixed bar width when the group defines one; NaN lets the bar size to content.</summary>
        public double BarWidth => Group.Width > 0 ? Group.Width : double.NaN;

        /// <summary>Fixed bar height when the group defines one; NaN keeps the skin's bar height.</summary>
        public double BarHeight => Group.Height > 0 ? Group.Height : double.NaN;

        /// <summary>Bright guide frame for the group being designed, subtle frame for the others.</summary>
        public Visibility GuideVisibility => IsSelected ? Visibility.Visible : Visibility.Collapsed;

        public Visibility PlainFrameVisibility => IsSelected ? Visibility.Collapsed : Visibility.Visible;
    }
}
