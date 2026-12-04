using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;
using System.Drawing;
using System.Windows.Threading;
using IconGrid.Helpers;
using IconGrid.Helpers.Hardware;
using IconGrid.Helpers.Settings;
using IconGrid.Models;
using IconGrid.ViewModels;
using IconGrid.ViewModels.Launcher;
using Microsoft.VisualBasic;
using Microsoft.Win32;
using RadioButton = System.Windows.Controls.RadioButton;
using Forms = System.Windows.Forms;

namespace IconGrid.Views.Launcher
{
    public partial class MainWindow
    {
        private void ChangeIconFromPackMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem menuItem || menuItem.DataContext is not LauncherItem item)
                return;

            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose icon from custom pack",
                Filter = "Icon and image files (*.ico;*.png;*.jpg)|*.ico;*.png;*.jpg|All files (*.*)|*.*",
                Multiselect = false,
                CheckFileExists = true,
                InitialDirectory = Directory.Exists(_viewModel.IconPackFolder)
                    ? _viewModel.IconPackFolder
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
            };

            if (dialog.ShowDialog(this) == true)
            {
                _viewModel.UpdateItemIcon(item, dialog.FileName, 0);
            }
        }

        private void MoreButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            _settingsWindowCoordinator.Show(
                this,
                _viewModel,
                value => _skipSavingLocation = value,
                LogTrace);
        }

        private void ArrangeNowButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            ArrangeWindowsFromPreset(_viewModel.LayoutPreset);
        }

        private void SaveLayoutAsButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            PromptAndSaveLayout();
        }

        private void SaveLayoutAsMenuItem_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            PromptAndSaveLayout();
        }

        internal void PromptAndSaveLayout()
        {
            _layoutMenuController?.PromptAndSaveLayout();
        }

        private void CloseLayoutsButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            _viewModel.IsLayoutsOpen = false;
        }

        private void CloseHelpButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            _viewModel.IsHelpOpen = false;
        }

        private void MonitorLayoutCloseButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            _viewModel.IsMonitorLayoutOpen = false;
        }

        private void MonitorLayoutResetButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            _viewModel.MonitorPingToNetGap = 4;
            _viewModel.MonitorNetToDownloadGap = 4;
            _viewModel.MonitorDownloadToUploadGap = 4;
            _viewModel.MonitorUploadToCpuGap = 4;
            _viewModel.MonitorCpuToGpuGap = 4;
        }

        private void LayoutPresetButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.Button button || button.ContextMenu == null) return;

            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            button.ContextMenu.IsOpen = true;
        }

        private void LogoButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            _viewModel.IsSettingsOpen = false;
            _viewModel.IsLayoutsOpen = false;
            ArrangeWindowsFromPreset(_viewModel.LayoutPreset);
        }

        private void LayoutPresetMenuItem_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            _layoutMenuController?.LayoutPresetMenuItem_Click(sender, e);
        }

        private void LayoutSlotButton_Click(object sender, RoutedEventArgs e)
        {
            _layoutMenuController?.LayoutSlotButton_Click(sender, e);
        }

        private void LayoutLinkButton_Click(object sender, RoutedEventArgs e)
        {
            _layoutMenuController?.LayoutLinkButton_Click(sender, e);
        }

        private void LayoutContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.ContextMenu menu) return;
            _layoutMenuController?.PopulateLayoutMenu(menu.Items);
            _layoutMenuController?.UpdateLayoutMenuChecks(menu.Items);

            // Append the FPS agent reset entry to the IconGrid-logo context menu.
            // This menu opens from LauncherLogoArea.xaml — the small IconGrid logo button in the
            // top bar, just before the monitor row. The reset is useful when IconGrid started after
            // a game was already running (agent didn't see the launch) or when the agent is stuck
            // on a stale target.
            menu.Items.Add(new System.Windows.Controls.Separator());
            var resetFps = new System.Windows.Controls.MenuItem
            {
                Header = _viewModel.ResetFpsAgentMenuLabel
            };
            DevInspector.SetMetadata(resetFps, "Reset FPS agent menu item → Views/MainWindow.xaml (LogoMenuResetFpsAgent_Click)");
            resetFps.Click += LogoMenuResetFpsAgent_Click;
            menu.Items.Add(resetFps);
        }

        private async void LogoMenuResetFpsAgent_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // The reset is routed through the elevated monitor agent and waits
                // for its acknowledgement, so it must not run on the UI thread.
                var resetDone = await Task.Run(() => _viewModel.ResetFpsAgent());
                var message = resetDone
                    ? _viewModel.ResetFpsAgentSuccessMessage
                    : _viewModel.ResetFpsAgentNoAgentMessage;
                System.Windows.MessageBox.Show(
                    this,
                    message,
                    "IconGrid",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    this,
                    $"{_viewModel.ResetFpsAgentFailedMessage} {ex.Message}",
                    "IconGrid",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void LayoutsPageMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.ContextMenu menu) return;
            _layoutMenuController?.PopulateLayoutMenu(menu.Items);
            _layoutMenuController?.UpdateLayoutMenuChecks(menu.Items);
        }

        private void RenameLayoutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            _layoutMenuController?.RenameLayoutMenuItem_Click(sender, e);
        }

        private void DeleteLayoutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            _layoutMenuController?.DeleteLayoutMenuItem_Click(sender, e);
        }
    }
}
