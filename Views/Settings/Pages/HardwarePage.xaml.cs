namespace IconGrid.Views;

/// <summary>
/// The Hardware settings page (overview, sensors, disks). It shares the hardware and
/// GPU tuning code-behind with <see cref="GpuTuningPage"/> through
/// <see cref="GpuTuningHostBase"/> instead of carrying its own copy.
/// </summary>
public partial class HardwarePage : GpuTuningHostBase
{
    public HardwarePage()
    {
        InitializeComponent();
        InitializeGpuTuningHost();
    }

    /// <summary>
    /// This page renders the hardware overview only (sensors, disks, hotspot); the GPU
    /// tuning UI lives on <see cref="GpuTuningPage"/>. Skipping the tuning refresh keeps
    /// the Afterburner profile scan, the curve chart rebuild and the 1 s timer off this page.
    /// </summary>
    protected override bool SupportsGpuTuning => false;
}
