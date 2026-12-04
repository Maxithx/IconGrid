using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using IconGrid.Helpers;
using IconGrid.Helpers.Hardware;
using IconGrid.Helpers.Settings;
using Newtonsoft.Json;

namespace IconGrid.Views;

/// <summary>
/// Shared code-behind for the two pages that show GPU tuning hardware data:
/// <see cref="HardwarePage"/> (overview + hotspot) and <see cref="GpuTuningPage"/>
/// (the dedicated GPU tuning page that hosts <c>GpuUndervoltSection</c>).
///
/// Both pages used to carry a full copy of this file (≈1,370 identical lines, plus a
/// copy of the GpuUndervolt partial). Keeping the state, the Afterburner profile
/// handling and the refresh timer here means there is exactly one implementation.
/// A WPF page can inherit from this class by naming this type as its XAML root element.
/// </summary>
public partial class GpuTuningHostBase : System.Windows.Controls.UserControl, INotifyPropertyChanged
{
    private HardwareOverview _overview = new();
    private bool _overviewLoaded;

    private readonly System.Windows.Threading.DispatcherTimer _gpuUndervoltTimer =
        new() { Interval = System.TimeSpan.FromSeconds(1) };

    private string _gpuUndervoltStatusText = string.Empty;

    private double _undervoltTargetClockMhz = 1800;

    private const double CurveChartWidth = 560;
    private const double CurveChartHeight = 180;
    private const double CurveChartPadding = 10;
    private const float CurveMinVoltageMv = 600;
    private const float CurveMaxVoltageMv = 1700;
    private const float CurveMinClockMhz = 300;
    private const float CurveMaxClockMhz = 2100;

    private System.Windows.Media.PointCollection _stockCurvePoints = new();
    private System.Windows.Media.PointCollection _activeCurvePoints = new();
    private System.Windows.Media.PointCollection _targetCurvePoints = new();
    private string _gpuCurveChartNoDataText = string.Empty;
    private string _gpuCurveChartActiveProfileText = string.Empty;
    private string _gpuCurveChartTargetText = string.Empty;
    private string _gpuCurveStockVoltageText = string.Empty;
    private string _gpuCurveProfileVoltageText = string.Empty;
    private string _gpuStockBaselineText = string.Empty;
    private string _gpuUndervoltLiveVoltageText = string.Empty;
    private string _gpuUndervoltVoltageSelectionText = string.Empty;
    private double _undervoltMinClockMhz = 1500;
    private double _undervoltMaxClockMhz = 1950;

    public double UndervoltMinClockMhz
    {
        get => _undervoltMinClockMhz;
        private set
        {
            if (System.Math.Abs(_undervoltMinClockMhz - value) < 0.01)
            {
                return;
            }

            _undervoltMinClockMhz = value;
            OnPropertyChanged(nameof(UndervoltMinClockMhz));
        }
    }

    public double UndervoltMaxClockMhz
    {
        get => _undervoltMaxClockMhz;
        private set
        {
            if (System.Math.Abs(_undervoltMaxClockMhz - value) < 0.01)
            {
                return;
            }

            _undervoltMaxClockMhz = value;
            OnPropertyChanged(nameof(UndervoltMaxClockMhz));
        }
    }

    public string GpuStockBaselineText
    {
        get => _gpuStockBaselineText;
        private set
        {
            if (_gpuStockBaselineText == value)
            {
                return;
            }

            _gpuStockBaselineText = value;
            OnPropertyChanged(nameof(GpuStockBaselineText));
        }
    }

    private double _undervoltTargetVoltageMv = 925;
    private double _undervoltTargetPowerLimitPercent = 100;
    private double _undervoltCoreOffsetMhz;
    private double _undervoltMemoryOffsetMhz;
    private string _gpuTuningEffectiveClockText = string.Empty;

    private bool _isAfterburnerInstalled;
    private string _afterburnerInstallPath = string.Empty;

    public bool IsAfterburnerInstalled
    {
        get => _isAfterburnerInstalled;
        private set
        {
            if (_isAfterburnerInstalled == value)
            {
                return;
            }

            _isAfterburnerInstalled = value;
            OnPropertyChanged(nameof(IsAfterburnerInstalled));
        }
    }

