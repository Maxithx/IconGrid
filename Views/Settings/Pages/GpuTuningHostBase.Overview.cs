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
    // Page lifecycle and hardware overview behaviour shared by both pages.

    /// <summary>
    /// False for pages that do not render the GPU tuning UI. The shared refresh work
    /// (Afterburner profile scan + curve chart rebuild, once per second) is then skipped
    /// entirely instead of being computed for properties nobody binds to.
    /// </summary>
    protected virtual bool SupportsGpuTuning => true;

    /// <summary>
    /// Wires the shared behaviour (overview cache reuse, Loaded/Unloaded hooks and the
    /// live GPU status timer). Every derived page calls this from its constructor right
    /// after <c>InitializeComponent()</c>, because only the derived page owns the XAML.
    /// </summary>
    protected void InitializeGpuTuningHost()
    {
        // Reuse the overview from a previous visit (or the startup preload) so
        // the vendor logos can be visible during the very first layout pass
        // instead of waiting for WMI/LibreHardwareMonitor again.
        if (HardwareOverviewCache.Current is { } cachedOverview)
        {
            _overviewLoaded = true;
            Overview = cachedOverview;
        }

        Loaded += HardwarePage_Loaded;
        Unloaded += HardwarePage_Unloaded;
        DataContextChanged += (_, _) =>
        {
            if (!SupportsGpuTuning)
            {
                return;
            }

            RefreshAfterburnerProfiles();
            RefreshCurveChart();
        };
        _gpuUndervoltTimer.Tick += (_, _) => RefreshGpuUndervoltStatus();
        _gpuUndervoltTimer.Tick += (_, _) => RefreshCurveChart();
    }

    private async void HardwarePage_Loaded(object sender, System.Windows.RoutedEventArgs e)
    {
        // Keep this handler subscribed: the settings window reuses the page when
        // the user navigates away and back. Unsubscribing here meant the profile
        // drop-downs were never refreshed on the second visit (they appeared empty
        // after a trip into the game).
        try
        {
            if (!_overviewLoaded)
            {
                _overviewLoaded = true;
                var overview = await HardwareOverviewCache.GetOrLoadAsync();
                if (overview != null)
                {
                    Overview = overview;
                }
            }

            if (SupportsGpuTuning)
            {
                RefreshGpuUndervoltStatus();
                RefreshAfterburnerProfiles();
                RefreshCurveChart();
            }
        }
        catch (Exception ex)
        {
            // async void: anything escaping here reaches the global handler and shuts the
            // whole launcher down. A hardware/WMI hiccup on page load must never do that.
            IconGrid.Helpers.Logging.AppTrace.Write($"[{GetType().Name}] Loaded failed: {ex}");
        }
        finally
        {
            // The live GPU status must keep refreshing even when the overview load failed.
            if (SupportsGpuTuning)
            {
                _gpuUndervoltTimer.Start();
            }
        }
    }

    private void HardwarePage_Unloaded(object sender, System.Windows.RoutedEventArgs e)
    {
        _gpuUndervoltTimer.Stop();
    }

    /// <summary>
    /// Shows the GPU hot spot (the sensor the driver actually throttles on) and, when
    /// the opt-in alarm is enabled, a friendly warning that points at cooler contact.
    /// </summary>
    private void RefreshHotspot(IconGrid.ViewModels.MainViewModel viewModel)
    {
        try
        {
            var path = System.IO.Path.Combine(new ConfigManager().BaseDirectory, "monitor-state.json");

            // Shared memory first (the agent publishes live values there); the file is the
            // fallback for an older agent build.
            var json = MonitorStateChannel.TryReadJson(path);
            if (json == null)
            {
                FindHotspotSection()?.ShowNoData(viewModel);
                GpuUndervoltLiveVoltageText = viewModel.GpuUndervoltLiveVoltageNoData;
                return;
            }

            var snapshot = JsonConvert.DeserializeObject<HardwareMonitorSnapshot>(json);

            FindHotspotSection()?.Update(viewModel, snapshot);
            GpuUndervoltLiveVoltageText = !string.IsNullOrWhiteSpace(snapshot?.GpuVoltage)
                ? string.Format(viewModel.GpuUndervoltLiveVoltageFormat, snapshot!.GpuVoltage)
                : viewModel.GpuUndervoltLiveVoltageNoData;
        }
        catch
        {
            // The hot spot line is informational; never break the page over it.
        }
    }


}
