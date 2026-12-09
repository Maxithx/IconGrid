using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using IconGrid.Models;
using IconGrid.ViewModels;

namespace IconGrid.Controls
{
    /// <summary>
    /// The Skin Studio work area: canvas toolbar (File / Edit / View / Group), the zoomable canvas
    /// with one preview bar per layer group, and the floating tool rail. The page keeps the module
    /// library and the layer/property panels; work that needs those panels is reported as an event
    /// (<see cref="ModuleDropped"/>, <see cref="GroupSelectionRequested"/>, …) so this control never
    /// reaches into its host.
    /// </summary>
    public partial class SkinStudioCanvasViewport : System.Windows.Controls.UserControl
    {
        public SkinStudioCanvasViewport()
        {
            InitializeComponent();

            // The "saved" confirmation clears itself after a couple of seconds.
            _canvasStatusTimer.Tick += (_, _) =>
            {
                _canvasStatusTimer.Stop();

                if (CanvasStatusText != null)
                {
                    CanvasStatusText.Text = string.Empty;
                }
            };

            UpdateZoomUi();
        }

        /// <summary>A module spec ("gauge:cpu") was dropped from the library onto the canvas.</summary>
        public event Action<string>? ModuleDropped;

        /// <summary>A bar was clicked on the canvas; the page selects that group in the layer list.</summary>
        public event Action<string>? GroupSelectionRequested;

        /// <summary>The Edit menu asked to lock/unlock the selected layer.</summary>
        public event Action? ToggleLockRequested;

        /// <summary>The Edit menu asked to delete the selected layer or group.</summary>
        public event Action? DeleteLayerRequested;

        /// <summary>The File menu asked to write the overlay to a file (the page owns the dialog).</summary>
        public event Action? SaveOverlayFileRequested;

        /// <summary>The File menu asked to open an overlay file (the page owns the dialog).</summary>
        public event Action? OpenOverlayFileRequested;

        private MainViewModel? ViewModel => System.Windows.Window.GetWindow(this)?.DataContext as MainViewModel;

        private readonly System.Windows.Threading.DispatcherTimer _canvasStatusTimer = new()
        {
            Interval = TimeSpan.FromSeconds(2.5)
        };

        internal void ShowCanvasStatus(string? message)
        {
            if (CanvasStatusText == null)
            {
                return;
            }

            CanvasStatusText.Text = message ?? string.Empty;
            _canvasStatusTimer.Stop();

            if (!string.IsNullOrEmpty(message))
            {
                _canvasStatusTimer.Start();
            }
        }

        // ---------- Canvas menu (File / Edit / View / Group) ----------

        private void MenuSave_Click(object sender, RoutedEventArgs e)
        {
            ViewModel?.SaveSkinStudioOverlay();
            ShowCanvasStatus(ViewModel?.SkinStudioMenuSavedText);
        }

        private void MenuSaveFile_Click(object sender, RoutedEventArgs e) => SaveOverlayFileRequested?.Invoke();

        private void MenuOpenFile_Click(object sender, RoutedEventArgs e) => OpenOverlayFileRequested?.Invoke();

        private void MenuNewGroup_Click(object sender, RoutedEventArgs e)
        {
            ViewModel?.AddGamingOverlayGroup();
        }

        private void MenuReset_Click(object sender, RoutedEventArgs e)
        {
            ViewModel?.ResetGamingOverlayBlueprint();
        }

        /// <summary>
        /// Makes the group selected on the canvas the bar that plays in game. Imported designs and
        /// test groups are opt-in: until this is used, the classic overlay keeps running.
        /// </summary>
        private void MenuActivate_Click(object sender, RoutedEventArgs e)
        {
            var vm = ViewModel;
            if (vm?.GamingOverlayCanvasGroupId is not { Length: > 0 } groupId)
            {
                return;
            }

            vm.SetGamingOverlayActiveGroup(groupId);
            ShowCanvasStatus(string.Format(vm.SkinStudioActiveGroupStatusFormat, vm.GamingOverlayActiveGroupName));
        }

        private void MenuUndo_Click(object sender, RoutedEventArgs e)
        {
            ViewModel?.UndoGamingOverlayLayout();
        }

