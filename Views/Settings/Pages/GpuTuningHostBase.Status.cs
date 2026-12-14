using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using IconGrid.Helpers;
using IconGrid.Helpers.Hardware;
using IconGrid.Helpers.Settings;
using Newtonsoft.Json;

namespace IconGrid.Views;

public partial class GpuTuningHostBase
{
    // Live tuning status and the Afterburner/driver shortcut buttons.

    private void RefreshGpuUndervoltStatus()
    {
        var viewModel = ResolveViewModel();
        if (viewModel == null)
        {
            return;
        }

        try
        {
            var statePath = System.IO.Path.Combine(
                new ConfigManager().BaseDirectory,
                "gpu-power-saving-state.json");

            if (!System.IO.File.Exists(statePath))
            {
                GpuUndervoltStatusText = viewModel.GpuUndervoltStatusInactive;
                return;
            }

            var state = JsonConvert.DeserializeObject<GpuPowerSavingState>(
                System.IO.File.ReadAllText(statePath));

            if (state == null)
            {
                GpuUndervoltStatusText = viewModel.GpuUndervoltStatusInactive;
                return;
            }

            if (!state.Available)
            {
                GpuUndervoltStatusText = viewModel.GpuUndervoltStatusUnavailable;
                return;
            }

            var header = state.UndervoltActive
                ? viewModel.GpuUndervoltStatusActive
                : viewModel.GpuUndervoltStatusInactive;

            var profile = state.AfterburnerProfile > 0 ? state.AfterburnerProfile.ToString() : "–";
            var details = string.Format(
                viewModel.GpuUndervoltStatusFormat,
                profile,
                state.SmClockMhz.ToString(),
                state.CurrentTempC,
                System.Math.Round(state.PowerDrawMw / 1000.0),
                state.FanPercent,
                state.TempTargetC);

            GpuUndervoltStatusText = header + System.Environment.NewLine + details;
            RefreshHotspot(viewModel);
        }
        catch
        {
            // Best-effort status display; a failed read must never break the page.
        }
    }

    protected void OpenAfterburnerDownload_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://www.msi.com/Landing/afterburner",
                UseShellExecute = true
            });
        }
        catch
        {
            // Opening the vendor page is best-effort; never break the hardware page.
        }
    }

    protected void OpenAmdChipsetDrivers_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://www.amd.com/en/support/download/drivers.html",
                UseShellExecute = true
            });
        }
        catch
        {
            // Opening the vendor page is best-effort; never break the hardware page.
        }
    }

    /// <summary>
    /// Opens the ASUS Armoury Crate page. On ASUS laptops Armoury Crate is the only vendor tool
    /// that exposes fan curves and EC values, which LibreHardwareMonitor/NVML cannot read.
    /// </summary>
    protected void OpenArmouryCrate_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://www.asus.com/campaign/armoury-crate/",
                UseShellExecute = true
            });
        }
        catch
        {
            // Opening the vendor page is best-effort; never break the hardware page.
        }
    }


    protected void SearchBoardButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        var manufacturer = Overview.Board.Manufacturer;
        var model = Overview.Board.Model;

        if (string.IsNullOrWhiteSpace(manufacturer) || manufacturer == "--")
        {
            manufacturer = string.Empty;
        }

        if (string.IsNullOrWhiteSpace(model) || model == "--")
        {
            model = "motherboard";
        }

        var searchQuery = Uri.EscapeDataString($"{manufacturer} {model}");
        var url = $"https://www.google.com/search?q={searchQuery}";
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"HardwarePage failed to open search URL: {ex}");
        }
    }

}