    public string AfterburnerInstallPath
    {
        get => _afterburnerInstallPath;
        private set
        {
            if (_afterburnerInstallPath == value)
            {
                return;
            }

            _afterburnerInstallPath = value;
            OnPropertyChanged(nameof(AfterburnerInstallPath));
        }
    }

    private readonly System.Collections.Generic.Dictionary<int, IReadOnlyList<AfterburnerCurvePoint>> _profileCurves = new();
    private readonly System.Collections.Generic.Dictionary<int, AfterburnerProfileInfo> _profilesByNumber = new();
    private int _targetProfileSlot = 9;


    public System.Collections.ObjectModel.ObservableCollection<ProfileSlotChoice> TargetProfileChoices { get; } = new();

    public System.Collections.ObjectModel.ObservableCollection<ProfileSlotChoice> DeleteProfileChoices { get; } = new();

    private int _deleteProfileSlot;

    public int DeleteProfileSlot
    {
        get => _deleteProfileSlot;
        set
        {
            if (_deleteProfileSlot == value)
            {
                return;
            }

            _deleteProfileSlot = value;
            OnPropertyChanged(nameof(DeleteProfileSlot));
        }
    }

    public sealed record ProfileSlotChoice(int Number, string Label);

    public int TargetProfileSlot
    {
        get => _targetProfileSlot;
        set
        {
            if (_targetProfileSlot == value)
            {
                return;
            }

            _targetProfileSlot = value;
            OnPropertyChanged(nameof(TargetProfileSlot));
        }
    }

    /// <summary>Target clock used when IconGrid generates an undervolt curve.</summary>
    public double UndervoltTargetClockMhz
    {
        get => _undervoltTargetClockMhz;
        set
        {
            var minClock = System.Math.Min(UndervoltMinClockMhz, UndervoltMaxClockMhz);
            var maxClock = System.Math.Max(UndervoltMinClockMhz, UndervoltMaxClockMhz);
            var clamped = System.Math.Clamp(value, minClock, maxClock);

            // The GPU clock table only has 15 MHz steps (… 1680, 1695, 1710 …), so 1700 is not
            // a clock the card can run: the driver rounded it up to 1710, which is why the
            // overlay showed a higher clock than the one selected here. Snap the value to the
            // step below, so the number shown in the UI is the clock the card actually runs.
            var snapped = System.Math.Floor(clamped / 15.0) * 15.0;
            if (snapped >= minClock)
            {
                clamped = snapped;
            }

            if (System.Math.Abs(_undervoltTargetClockMhz - clamped) < 0.01)
            {
                return;
            }

            _undervoltTargetClockMhz = clamped;
            OnPropertyChanged(nameof(UndervoltTargetClockMhz));

            // Keep the configured hard clock ceiling in sync while the user drags
            // the slider, so the agent caps at the same clock the chart shows.
            var viewModel = ResolveViewModel();
            if (viewModel != null)
            {
                viewModel.GpuUndervoltTargetClockMhz = (int)System.Math.Round(clamped);
            }

            RefreshTargetCurveLine();
            UpdateEffectiveClockText();
            UpdateProfileChoiceLabels();
            RefreshCurveChart();
        }
    }

    public System.Windows.Media.PointCollection StockCurvePoints
    {
        get => _stockCurvePoints;
        private set
        {
            _stockCurvePoints = value;
            OnPropertyChanged(nameof(StockCurvePoints));
        }
    }

    public System.Windows.Media.PointCollection ActiveCurvePoints
    {
        get => _activeCurvePoints;
        private set
        {
            _activeCurvePoints = value;
            OnPropertyChanged(nameof(ActiveCurvePoints));
        }
    }

    public System.Windows.Media.PointCollection TargetCurvePoints
    {
        get => _targetCurvePoints;
        private set
        {
            _targetCurvePoints = value;
            OnPropertyChanged(nameof(TargetCurvePoints));
        }
    }

    public string GpuCurveChartNoDataText
    {
        get => _gpuCurveChartNoDataText;
        private set
        {
            _gpuCurveChartNoDataText = value;
            OnPropertyChanged(nameof(GpuCurveChartNoDataText));
        }
    }