        private void MenuLock_Click(object sender, RoutedEventArgs e) => ToggleLockRequested?.Invoke();

        private void MenuDelete_Click(object sender, RoutedEventArgs e) => DeleteLayerRequested?.Invoke();

        /// <summary>Switches the group being designed to a vertical (column) bar.</summary>
        private void MenuGroupVertical_Click(object sender, RoutedEventArgs e)
        {
            var vm = ViewModel;
            if (vm?.GamingOverlayCanvasGroupId is { Length: > 0 } groupId)
            {
                vm.SetGamingOverlayGroupOrientation(groupId, vertical: true);
            }
        }

        /// <summary>Switches the group being designed back to a horizontal (row) bar.</summary>
        private void MenuGroupHorizontal_Click(object sender, RoutedEventArgs e)
        {
            var vm = ViewModel;
            if (vm?.GamingOverlayCanvasGroupId is { Length: > 0 } groupId)
            {
                vm.SetGamingOverlayGroupOrientation(groupId, vertical: false);
            }
        }

        /// <summary>Makes the group being designed the bar the live overlay draws.</summary>
        private void MenuGroupSetActive_Click(object sender, RoutedEventArgs e)
        {
            var vm = ViewModel;
            if (vm?.GamingOverlayCanvasGroupId is { Length: > 0 } groupId)
            {
                vm.SetGamingOverlayActiveGroup(groupId);
            }
        }

        // ---------- Drag a module from the library onto the canvas ----------

        /// <summary>Clipboard format the module library uses while dragging a module.</summary>
        private const string ModuleSpecFormat = "IconGrid.ModuleSpec";

        private void DesignCanvas_DragOver(object sender, System.Windows.DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(ModuleSpecFormat)
                ? System.Windows.DragDropEffects.Copy
                : System.Windows.DragDropEffects.None;
            e.Handled = true;
        }

        private void DesignCanvas_Drop(object sender, System.Windows.DragEventArgs e)
        {
            if (e.Data.GetData(ModuleSpecFormat) is string spec)
            {
                ModuleDropped?.Invoke(spec);
            }

            e.Handled = true;
        }

        // ---------- Move a group's bar on the canvas ----------

        private string? _canvasDragGroupId;
        private System.Windows.FrameworkElement? _canvasDragSurface;
        private System.Windows.UIElement? _canvasDragContainer;
        private System.Windows.Point _canvasDragStart;
        private double _canvasDragOriginX;
        private double _canvasDragOriginY;
        private double _canvasDragDeltaX;
        private double _canvasDragDeltaY;
        private bool _canvasDragging;

        /// <summary>
        /// A bar can be moved when its group is selected in the layer list (the requirement: move a
        /// selected layer/group). Clicking another bar selects that group instead of dragging it.
        /// The pointer is read in canvas coordinates, so the drag stays correct at any zoom level.
        /// </summary>
        private void CanvasBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not System.Windows.FrameworkElement { Tag: string groupId } surface)
            {
                return;
            }

            var vm = ViewModel;
            if (vm == null)
            {
                return;
            }

            if (!string.Equals(vm.GamingOverlayCanvasGroupId, groupId, StringComparison.Ordinal))
            {
                GroupSelectionRequested?.Invoke(groupId);
                e.Handled = true;
                return;
            }

