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
        /// expand state. A collapsed pane shrinks to its header and the splitter next to it is
        /// hidden so the remaining panes take the freed space (Resource Monitor behaviour).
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
            SetSplitter(DiskPanesGrid, 1, DiskProcessesToggle, VolumesToggle);
            SetSplitter(DiskPanesGrid, 3, VolumesToggle, WriteTotalsToggle);
        }

        private void RecomputeNetworkPanes()
        {
            if (!_isReady)
            {
                return;
            }

            ApplyCard(NetworkPanesGrid, 0, NetworkProcessesCardGrid, NetworkProcessesToggle, 3);
            ApplyCard(NetworkPanesGrid, 2, ConnectionsCardGrid, ConnectionsToggle, 1);
            SetSplitter(NetworkPanesGrid, 1, NetworkProcessesToggle, ConnectionsToggle);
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

        /// <summary>Shows the splitter only when both neighbouring panes are expanded.</summary>
        private static void SetSplitter(Grid panesGrid, int splitterRow, ToggleButton first, ToggleButton second)
        {
            if (panesGrid is null || first is null || second is null)
            {
                return;
            }

            var bothExpanded = first.IsChecked == true && second.IsChecked == true;
            panesGrid.RowDefinitions[splitterRow].Height = bothExpanded ? new GridLength(8) : new GridLength(0);
        }
    }
}

