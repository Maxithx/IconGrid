using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using IconGrid.ViewModels;

namespace IconGrid.Views
{
    public partial class ResourceMonitorPage : System.Windows.Controls.UserControl
    {
        private bool _isReady;

        public ResourceMonitorPage()
        {
            InitializeComponent();
            Loaded += ResourceMonitorPage_Loaded;
            Unloaded += ResourceMonitorPage_Unloaded;
        }

        private void ResourceMonitorPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel viewModel)
            {
                viewModel.ResourceMonitor.Start();
            }

            // Named fields are only guaranteed wired once loading has finished; the ToggleButton
            // IsChecked values raise Checked/Unchecked during InitializeComponent, so those early
            // callbacks must be ignored (the XAML already holds the expanded row heights).
            _isReady = true;
        }

        private void ResourceMonitorPage_Unloaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel viewModel)
            {
                viewModel.ResourceMonitor.Stop();
            }
        }

        private void DiskProcessesToggle_Toggled(object sender, RoutedEventArgs e) => RecomputeDiskPanes();

        private void VolumesToggle_Toggled(object sender, RoutedEventArgs e) => RecomputeDiskPanes();

        private void WriteTotalsToggle_Toggled(object sender, RoutedEventArgs e) => RecomputeDiskPanes();

        private void NetworkProcessesToggle_Toggled(object sender, RoutedEventArgs e) => RecomputeNetworkPanes();

        private void ConnectionsToggle_Toggled(object sender, RoutedEventArgs e) => RecomputeNetworkPanes();

        /// <summary>
        /// Lays out the three Disk panes (processes, volumes, write history) from the current
        /// expand state. A collapsed pane shrinks to its header, but its dividers stay in place so
        /// the remaining panes can still be resized against each other.
        /// </summary>
        private void RecomputeDiskPanes()
        {
            if (!_isReady)
            {
                return;
            }

            ApplyCard(DiskPanesGrid, 0, DiskProcessesCardGrid, DiskProcessesToggle, 3);
            ApplyCard(DiskPanesGrid, 2, VolumesCardGrid, VolumesToggle, 2);
            ApplyCard(DiskPanesGrid, 4, WriteTotalsCardGrid, WriteTotalsToggle, 3);

            var expanded = ExpandedPaneRows(DiskPanesGrid,
                (0, DiskProcessesToggle), (2, VolumesToggle), (4, WriteTotalsToggle));
            SetSplitter(DiskPanesGrid, 1, DiskProcessesToggle, VolumesToggle, expanded);
            SetSplitter(DiskPanesGrid, 3, VolumesToggle, WriteTotalsToggle, expanded);
        }

        private void RecomputeNetworkPanes()
        {
            if (!_isReady)
            {
                return;
            }

            ApplyCard(NetworkPanesGrid, 0, NetworkProcessesCardGrid, NetworkProcessesToggle, 3);
            ApplyCard(NetworkPanesGrid, 2, ConnectionsCardGrid, ConnectionsToggle, 1);

            var expanded = ExpandedPaneRows(NetworkPanesGrid,
                (0, NetworkProcessesToggle), (2, ConnectionsToggle));
            SetSplitter(NetworkPanesGrid, 1, NetworkProcessesToggle, ConnectionsToggle, expanded);
        }

        /// <summary>Pane rows whose toggle is checked, in row order (0 = first pane).</summary>
        private static int[] ExpandedPaneRows(Grid panesGrid, params (int Row, ToggleButton Toggle)[] panes)
        {
            if (panesGrid is null)
            {
                return Array.Empty<int>();
            }

            var rows = new System.Collections.Generic.List<int>(panes.Length);
            foreach (var pane in panes)
            {
                if (pane.Toggle?.IsChecked == true)
                {
                    rows.Add(pane.Row);
                }
            }

            rows.Sort();
            return rows.ToArray();
        }

        /// <summary>Expands/collapses one pane: its pane row and content rows switch between star and auto.</summary>
        private static void ApplyCard(Grid panesGrid, int paneRow, Grid cardGrid, ToggleButton toggle, int starRow)
        {
            if (panesGrid is null || cardGrid is null || toggle is null)
            {
                return;
            }

            var expanded = toggle.IsChecked == true;
            var lastRow = cardGrid.RowDefinitions.Count - 1;

            // Collapse every content row (the title stays in row 0). Expanded: the list row fills
            // the remaining space (star) and all other content rows size to their content (auto).
            for (var row = 1; row <= lastRow; row++)
            {
                cardGrid.RowDefinitions[row].Height = !expanded
                    ? new GridLength(0)
                    : row == starRow ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            }

            panesGrid.RowDefinitions[paneRow].Height = expanded
                ? new GridLength(1, GridUnitType.Star)
                : GridLength.Auto;
        }

        /// <summary>Expanded pane rows a splitter should resize when a neighbour is collapsed.</summary>
        private sealed class SplitterContext
        {
            public int[] ExpandedRows = Array.Empty<int>();
        }

        /// <summary>
        /// Keeps the drag divider visible between two panes, and makes it draggable even when the
        /// pane in between is collapsed: a collapsed pane is an Auto row (header only), and the
        /// default GridSplitter would resize that row instead of the two visible panes, so the
        /// drag is handled here and the delta is shared between the visible panes.
        /// </summary>
        private static void SetSplitter(Grid panesGrid, int splitterRow, ToggleButton first,
            ToggleButton second, int[] expandedRows)
        {
            if (panesGrid is null || first is null || second is null)
            {
                return;
            }

            // Always reserve the divider row (8 px) instead of hiding it.
            panesGrid.RowDefinitions[splitterRow].Height = new GridLength(8);

            var splitter = panesGrid.Children
                .OfType<GridSplitter>()
                .FirstOrDefault(candidate => Grid.GetRow(candidate) == splitterRow);
            if (splitter == null)
            {
                return;
            }

            if (splitter.Tag is not SplitterContext context)
            {
                context = new SplitterContext();
                splitter.Tag = context;
                splitter.DragDelta += Splitter_DragDelta;
            }

            var bothExpanded = first.IsChecked == true && second.IsChecked == true;
            var visibleCount = expandedRows?.Length ?? 0;

            // Two or more visible panes: always draggable. When both neighbours are expanded the
            // default GridSplitter behaviour is correct; otherwise our handler takes over.
            var draggable = visibleCount >= 2;
            splitter.IsEnabled = draggable;
            context.ExpandedRows = bothExpanded || !draggable ? Array.Empty<int>() : expandedRows!;
            splitter.Cursor = draggable
                ? System.Windows.Input.Cursors.SizeNS
                : System.Windows.Input.Cursors.Arrow;
        }

        /// <summary>
        /// Custom drag: shares the vertical delta between the two visible panes so a collapsed
        /// (Auto) pane is never resized. Marks the event handled to keep GridSplitter's own
        /// PreviousAndNext logic from touching the collapsed row.
        /// </summary>
        private static void Splitter_DragDelta(object sender, DragDeltaEventArgs e)
        {
            if (sender is not GridSplitter splitter || splitter.Tag is not SplitterContext context)
            {
                return;
            }

            var rows = context.ExpandedRows;
            if (rows.Length < 2 || splitter.Parent is not Grid grid)
            {
                return;
            }

            var splitterRow = Grid.GetRow(splitter);
            var upper = -1;
            foreach (var row in rows)
            {
                if (row < splitterRow)
                {
                    upper = row;
                }
            }

            var lower = -1;
            foreach (var row in rows)
            {
                if (row > splitterRow)
                {
                    lower = row;
                    break;
                }
            }

            // A splitter at the very top/bottom of the visible stack still resizes the visible pair.
            if (upper < 0)
            {
                upper = rows[0];
            }

            if (lower < 0)
            {
                lower = rows[rows.Length - 1];
            }

            if (upper == lower)
            {
                return;
            }

            e.Handled = true;

            // GridSplitter's own OnDragDelta runs before this instance handler (class handlers
            // first). It may have given the collapsed neighbour row a fixed height; restore the
            // Auto sizing so the header stays a header.
            RestoreCollapsedAdjacentRow(grid, splitterRow - 1, rows);
            RestoreCollapsedAdjacentRow(grid, splitterRow + 1, rows);

            var upperDefinition = grid.RowDefinitions[upper];
            var lowerDefinition = grid.RowDefinitions[lower];
            const double minimumPaneHeight = 60;
            var upperMinimum = Math.Max(upperDefinition.MinHeight, minimumPaneHeight);
            var lowerMinimum = Math.Max(lowerDefinition.MinHeight, minimumPaneHeight);

            var total = upperDefinition.ActualHeight + lowerDefinition.ActualHeight;
            if (total <= upperMinimum + lowerMinimum)
            {
                return;
            }

            var upperHeight = Math.Clamp(
                upperDefinition.ActualHeight + e.VerticalChange,
                upperMinimum,
                total - lowerMinimum);

            upperDefinition.Height = new GridLength(upperHeight);
            lowerDefinition.Height = new GridLength(total - upperHeight);
        }

        /// <summary>
        /// Puts a collapsed (not expanded) neighbour row back to Auto sizing after the default
        /// GridSplitter resize touched it, so the pane stays a header instead of growing.
        /// </summary>
        private static void RestoreCollapsedAdjacentRow(Grid grid, int row, int[] expandedRows)
        {
            if (row < 0 || row >= grid.RowDefinitions.Count)
            {
                return;
            }

            if (Array.IndexOf(expandedRows, row) < 0)
            {
                grid.RowDefinitions[row].Height = GridLength.Auto;
            }
        }
    }
}

