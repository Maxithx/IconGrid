using IconGrid.Models;

namespace IconGrid.ViewModels
{
    /// <summary>
    /// DataContext for one overlay bar on the Skin Studio canvas. The bar binds most values from
    /// the view model (labels, scale, hotspot alert), but its colours must come from the palette of
    /// ITS OWN group - otherwise every bar on the canvas is painted with the active group's
    /// palette and an imported design appears to overwrite the standard overlay.
    /// </summary>
    public sealed class OverlayBarPreviewContext
    {
        private readonly MainViewModel _viewModel;

        public OverlayBarPreviewContext(MainViewModel viewModel, GamingOverlaySkin skin)
        {
            _viewModel = viewModel;
            GamingOverlaySkin = skin;
        }

        /// <summary>Palette of the group this bar belongs to.</summary>
        public GamingOverlaySkin GamingOverlaySkin { get; }

        // Forwarded view-model values (typed as object so property paths such as
        // "GamingOverlaySettingsButton.Props" keep resolving at runtime).
        // ContentHeight is a property on the bar itself, so it is not forwarded.

        public object? EffectiveIsVertical => _viewModel.GamingOverlayActiveGroupIsVertical;

        public object? GamingOverlayBackgroundHeight => _viewModel.GamingOverlayBackgroundHeight;

        public object? GamingOverlayBackgroundLayer => _viewModel.GamingOverlayBackgroundLayer;

        public object? GamingOverlayCloseButton => _viewModel.GamingOverlayCloseButton;

        public object? GamingOverlaySettingsButton => _viewModel.GamingOverlaySettingsButton;

        public object? GamingOverlayFirstGroupHidden => _viewModel.GamingOverlayFirstGroupHidden;

        public object? GamingOverlayHotspotAlertCritical => _viewModel.GamingOverlayHotspotAlertCritical;

        public object? GamingOverlayHotspotAlertText => _viewModel.GamingOverlayHotspotAlertText;

        public object? GamingOverlayHotspotAlertTooltip => _viewModel.GamingOverlayHotspotAlertTooltip;

        public object? GamingOverlayHotspotAlertVisible => _viewModel.GamingOverlayHotspotAlertVisible;

        /// <summary>
        /// The bar's scale control binds this TwoWay, so the proxy must be writable: the value is
        /// forwarded to the view model, which is what the live overlay uses too.
        /// </summary>
        public double GamingOverlayUiScale
        {
            get => _viewModel.GamingOverlayUiScale;
            set => _viewModel.GamingOverlayUiScale = value;
        }

        public object? MonitorNetworkLabel => _viewModel.MonitorNetworkLabel;

        public object? SystemMonitor => _viewModel.SystemMonitor;
    }
}
