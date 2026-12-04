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
        private void ShowGamingOverlay(GamingOverlayLayout layout)
        {
            _gamingOverlayWindowCoordinator.Show(this, _viewModel, layout);
        }

        private void OnGameLaunched()
        {
            LogTrace($"[GameFlow] GameLaunched: launcherBehavior={_viewModel.GameLauncherAutoBehavior} autoShowOverlay={_viewModel.AutoShowGamingOverlayOnGameStart}");
            // Apply the configured launcher behavior: 0=None, 1=AutoHide, 2=MinimizeToTaskbar.
            _windowModeController?.HideForGame(_viewModel.GameLauncherAutoBehavior);

            // Optionally show the gaming overlay at the chosen "Default position".
            if (_viewModel.AutoShowGamingOverlayOnGameStart)
            {
                ShowGamingOverlay(GamingOverlayLayout.Horizontal);
            }
        }

        /// <summary>
        /// Manual "Show gaming overlay" request from the Gaming overlay settings page.
        /// Deliberately does NOT call HideForGame or touch any game state, so the automatic
        /// show-on-game-start / close-on-game-exit pipeline stays exactly as configured.
        /// </summary>
        private void OnShowGamingOverlayRequested()
        {
            LogTrace("[GameFlow] Manual gaming overlay show requested from settings page");
            ShowGamingOverlay(GamingOverlayLayout.Horizontal);
        }

        private void OnGameExited()
        {
            LogTrace($"[GameFlow] GameExited: autoCloseOverlay={_viewModel.AutoCloseGamingOverlayOnGameEnd} gameHideActive={_windowModeController?.IsGameHideActive} hidden={_windowModeController?.IsHidden}");
            // Optionally close the gaming overlay when the game exits.
            if (_viewModel.AutoCloseGamingOverlayOnGameEnd)
            {
                _gamingOverlayWindowCoordinator.Close();
            }

            // ALWAYS restore the launcher when the game exits. Previously this
            // only happened via OnGamingOverlayClosed, so if the overlay was not
            // open at exit time (already closed manually, auto-close timing, etc.)
            // the launcher stayed in hide mode — a periodic "launcher never comes
            // back" bug. RestoreLauncherFromGame is safe to call unconditionally:
            // it clears the game-hide flag, un-minimizes, slides to visible if
            // hidden, and re-applies the configured idle-hide mode.
            _windowModeController?.RestoreLauncherFromGame();
        }

        private void OnGamingOverlayClosed()
        {
            // Never let a restore failure (e.g. the launcher being mid-animation or already
            // closing) escalate into the global dispatcher handler — that shuts down the whole
            // app, which is exactly the "pressing X on the overlay sometimes closes IconGrid"
            // report.
            try
            {
                LogTrace($"[GameFlow] GamingOverlayClosed: restoring the launcher.");
                _overlayClosedAtUtc = DateTime.UtcNow;
                _windowModeController?.RestoreLauncherFromGame();
                LogTrace($"[GameFlow] GamingOverlayClosed: launcher restored.");
            }
            catch (Exception ex)
            {
                LogTrace($"[GameFlow] GamingOverlayClosed: restore failed: {ex}");
            }
        }
    }
}
