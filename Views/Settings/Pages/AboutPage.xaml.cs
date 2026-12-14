namespace IconGrid.Views
{
    public partial class AboutPage : System.Windows.Controls.UserControl
    {
        public AboutPage()
        {
            // Diagnostics (trace.log only): the About page is reported to take ~5 s to appear,
            // while SettingsWindow.ShowPage itself finishes in single-digit milliseconds. These
            // timestamps separate BAML parsing (InitializeComponent) from layout/render time.
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            InitializeComponent();
            IconGrid.Helpers.Logging.AppTrace.Write(
                $"[Settings] AboutPage InitializeComponent {stopwatch.ElapsedMilliseconds} ms");

            Loaded += (_, _) =>
            {
                IconGrid.Helpers.Logging.AppTrace.Write(
                    $"[Settings] AboutPage Loaded after {stopwatch.ElapsedMilliseconds} ms");

                Dispatcher.BeginInvoke(new System.Action(() =>
                    IconGrid.Helpers.Logging.AppTrace.Write(
                        $"[Settings] AboutPage first render settled after {stopwatch.ElapsedMilliseconds} ms")),
                    System.Windows.Threading.DispatcherPriority.ContextIdle);
            };
        }
    }
}