    public string GpuCurveChartActiveProfileText
    {
        get => _gpuCurveChartActiveProfileText;
        private set
        {
            _gpuCurveChartActiveProfileText = value;
            OnPropertyChanged(nameof(GpuCurveChartActiveProfileText));
        }
    }

    public string GpuCurveChartTargetText
    {
        get => _gpuCurveChartTargetText;
        private set
        {
            _gpuCurveChartTargetText = value;
            OnPropertyChanged(nameof(GpuCurveChartTargetText));
        }
    }

    public string GpuCurveStockVoltageText
    {
        get => _gpuCurveStockVoltageText;
        private set
        {
            _gpuCurveStockVoltageText = value;
            OnPropertyChanged(nameof(GpuCurveStockVoltageText));
        }
    }

    public string GpuCurveProfileVoltageText
    {
        get => _gpuCurveProfileVoltageText;
        private set
        {
            _gpuCurveProfileVoltageText = value;
            OnPropertyChanged(nameof(GpuCurveProfileVoltageText));
        }
    }

    public string GpuUndervoltLiveVoltageText
    {
        get => _gpuUndervoltLiveVoltageText;
        private set
        {
            _gpuUndervoltLiveVoltageText = value;
            OnPropertyChanged(nameof(GpuUndervoltLiveVoltageText));
        }
    }

    public string GpuUndervoltVoltageSelectionText
    {
        get => _gpuUndervoltVoltageSelectionText;
        private set
        {
            _gpuUndervoltVoltageSelectionText = value;
            OnPropertyChanged(nameof(GpuUndervoltVoltageSelectionText));
        }
    }

    /// <summary>
    /// Voltage where the generated curve's flat segment starts. The range is kept
    /// deliberately narrow (825-1050 mV); going lower than the silicon can handle
    /// causes a driver reset, not a higher score.
    /// </summary>
    public double UndervoltTargetVoltageMv
    {
        get => _undervoltTargetVoltageMv;
        set
        {
            var clamped = System.Math.Clamp(System.Math.Round(value / 5.0) * 5.0, 825, 1050);
            if (System.Math.Abs(_undervoltTargetVoltageMv - clamped) < 0.01)
            {
                return;
            }

            _undervoltTargetVoltageMv = clamped;
            OnPropertyChanged(nameof(UndervoltTargetVoltageMv));

            var viewModel = ResolveViewModel();
            if (viewModel != null)
            {
                viewModel.GpuUndervoltTargetVoltageMv = (int)System.Math.Round(clamped);
            }

            RefreshCurveChart();
        }
    }

    /// <summary>
    /// Afterburner power limit (percent) written into the selected profile when the
    /// curve is saved. 70-100 % keeps it inside the range the driver accepts.
    /// </summary>
    public double UndervoltTargetPowerLimitPercent
    {
        get => _undervoltTargetPowerLimitPercent;
        set
        {
            var clamped = System.Math.Clamp(System.Math.Round(value), 70, 100);
            if (System.Math.Abs(_undervoltTargetPowerLimitPercent - clamped) < 0.01)
            {
                return;
            }

            _undervoltTargetPowerLimitPercent = clamped;
            OnPropertyChanged(nameof(UndervoltTargetPowerLimitPercent));

            var viewModel = ResolveViewModel();
            if (viewModel != null)
            {
                viewModel.GpuUndervoltTargetPowerLimitPercent = (int)System.Math.Round(clamped);
            }
        }
    }

    /// <summary>
    /// Core clock offset written as Afterburner CoreClkBoost. Negative values
    /// underclock, positive values overclock. The range is deliberately conservative
    /// so a failed experiment cannot push the card far beyond its rated boost clock.
    /// </summary>
    public double UndervoltCoreOffsetMhz
    {
        get => _undervoltCoreOffsetMhz;
        set
        {
            var clamped = System.Math.Clamp(
                System.Math.Round(value),
                UndervoltCoreOffsetMinMhz,
                UndervoltCoreOffsetLimitMhz);
            if (System.Math.Abs(_undervoltCoreOffsetMhz - clamped) < 0.01)
            {
                return;
            }

            _undervoltCoreOffsetMhz = clamped;
            OnPropertyChanged(nameof(UndervoltCoreOffsetMhz));

            var viewModel = ResolveViewModel();
            if (viewModel != null)
            {
                viewModel.GpuUndervoltCoreOffsetMhz = (int)clamped;
            }

            UpdateEffectiveClockText();
            RefreshTargetCurveLine();
        }
    }

