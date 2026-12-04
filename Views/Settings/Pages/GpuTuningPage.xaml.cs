namespace IconGrid.Views;

/// <summary>
/// The dedicated GPU tuning page. Every piece of state and behaviour lives in
/// <see cref="GpuTuningHostBase"/>; this page only supplies the XAML, which hosts
/// the shared <c>GpuUndervoltSection</c>.
/// </summary>
public partial class GpuTuningPage : GpuTuningHostBase
{
    public GpuTuningPage()
    {
        InitializeComponent();
        InitializeGpuTuningHost();
    }
}
