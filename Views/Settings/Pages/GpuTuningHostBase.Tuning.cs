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
    // GPU tuning behaviour: curve generation, Afterburner profiles and live status.

    private bool ConfirmProfileOverwrite(int profileNumber, bool isActiveProfile = false)
    {
        if (!_profilesByNumber.TryGetValue(profileNumber, out var existing) || existing.IsEmpty)
        {
            return true;
        }

        var viewModel = ResolveViewModel();
        var detail = viewModel?.GpuUndervoltOverwriteExisting ?? "an existing profile";
        if (_profileCurves.TryGetValue(profileNumber, out var curve) && curve.Count > 0)
        {
            var maxClock = (int)System.Math.Round(curve.Max(point => point.ClockMhz));
            var voltageMv = FindCurveVoltageAtClock(curve, maxClock, preferLowest: true);
            if (voltageMv.HasValue)
            {
                detail = $"{maxClock} MHz @ {FormatCurveVoltage(voltageMv.Value)}";
            }
        }

        var message = isActiveProfile
            ? string.Format(
                viewModel?.GpuTuningActiveOverwriteWarningFormat ??
                "Profile {0} is your active game profile ({1}). Applying tuning will overwrite it permanently. Continue?",
                profileNumber,
                detail)
            : string.Format(
                viewModel?.GpuUndervoltOverwriteWarningFormat ??
                "Profile {0} already contains {1}. It will be overwritten. Continue?",
                profileNumber,
                detail);

        var title = isActiveProfile
            ? viewModel?.GpuTuningActiveOverwriteWarningTitle ?? "Overwrite active profile?"
            : viewModel?.GpuUndervoltOverwriteWarningTitle ?? "Overwrite profile?";
        var owner = System.Windows.Window.GetWindow(this);
        var result = owner != null
            ? System.Windows.MessageBox.Show(
                owner,
                message,
                title,
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning,
                System.Windows.MessageBoxResult.No)
            : System.Windows.MessageBox.Show(
                message,
                title,
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning,
                System.Windows.MessageBoxResult.No);

        return result == System.Windows.MessageBoxResult.Yes;
    }

    /// <summary>
    /// The global Apply tuning button updates the currently active game profile,
    /// so slider changes can be applied without first using a row's Save/Overwrite
    /// button. When no profile is active it falls back to the IconGrid-reserved
    /// profile 9. The per-row buttons remain the way to write a specific slot.
    /// </summary>
    protected async void GpuTuningApply_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        var activeProfile = ResolveViewModel()?.GpuUndervoltGameProfile ?? 0;
        var isActiveProfile = activeProfile is >= 1 and <= 9;
        TargetProfileSlot = isActiveProfile ? activeProfile : 9;
        await GenerateCurveAsync(isActiveProfile);
    }

    protected async void GpuUndervoltGenerateCurve_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        await GenerateCurveAsync(applyToActiveProfile: false);
    }

    private async System.Threading.Tasks.Task GenerateCurveAsync(bool applyToActiveProfile)
    {
        try
        {
            var targetClock = (int)System.Math.Round(UndervoltTargetClockMhz);
            var generatedProfile = TargetProfileSlot is >= 1 and <= 9 ? TargetProfileSlot : 9;

            if (!ConfirmProfileOverwrite(generatedProfile, applyToActiveProfile))
            {
                return;
            }

            var requestPath = System.IO.Path.Combine(
                new ConfigManager().BaseDirectory,
                "gpu-undervolt-request.json");

            var targetVoltage = (int)System.Math.Round(UndervoltTargetVoltageMv);
            var targetPowerLimit = (int)System.Math.Round(UndervoltTargetPowerLimitPercent);

            var coreOffset = (int)System.Math.Round(UndervoltCoreOffsetMhz);
            var memoryOffset = (int)System.Math.Round(UndervoltMemoryOffsetMhz);

            var payload = JsonConvert.SerializeObject(new
            {
                targetClockMhz = targetClock,
                voltageMv = targetVoltage,
                powerLimitPercent = targetPowerLimit,
                coreOffsetMhz = coreOffset,
                memoryOffsetMhz = memoryOffset,
                profile = generatedProfile
            });

            System.IO.File.WriteAllText(requestPath, payload);

            var viewModel = ResolveViewModel();
            if (viewModel != null)
            {
                viewModel.GpuUndervoltGameProfile = generatedProfile;
                viewModel.GpuUndervoltTargetClockMhz = targetClock;
                viewModel.GpuUndervoltTargetVoltageMv = targetVoltage;
                viewModel.GpuUndervoltTargetPowerLimitPercent = targetPowerLimit;
                viewModel.GpuUndervoltCoreOffsetMhz = coreOffset;
                viewModel.GpuUndervoltMemoryOffsetMhz = memoryOffset;
                viewModel.GpuUndervoltEnabled = true;
                GpuUndervoltStatusText = viewModel.GpuUndervoltCurveRequested;
            }

            // The elevated agent writes and applies the selected profile
            // asynchronously. Do not rebuild the profile lists before that file
            // write has completed: that used to leave the ComboBoxes blank.
            await System.Threading.Tasks.Task.Delay(3000);
            if (!IsLoaded)
            {
                return;
            }

            RefreshAfterburnerProfiles();
            RefreshGpuUndervoltStatus();
            RefreshCurveChart();

            // One retry in case Afterburner/agent held the profile file a little
            // longer than the first delay.
            if (AfterburnerProfileChoices.All(choice => choice.Number != generatedProfile))
            {
                await System.Threading.Tasks.Task.Delay(3000);
                if (IsLoaded)
                {
                    RefreshAfterburnerProfiles();
                }
            }
        }
        catch (Exception ex)
        {
            GpuUndervoltStatusText = ex.Message;
        }
    }

    protected async void GpuUndervoltDeleteProfile_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        try
        {
            var slot = DeleteProfileSlot;
            var viewModel = ResolveViewModel();

            if (slot <= 0 ||
                !_profilesByNumber.TryGetValue(slot, out var existing) ||
                existing.IsEmpty)
            {
                if (viewModel != null)
                {
                    GpuUndervoltStatusText = viewModel.GpuUndervoltDeleteNoProfile;
                }

                return;
            }

            var detail = viewModel?.GpuUndervoltOverwriteExisting ?? "an existing profile";
            if (_profileCurves.TryGetValue(slot, out var curve) && curve.Count > 0)
            {
                var maxClock = (int)System.Math.Round(curve.Max(point => point.ClockMhz));
                var voltageMv = FindCurveVoltageAtClock(curve, maxClock, preferLowest: true);
                if (voltageMv.HasValue)
                {
                    detail = $"{maxClock} MHz @ {FormatCurveVoltage(voltageMv.Value)}";
                }
            }

            var message = string.Format(
                viewModel?.GpuUndervoltDeleteWarningFormat ??
                "Profile {0} ({1}) will be deleted permanently. Continue?",
                slot,
                detail);
            var title = viewModel?.GpuUndervoltDeleteWarningTitle ?? "Delete profile?";
            var owner = System.Windows.Window.GetWindow(this);
            var result = owner != null
                ? System.Windows.MessageBox.Show(
                    owner,
                    message,
                    title,
                    System.Windows.MessageBoxButton.YesNo,
                    System.Windows.MessageBoxImage.Warning,
                    System.Windows.MessageBoxResult.No)
                : System.Windows.MessageBox.Show(
                    message,
                    title,
                    System.Windows.MessageBoxButton.YesNo,
                    System.Windows.MessageBoxImage.Warning,
                    System.Windows.MessageBoxResult.No);

            if (result != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            var requestPath = System.IO.Path.Combine(
                new ConfigManager().BaseDirectory,
                "gpu-undervolt-request.json");

            System.IO.File.WriteAllText(
                requestPath,
                JsonConvert.SerializeObject(new { action = "delete", profile = slot }));

            if (viewModel != null)
            {
                if (viewModel.GpuUndervoltGameProfile == slot)
                {
                    viewModel.GpuUndervoltGameProfile = 0;
                }

                if (viewModel.GpuUndervoltIdleProfile == slot)
                {
                    viewModel.GpuUndervoltIdleProfile = 0;
                }

                GpuUndervoltStatusText = viewModel.GpuUndervoltDeleteRequested;
            }

            await System.Threading.Tasks.Task.Delay(3000);
            if (!IsLoaded)
            {
                return;
            }

            RefreshAfterburnerProfiles();
            RefreshGpuUndervoltStatus();
            RefreshCurveChart();
        }
        catch (Exception ex)
        {
            GpuUndervoltStatusText = ex.Message;
        }
    }

    protected void GpuUndervoltProfile_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        => RefreshCurveChart();

}