    /// <summary>
    /// Memory clock offset written as Afterburner MemClkBoost. Negative values
    /// underclock, positive values overclock. Memory instability usually shows up
    /// as artifacts rather than a driver reset, so the range stays conservative.
    /// </summary>
    public double UndervoltMemoryOffsetMhz
    {
        get => _undervoltMemoryOffsetMhz;
        set
        {
            var clamped = System.Math.Clamp(
                System.Math.Round(value),
                UndervoltMemoryOffsetMinMhz,
                UndervoltMemoryOffsetLimitMhz);
            if (System.Math.Abs(_undervoltMemoryOffsetMhz - clamped) < 0.01)
            {
                return;
            }

            _undervoltMemoryOffsetMhz = clamped;
            OnPropertyChanged(nameof(UndervoltMemoryOffsetMhz));

            var viewModel = ResolveViewModel();
            if (viewModel != null)
            {
                viewModel.GpuUndervoltMemoryOffsetMhz = (int)clamped;
            }

            UpdateEffectiveClockText();
        }
    }

    public string GpuTuningEffectiveClockText
    {
        get => _gpuTuningEffectiveClockText;
        private set
        {
            if (_gpuTuningEffectiveClockText == value)
            {
                return;
            }

            _gpuTuningEffectiveClockText = value;
            OnPropertyChanged(nameof(GpuTuningEffectiveClockText));
        }
    }

    /// <summary>
    /// Afterburner profiles offered by the two drop-downs. The first entry (number
    /// 0) means "do not switch", so the user's own active profile is left alone.
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<ProfileChoice> AfterburnerProfileChoices { get; } = new();

    public sealed class ProfileChoice : System.ComponentModel.INotifyPropertyChanged
    {
        private string _label;

        public ProfileChoice(int number, string baseLabel, string? label = null)
        {
            Number = number;
            BaseLabel = baseLabel;
            _label = label ?? baseLabel;
        }

        public int Number { get; }

        public string BaseLabel { get; }