            var group = vm.GamingOverlayGroups.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, groupId, StringComparison.Ordinal));

            if (group == null)
            {
                return;
            }

            _canvasDragGroupId = groupId;
            _canvasDragSurface = surface;
            _canvasDragContainer = FindAncestor(surface, typeof(System.Windows.Controls.ContentPresenter)) as System.Windows.UIElement;
            _canvasDragStart = e.GetPosition(DesignCanvas);
            _canvasDragOriginX = group.X;
            _canvasDragOriginY = group.Y;
            _canvasDragDeltaX = 0;
            _canvasDragDeltaY = 0;
            _canvasDragging = false;
            surface.CaptureMouse();
            e.Handled = true;
        }

        private void CanvasBar_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_canvasDragGroupId == null || e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            var position = e.GetPosition(DesignCanvas);
            _canvasDragDeltaX = position.X - _canvasDragStart.X;
            _canvasDragDeltaY = position.Y - _canvasDragStart.Y;

            if (!_canvasDragging &&
                Math.Abs(_canvasDragDeltaX) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(_canvasDragDeltaY) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            _canvasDragging = true;

            if (_canvasDragContainer != null)
            {
                _canvasDragContainer.RenderTransform =
                    new System.Windows.Media.TranslateTransform(_canvasDragDeltaX, _canvasDragDeltaY);
            }

            e.Handled = true;
        }

        private void CanvasBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var groupId = _canvasDragGroupId;
            var wasDragging = _canvasDragging;
            var deltaX = _canvasDragDeltaX;
            var deltaY = _canvasDragDeltaY;

            _canvasDragSurface?.ReleaseMouseCapture();
            _canvasDragGroupId = null;
            _canvasDragSurface = null;
            _canvasDragging = false;

            if (_canvasDragContainer != null)
            {
                _canvasDragContainer.RenderTransform = null;
                _canvasDragContainer = null;
            }

            if (groupId == null || !wasDragging)
            {
                return;
            }

            ViewModel?.SetGamingOverlayGroupPosition(
                groupId,
                _canvasDragOriginX + deltaX,
                _canvasDragOriginY + deltaY,
                commit: true);

            e.Handled = true;
        }

        private static System.Windows.DependencyObject? FindAncestor(System.Windows.DependencyObject source, Type type)
        {
            var current = source;
            while (current != null)
            {
                if (type.IsInstanceOfType(current))
                {
                    return current;
                }

                current = System.Windows.Media.VisualTreeHelper.GetParent(current);
            }

            return null;
        }

        // ---------- Floating tool rail ----------

        private double _toolRailLeft = 12;
        private double _toolRailTop = 86;

        private void ToolRailGrip_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
        {
            var maxLeft = Math.Max(0, ToolRailLayer.ActualWidth - ToolRail.ActualWidth);
            var maxTop = Math.Max(0, ToolRailLayer.ActualHeight - ToolRail.ActualHeight);

            _toolRailLeft = Math.Clamp(_toolRailLeft + e.HorizontalChange, 0, maxLeft);
            _toolRailTop = Math.Clamp(_toolRailTop + e.VerticalChange, 0, maxTop);

            System.Windows.Controls.Canvas.SetLeft(ToolRail, _toolRailLeft);
            System.Windows.Controls.Canvas.SetTop(ToolRail, _toolRailTop);
        }

        private void ToolRailGrip_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            _toolRailLeft = 12;
            _toolRailTop = 86;
            System.Windows.Controls.Canvas.SetLeft(ToolRail, _toolRailLeft);
            System.Windows.Controls.Canvas.SetTop(ToolRail, _toolRailTop);
        }

        private bool _toolRailHorizontal;

        private void ToolRailOrientation_Click(object sender, RoutedEventArgs e)
        {
            _toolRailHorizontal = !_toolRailHorizontal;
            ApplyToolRailOrientation();
        }

        /// <summary>Switches the tool rail between the vertical and horizontal layout.</summary>
        private void ApplyToolRailOrientation()
        {
            if (_toolRailHorizontal)
            {
                ToolRail.Width = double.NaN;
                ToolRail.Padding = new Thickness(6, 4, 6, 4);
                ToolRailPanel.Orientation = System.Windows.Controls.Orientation.Horizontal;
                ToolRailOrientationButton.Content = "⇅";
            }
            else
            {
                ToolRail.Width = 56;
                ToolRail.Padding = new Thickness(5, 4, 5, 4);
                ToolRailPanel.Orientation = System.Windows.Controls.Orientation.Vertical;
                ToolRailOrientationButton.Content = "⇄";
            }

            foreach (var child in ToolRailPanel.Children)
            {
                if (child is not System.Windows.Shapes.Rectangle { Tag: "separator" } separator)
                {
                    continue;
                }

                if (_toolRailHorizontal)
                {
                    separator.Width = 1;
                    separator.Height = 24;
                    separator.Margin = new Thickness(8, 0, 8, 0);
                    separator.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
                    separator.VerticalAlignment = VerticalAlignment.Center;
                }
                else
                {
                    separator.Width = double.NaN;
                    separator.Height = 1;
                    separator.Margin = new Thickness(2, 2, 2, 8);
                    separator.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
                    separator.VerticalAlignment = System.Windows.VerticalAlignment.Stretch;
                }
            }

            // Keep the rail inside the canvas after its size changed.
            var maxLeft = Math.Max(0, ToolRailLayer.ActualWidth - ToolRail.ActualWidth);
            var maxTop = Math.Max(0, ToolRailLayer.ActualHeight - ToolRail.ActualHeight);
            _toolRailLeft = Math.Clamp(_toolRailLeft, 0, maxLeft);
            _toolRailTop = Math.Clamp(_toolRailTop, 0, maxTop);
            System.Windows.Controls.Canvas.SetLeft(ToolRail, _toolRailLeft);
            System.Windows.Controls.Canvas.SetTop(ToolRail, _toolRailTop);
        }

        private void ResetBlueprint_Click(object sender, RoutedEventArgs e)
        {
            ViewModel?.ResetGamingOverlayBlueprint();
        }

        // ---------- Canvas zoom (50-300 %) ----------

        private const double MinZoom = 0.5;
        private const double MaxZoom = 3.0;
        private const double ZoomStep = 0.25;
        private const double WheelZoomStep = 0.1;

        private double _zoom = 1.0;
        private System.Windows.Window? _hostWindow;

        private void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomBy(ZoomStep);

        private void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomBy(-ZoomStep);

        private void ZoomReset_Click(object sender, RoutedEventArgs e) => SetZoom(1.0);

        private void ZoomBy(double delta) => SetZoom(_zoom + delta);

        /// <summary>
        /// Scales the canvas with its LayoutTransform (50-300 %) so the scroll viewer gets
        /// scrollbars instead of squeezing the bars. Only the existing transform is updated, so no
        /// new transform is allocated on each step. The zoom is view state and is not persisted.
        /// </summary>
        private void SetZoom(double zoom)
        {
            zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
            if (Math.Abs(zoom - _zoom) < 0.001)
            {
                return;
            }

            _zoom = zoom;
            CanvasZoomTransform.ScaleX = _zoom;
            CanvasZoomTransform.ScaleY = _zoom;
            UpdateZoomUi();
        }

        private void UpdateZoomUi()
        {
            if (ZoomLevelButton != null)
            {
                ZoomLevelButton.Content = $"{Math.Round(_zoom * 100)} %";
            }

            if (ZoomInButton != null)
            {
                ZoomInButton.IsEnabled = _zoom < MaxZoom - 0.001;
            }

            if (ZoomOutButton != null)
            {
                ZoomOutButton.IsEnabled = _zoom > MinZoom + 0.001;
            }
        }

        /// <summary>
        /// The wheel over the work area zooms the canvas (Ctrl+wheel works the same way). The
        /// canvas is panned with the scrollbars instead, so the wheel never gets swallowed by a
        /// scroll that would be invisible at 100 % zoom.
        /// </summary>
        private void Viewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            ZoomBy(e.Delta > 0 ? WheelZoomStep : -WheelZoomStep);
            e.Handled = true;
        }

        // Ctrl+plus / Ctrl+minus / Ctrl+0 work wherever the focus is inside the settings window, so
        // the shortcuts also fire while the user is typing in the properties panel.
        private void Viewport_Loaded(object sender, RoutedEventArgs e)
        {
            _hostWindow = System.Windows.Window.GetWindow(this);
            if (_hostWindow != null)
            {
                _hostWindow.PreviewKeyDown += HostWindow_PreviewKeyDown;
            }

            UpdateZoomUi();
        }

        private void Viewport_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_hostWindow == null)
            {
                return;
            }

            _hostWindow.PreviewKeyDown -= HostWindow_PreviewKeyDown;
            _hostWindow = null;
        }

        private void HostWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control)
            {
                return;
            }

            switch (e.Key)
            {
                case Key.OemPlus:
                case Key.Add:
                    ZoomBy(ZoomStep);
                    e.Handled = true;
                    break;
                case Key.OemMinus:
                case Key.Subtract:
                    ZoomBy(-ZoomStep);
                    e.Handled = true;
                    break;
                case Key.D0:
                case Key.NumPad0:
                    SetZoom(1.0);
                    e.Handled = true;
                    break;
            }
        }
    }
}
