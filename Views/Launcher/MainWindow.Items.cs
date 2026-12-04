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
        private void IconScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            // Ensure ScrollableHeight updates promptly when content size changes.
            if (sender is ScrollViewer sv)
            {
                sv.InvalidateMeasure();
            }
        }

        private void Window_DragOver(object sender, System.Windows.DragEventArgs e)
        {
            _dragDropHelper?.HandleWindowDragOver(sender, e);
        }

        private void Window_Drop(object sender, System.Windows.DragEventArgs e)
        {
            _dragDropHelper?.HandleWindowDrop(sender, e);
        }

        private void IdleHideButton_Click(object sender, RoutedEventArgs e)
        {
            _windowModeController?.ToggleManualHide();
        }

        // WPF DragEventArgs (fully-qualified to avoid ambiguity with WinForms)
        private void ItemsControl_DragOver(object sender, System.Windows.DragEventArgs e)
        {
            _dragDropHelper?.HandleItemsControlDragOver(sender, e);
        }

        private void ItemsControl_Drop(object sender, System.Windows.DragEventArgs e)
        {
            _dragDropHelper?.HandleItemsControlDrop(sender, e);
        }

        private void LauncherItem_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _dragDropHelper?.HandleLauncherItemPreviewMouseLeftButtonDown(sender, e);
        }

        private void LauncherItem_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _dragDropHelper?.HandleLauncherItemPreviewMouseMove(sender, e);
        }

        private void LauncherItem_DragOver(object sender, System.Windows.DragEventArgs e)
        {
            _dragDropHelper?.HandleLauncherItemDragOver(sender, e);
        }

        private void LauncherItem_Drop(object sender, System.Windows.DragEventArgs e)
        {
            _dragDropHelper?.HandleLauncherItemDrop(sender, e);
        }

        private void RenameMenuItem_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem menuItem || menuItem.DataContext is not LauncherItem item)
                return;

            _shortcutActions?.RenameItem(item);
        }

        private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _windowModeController?.HandleMouseLeave();
        }

        private void Window_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _windowModeController?.HandleMouseEnter();
        }

        private void AutoHideTimer_Tick(object? sender, EventArgs e)
        {
            _windowModeController?.HandleAutoHideTick();
        }

        private string ShowInputBox(string prompt, string title, string defaultValue)
        {
            // Midlertidig ? kan senere erstattes af en rigtig WPF-dialog
            return Microsoft.VisualBasic.Interaction.InputBox(prompt, title, defaultValue);
        }

        private void RemoveItemMenuItem_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem menuItem || menuItem.DataContext is not LauncherItem item)
                return;

            _shortcutActions?.RemoveItem(item);
        }

        private void LauncherItemButton_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is not System.Windows.Controls.Button button || button.DataContext is not LauncherItem item)
                return;

            e.Handled = true;
            _shortcutActions?.LaunchItem(item);
        }

        private void OpenItemMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem menuItem || menuItem.DataContext is not LauncherItem item)
                return;

            _shortcutActions?.OpenItem(item);
        }

        private void RunAsAdminMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem menuItem || menuItem.DataContext is not LauncherItem item)
                return;

            _shortcutActions?.RunAsAdmin(item);
        }

        private void OpenLocationMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem menuItem || menuItem.DataContext is not LauncherItem item)
                return;

            _shortcutActions?.OpenLocation(item);
        }

        private void CopyPathMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem menuItem || menuItem.DataContext is not LauncherItem item)
                return;

            _shortcutActions?.CopyPath(item);
        }

        private void ChangeIconMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem menuItem || menuItem.DataContext is not LauncherItem item)
                return;

            _shortcutActions?.ChangeIcon(item, menuItem.Tag as string);
        }

        private void ResetIconMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem menuItem || menuItem.DataContext is not LauncherItem item)
                return;

            _shortcutActions?.ResetIcon(item);
        }

        private void AddShortcutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            _shortcutActions?.AddShortcut();
        }

        private void AddPowerShellCustomMenuItem_Click(object sender, RoutedEventArgs e)
        {
            _shortcutActions?.AddPowerShellCustom();
        }

        private void AddWindowsShortcutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem mi || mi.Tag is not LauncherShortcutActions.WindowsShortcutTemplate template)
                return;

            _shortcutActions?.AddWindowsShortcut(template);
        }

        private void AddPowerShellPresetMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not System.Windows.Controls.MenuItem mi || mi.Tag is not string args)
                return;

            var label = mi.Header?.ToString() ?? "PowerShell";
            _shortcutActions?.AddPowerShellPreset(args, label);
        }

        private void AddAllWindowsShortcutsMenuItem_Click(object sender, RoutedEventArgs e)
        {
            _shortcutActions?.AddAllWindowsShortcuts();
        }

        private void ContentArea_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (IsOverLauncherTile(e.OriginalSource as DependencyObject))
            {
                return;
            }

            var menu = new System.Windows.Controls.ContextMenu();
            DevInspector.SetMetadata(menu, "Icon grid context menu → Views/MainWindow.xaml (ContentArea_ContextMenuOpening)");

            string AddShortcutText() => LocalizationHelper.Get(_viewModel.Language, "AddShortcut");
            string AddPowerShellText() => LocalizationHelper.Get(_viewModel.Language, "AddPowerShellShortcut");
            string CustomText() => LocalizationHelper.Get(_viewModel.Language, "Custom");
            string AddWindowsText() => LocalizationHelper.Get(_viewModel.Language, "AddWindowsShortcut");
            string AddAllText() => LocalizationHelper.Get(_viewModel.Language, "AddAll");
            string ClearCategoryText() => LocalizationHelper.Get(_viewModel.Language, "ClearCategory");
            string ClearCategoryConfirmText() => LocalizationHelper.Get(_viewModel.Language, "ClearCategoryConfirm");

            var addShortcut = new System.Windows.Controls.MenuItem { Header = AddShortcutText() };
            DevInspector.SetMetadata(addShortcut, "Add shortcut menu item → Views/MainWindow.xaml (AddShortcutMenuItem_Click)");
            addShortcut.Click += AddShortcutMenuItem_Click;
            menu.Items.Add(addShortcut);

            var psMenu = new System.Windows.Controls.MenuItem { Header = AddPowerShellText() };
            DevInspector.SetMetadata(psMenu, "Add PowerShell submenu → Views/MainWindow.xaml (AddPowerShellCustomMenuItem_Click)");
            var customPs = new System.Windows.Controls.MenuItem { Header = CustomText() };
            DevInspector.SetMetadata(customPs, "Custom PowerShell menu item → Views/MainWindow.xaml (AddPowerShellCustomMenuItem_Click)");
            customPs.Click += AddPowerShellCustomMenuItem_Click;
            psMenu.Items.Add(customPs);

            menu.Items.Add(psMenu);
            menu.Items.Add(new Separator());

            if (_shortcutActions?.WindowsShortcuts.Any() == true)
            {
                var winMenu = new System.Windows.Controls.MenuItem { Header = AddWindowsText() };
                DevInspector.SetMetadata(winMenu, "Add Windows shortcuts submenu → Views/MainWindow.xaml (AddWindowsShortcutMenuItem_Click)");
                var addAll = new System.Windows.Controls.MenuItem { Header = AddAllText() };
                DevInspector.SetMetadata(addAll, "Add all Windows shortcuts menu item → Views/MainWindow.xaml (AddAllWindowsShortcutsMenuItem_Click)");
                addAll.Click += AddAllWindowsShortcutsMenuItem_Click;
                winMenu.Items.Add(addAll);
                winMenu.Items.Add(new Separator());

                foreach (var shortcut in _shortcutActions!.WindowsShortcuts)
                {
                    var item = new System.Windows.Controls.MenuItem
                    {
                        Header = shortcut.DisplayName,
                        Tag = shortcut
                    };
                    DevInspector.SetMetadata(item, $"Add Windows shortcut '{shortcut.DisplayName}' → Views/MainWindow.xaml (AddWindowsShortcutMenuItem_Click)");
                    item.Click += AddWindowsShortcutMenuItem_Click;
                    winMenu.Items.Add(item);
                }

                menu.Items.Add(winMenu);
            }

            menu.Items.Add(new Separator());

            var clearCategory = new System.Windows.Controls.MenuItem { Header = ClearCategoryText() };
            DevInspector.SetMetadata(clearCategory, "Clear category menu item → Views/MainWindow.xaml (Clear current category)");
            clearCategory.Click += (_, __) =>
            {
                if (string.IsNullOrWhiteSpace(_viewModel.SelectedTab))
                    return;

                var result = System.Windows.MessageBox.Show(
                    ClearCategoryConfirmText(),
                    ClearCategoryText(),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (result == MessageBoxResult.Yes)
                {
                    _viewModel.ClearCurrentCategory();
                }
            };
            menu.Items.Add(clearCategory);

            menu.IsOpen = true;
            e.Handled = true;
        }
    }
}