        public string Label
        {
            get => _label;
            set
            {
                if (_label == value)
                {
                    return;
                }

                _label = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Label)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>
    /// Live "measured" line for the GPU undervolt card. Reads the state file the
    /// elevated hardware monitor agent writes, because only that process has NVML
    /// access (the settings UI itself is not elevated).
    /// </summary>
    public string GpuUndervoltStatusText
    {
        get => _gpuUndervoltStatusText;
        private set
        {
            if (_gpuUndervoltStatusText == value)
            {
                return;
            }

            _gpuUndervoltStatusText = value;
            OnPropertyChanged(nameof(GpuUndervoltStatusText));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public HardwareOverview Overview
{
    get => _overview;
    private set
    {
        _overview = value;
        OnPropertyChanged(nameof(Overview));
        OnPropertyChanged(nameof(IsAsusMotherboard));
        OnPropertyChanged(nameof(IsAmdCpu));
        OnPropertyChanged(nameof(IsIntelCpu));
        OnPropertyChanged(nameof(CpuBadgeBackground));
        OnPropertyChanged(nameof(GpuBadgeBackground));
        OnPropertyChanged(nameof(IsNvidiaGpu));
        OnPropertyChanged(nameof(IsNvidiaRtx));
        OnPropertyChanged(nameof(IsNvidiaGtx));
        OnPropertyChanged(nameof(IsIntelGpu));
        OnPropertyChanged(nameof(GpuVendorDisplay));
        OnPropertyChanged(nameof(GpuSpecSummary));
        OnPropertyChanged(nameof(UndervoltCoreOffsetLimitMhz));
        OnPropertyChanged(nameof(UndervoltMemoryOffsetLimitMhz));
        OnPropertyChanged(nameof(UndervoltCoreOffsetMinMhz));
        OnPropertyChanged(nameof(UndervoltMemoryOffsetMinMhz));
    }
}

    public bool IsAsusMotherboard =>
        Overview.Board.Manufacturer.Contains("ASUS", System.StringComparison.OrdinalIgnoreCase) ||
        Overview.Board.Manufacturer.Contains("ASUSTeK", System.StringComparison.OrdinalIgnoreCase);

    public bool IsAmdCpu =>
        string.Equals(Overview.Cpu.Vendor, "AMD", System.StringComparison.OrdinalIgnoreCase);
    public bool IsIntelCpu =>
        Overview.Cpu.Vendor.Contains("Intel", System.StringComparison.OrdinalIgnoreCase);
    public bool IsNvidiaGpu =>
        Overview.Gpu.Vendor.Contains("NVIDIA", System.StringComparison.OrdinalIgnoreCase);

    public bool IsIntelGpu =>
        Overview.Gpu.Vendor.Contains("Intel", System.StringComparison.OrdinalIgnoreCase) ||
        Overview.Gpu.Name.Contains("Intel", System.StringComparison.OrdinalIgnoreCase);

public bool IsNvidiaRtx =>
    IsNvidiaGpu && Overview.Gpu.Name.Contains("RTX", System.StringComparison.OrdinalIgnoreCase);

public bool IsNvidiaGtx =>
    IsNvidiaGpu && Overview.Gpu.Name.Contains("GTX", System.StringComparison.OrdinalIgnoreCase);

    public string GpuVendorDisplay =>
        Overview.Gpu.Name.Contains("Intel", System.StringComparison.OrdinalIgnoreCase)
            ? "Intel"
            : Overview.Gpu.Vendor;

    public string GpuSpecSummary => Overview.Gpu.SpecSummary;

    /// <summary>
    /// Conservative offset envelope from the curated catalog. Unknown NVIDIA
    /// models get a smaller envelope instead of the full tuning range.
    /// </summary>
    public double UndervoltCoreOffsetLimitMhz =>
        Overview.Gpu.CatalogMatched && Overview.Gpu.SafeCoreOffsetMhz > 0
            ? Overview.Gpu.SafeCoreOffsetMhz
            : 100;

    public double UndervoltMemoryOffsetLimitMhz =>
        Overview.Gpu.CatalogMatched && Overview.Gpu.SafeMemoryOffsetMhz > 0
            ? Overview.Gpu.SafeMemoryOffsetMhz
            : 300;

    public double UndervoltCoreOffsetMinMhz => -UndervoltCoreOffsetLimitMhz;

    public double UndervoltMemoryOffsetMinMhz => -UndervoltMemoryOffsetLimitMhz;

    public System.Windows.Media.Brush CpuBadgeBackground => CreateVendorBrush(Overview.Cpu.Vendor);
    public System.Windows.Media.Brush GpuBadgeBackground => CreateVendorBrush(Overview.Gpu.Vendor);


    private static System.Windows.Media.Brush CreateVendorBrush(string? vendor)
    {
        if (string.Equals(vendor, "AMD", System.StringComparison.OrdinalIgnoreCase))
        {
            return new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(234, 88, 12));
        }

        if (string.Equals(vendor, "Intel", System.StringComparison.OrdinalIgnoreCase))
        {
            return new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(37, 99, 235));
        }

        if (string.Equals(vendor, "NVIDIA", System.StringComparison.OrdinalIgnoreCase))
        {
            return new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 197, 94));
        }

        return new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(71, 85, 105));
    }

    /// <summary>
    /// The page normally receives the MainViewModel as DataContext, but during
    /// the first load/navigation it can briefly be null. The settings window
    /// always has the view model, so fall back to its DataContext.
    /// </summary>
    private HardwareHotspotSection? FindHotspotSection()
        => FindVisualChild<HardwareHotspotSection>(this);

    private static T? FindVisualChild<T>(System.Windows.DependencyObject parent)
        where T : System.Windows.DependencyObject
    {
        var childCount = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < childCount; index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                return match;
            }

            var nested = FindVisualChild<T>(child);
            if (nested != null)
            {
                return nested;
            }
        }

        return null;
    }

    private IconGrid.ViewModels.MainViewModel? ResolveViewModel()
        => DataContext as IconGrid.ViewModels.MainViewModel
           ?? System.Windows.Window.GetWindow(this)?.DataContext as IconGrid.ViewModels.MainViewModel;

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

}
