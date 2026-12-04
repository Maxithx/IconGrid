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
    // Afterburner profile scanning: reads the profile file and builds the slot lists.

    /// <summary>
    /// Reads the Afterburner profiles so the drop-downs can list them. Reading the
    /// profile file needs no elevation; applying a profile does, which is why the
    /// elevated agent performs the actual switch.
    /// </summary>
    private void RefreshAfterburnerProfiles()
    {
        // Reading the Afterburner profile files can fail (locked/corrupt .cfg, removed
        // install). This method is also called from a DispatcherTimer and click handlers,
        // where an exception would reach the global handler and shut the app down.
        try
        {
            RefreshAfterburnerProfilesCore();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[{GetType().Name}] RefreshAfterburnerProfiles failed: {ex}");
        }
    }

    private void RefreshAfterburnerProfilesCore()
    {
        var viewModel = ResolveViewModel();
        var noProfileLabel = viewModel?.GpuUndervoltNoProfile ?? "—";

        // Remember the user's choices: clearing ItemsSource makes WPF write the
        // current selection back through the two-way bindings before the new list
        // has been populated.
        var selectedGame = viewModel?.GpuUndervoltGameProfile ?? 0;
        var selectedIdle = viewModel?.GpuUndervoltIdleProfile ?? 0;

        var choices = new System.Collections.Generic.List<ProfileChoice>
        {
            new(0, noProfileLabel)
        };

        var controller = new AfterburnerProfileController();
        IsAfterburnerInstalled = controller.IsAvailable;
        AfterburnerInstallPath = controller.InstallPath ?? string.Empty;

        // Existing installations created the curve before the clock ceiling was
        // stored in the config. Profile 9 is reserved for IconGrid curves, so its
        // highest clock is the target the agent should lock to.
        if (viewModel != null &&
            selectedGame == 9 &&
            viewModel.GpuUndervoltTargetClockMhz <= 0)
        {
            var generatedCurve = controller.ReadCurve(9);
            if (generatedCurve.Count > 0)
            {
                viewModel.GpuUndervoltTargetClockMhz =
                    (int)System.Math.Round(generatedCurve.Max(point => point.ClockMhz));
            }
        }

        if (viewModel != null && viewModel.GpuUndervoltTargetClockMhz > 0)
        {
            UndervoltTargetClockMhz = viewModel.GpuUndervoltTargetClockMhz;
        }

        var targetClock = (int)System.Math.Round(UndervoltTargetClockMhz);
        _profileCurves.Clear();
        _profilesByNumber.Clear();

        try
        {
            var profiles = controller.ReadProfiles();
            foreach (var profile in profiles)
            {
                _profilesByNumber[profile.Number] = profile;
                if (profile.IsEmpty)
                {
                    continue;
                }

                var curve = controller.ReadCurve(profile.Number);
                _profileCurves[profile.Number] = curve;
                choices.Add(new ProfileChoice(
                    profile.Number,
                    profile.DisplayName,
                    BuildProfileLabel(profile.DisplayName, profile.Number, targetClock)));
            }
        }
        catch
        {
            // A missing or unreadable Afterburner install simply leaves the list empty.
        }

        RefreshTargetProfileChoices(viewModel);
        RefreshProfileRows(viewModel);

        // Seed the voltage slider from the config, or from the selected profile's
        // own curve the first time the page is opened after this feature was added.
        if (viewModel != null)
        {
            if (viewModel.GpuUndervoltTargetVoltageMv > 0)
            {
                UndervoltTargetVoltageMv = viewModel.GpuUndervoltTargetVoltageMv;
            }
            else if (selectedGame > 0 &&
                     _profileCurves.TryGetValue(selectedGame, out var selectedCurve) &&
                     selectedCurve.Count > 0)
            {
                var maxClock = (int)System.Math.Round(selectedCurve.Max(point => point.ClockMhz));
                var displayClock = System.Math.Min((int)System.Math.Round(UndervoltTargetClockMhz), maxClock);
                var curveVoltageMv = FindCurveVoltageAtClock(selectedCurve, displayClock, preferLowest: true);
                if (curveVoltageMv.HasValue)
                {
                    viewModel.GpuUndervoltTargetVoltageMv =
                        (int)System.Math.Round(curveVoltageMv.Value);
                    UndervoltTargetVoltageMv = curveVoltageMv.Value;
                }
            }

            UndervoltTargetPowerLimitPercent = viewModel.GpuUndervoltTargetPowerLimitPercent;
            UndervoltCoreOffsetMhz = viewModel.GpuUndervoltCoreOffsetMhz;
            UndervoltMemoryOffsetMhz = viewModel.GpuUndervoltMemoryOffsetMhz;
            UpdateEffectiveClockText();
        }

        // Keep a selected profile visible even if the file was momentarily locked
        // while the agent wrote profile 9.
        AddProfilePlaceholder(choices, selectedGame);
        AddProfilePlaceholder(choices, selectedIdle);

        AfterburnerProfileChoices.Clear();
        foreach (var choice in choices)
        {
            AfterburnerProfileChoices.Add(choice);
        }

        // Restore the choices after the list exists again.
        if (viewModel != null)
        {
            if (selectedGame > 0)
            {
                viewModel.GpuUndervoltGameProfile = selectedGame;
            }

            if (selectedIdle > 0)
            {
                viewModel.GpuUndervoltIdleProfile = selectedIdle;
            }

            // The ComboBoxes bound SelectedValue before this method populated
            // their ItemsSource. Re-notify so WPF selects the item again now that
            // the profile entries exist.
            viewModel.NotifyGpuUndervoltProfileSelections();
        }

        OnPropertyChanged(nameof(AfterburnerProfileChoices));
        RefreshCurveChart();
    }

    private string BuildProfileLabel(string baseLabel, int profileNumber, int targetClockMhz)
    {
        if (profileNumber <= 0 ||
            !_profileCurves.TryGetValue(profileNumber, out var curve) ||
            curve.Count == 0)
        {
            return baseLabel;
        }

        var maxClock = (int)System.Math.Round(curve.Max(point => point.ClockMhz));
        if (maxClock <= 0)
        {
            return baseLabel;
        }

        // Show the voltage at the selected target when the profile can reach it.
        // A lower-clocked profile (for example profile 9 at 1700) is shown with its
        // own maximum so the list never promises a clock the curve cannot deliver.
        var displayClock = System.Math.Min(targetClockMhz, maxClock);
        var voltageMv = FindCurveVoltageAtClock(curve, displayClock, preferLowest: true);
        if (!voltageMv.HasValue)
        {
            return baseLabel;
        }

        var suffix = maxClock < targetClockMhz
            ? $"{displayClock} MHz (max) @ {FormatCurveVoltage(voltageMv.Value)}"
            : $"{displayClock} MHz @ {FormatCurveVoltage(voltageMv.Value)}";

        return $"{baseLabel} — {suffix}";
    }

    /// <summary>
    /// Refreshes the voltage suffix on every profile entry in place. Rebuilding the
    /// list would clear the ComboBox selections while the user drags the slider.
    /// </summary>
    private void UpdateProfileChoiceLabels()
    {
        var targetClock = (int)System.Math.Round(UndervoltTargetClockMhz);
        foreach (var choice in AfterburnerProfileChoices)
        {
            if (choice.Number <= 0)
            {
                continue;
            }

            choice.Label = BuildProfileLabel(choice.BaseLabel, choice.Number, targetClock);
        }
    }

    private void RefreshTargetProfileChoices(IconGrid.ViewModels.MainViewModel? viewModel)
    {
        var selectedSlot = TargetProfileSlot;
        var choices = new System.Collections.Generic.List<ProfileSlotChoice>();

        for (var slot = 1; slot <= 9; slot++)
        {
            var occupied = _profilesByNumber.TryGetValue(slot, out var profile) && !profile.IsEmpty;
            string label;

            if (!occupied)
            {
                label = string.Format(
                    viewModel?.GpuUndervoltProfileSlotFreeFormat ?? "Profile {0} — free",
                    slot);
            }
            else
            {
                var detail = string.Empty;
                if (_profileCurves.TryGetValue(slot, out var curve) && curve.Count > 0)
                {
                    var maxClock = (int)System.Math.Round(curve.Max(point => point.ClockMhz));
                    var voltageMv = FindCurveVoltageAtClock(curve, maxClock, preferLowest: true);
                    detail = voltageMv.HasValue
                        ? $"{maxClock} MHz @ {FormatCurveVoltage(voltageMv.Value)}"
                        : $"{maxClock} MHz";
                }

                label = string.Format(
                    viewModel?.GpuUndervoltProfileSlotOccupiedFormat ?? "Profile {0} — in use ({1})",
                    slot,
                    detail);
            }

            choices.Add(new ProfileSlotChoice(slot, label));
        }

        TargetProfileChoices.Clear();
        foreach (var choice in choices)
        {
            TargetProfileChoices.Add(choice);
        }

        TargetProfileSlot = selectedSlot is >= 1 and <= 9 ? selectedSlot : 9;

        // Only occupied profiles can be deleted; offer them in their own list.
        var deleteSlot = DeleteProfileSlot;
        var deletable = choices
            .Where(choice => _profilesByNumber.TryGetValue(choice.Number, out var info) && !info.IsEmpty)
            .ToList();

        DeleteProfileChoices.Clear();
        foreach (var choice in deletable)
        {
            DeleteProfileChoices.Add(choice);
        }

        if (deleteSlot > 0 && deletable.Any(choice => choice.Number == deleteSlot))
        {
            DeleteProfileSlot = deleteSlot;
        }
        else
        {
            // Prefer the IconGrid test slot (9) as the default delete target; it is
            // safer than defaulting to the user's known-good fallback profile.
            DeleteProfileSlot = deletable.FirstOrDefault(choice => choice.Number == 9)?.Number
                                ?? deletable.FirstOrDefault()?.Number
                                ?? 0;
        }

        OnPropertyChanged(nameof(DeleteProfileChoices));
        OnPropertyChanged(nameof(TargetProfileChoices));
    }


    private static void AddProfilePlaceholder(
        System.Collections.Generic.List<ProfileChoice> choices,
        int profileNumber)
    {
        if (profileNumber <= 0 ||
            choices.Any(choice => choice.Number == profileNumber))
        {
            return;
        }

        choices.Add(new ProfileChoice(profileNumber, $"Profile {profileNumber}"));
    }

}
