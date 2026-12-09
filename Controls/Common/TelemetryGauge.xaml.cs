using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace IconGrid.Controls
{
    /// <summary>
    /// Compact telemetry gauge (88 px ring, 8 px stroke) for the Hardware page: a dark scale ring,
    /// a rounded arc with a glow that is filled from the value, the value with its unit in the
    /// middle and a small caption under the ring.
    ///
    /// The arc colour is a fixed accent per metric (temperature green, usage blue, …) instead of the
    /// theme accent, so each gauge is recognisable at a glance. The glow uses the same colour.
    /// The arc is rebuilt from <see cref="Value"/> / <see cref="MaxValue"/> only; the page polls at
    /// ~2 Hz, so a tiny PathGeometry per update is cheaper than the bookkeeping needed to mutate a
    /// frozen geometry in place.
    /// </summary>
    public partial class TelemetryGauge : System.Windows.Controls.UserControl
    {
        public TelemetryGauge()
        {
            InitializeComponent();
            Loaded += (_, _) => UpdateArc();
        }

        public static readonly DependencyProperty ValueProperty =
            DependencyProperty.Register(nameof(Value), typeof(double), typeof(TelemetryGauge),
                new PropertyMetadata(0.0, OnValueChanged));

        /// <summary>Current reading. NaN renders as "--" and leaves the arc empty.</summary>
        public double Value
        {
            get => (double)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public static readonly DependencyProperty MaxValueProperty =
            DependencyProperty.Register(nameof(MaxValue), typeof(double), typeof(TelemetryGauge),
                new PropertyMetadata(100.0, OnValueChanged));

        /// <summary>Reading that fills the whole ring.</summary>
        public double MaxValue
        {
            get => (double)GetValue(MaxValueProperty);
            set => SetValue(MaxValueProperty, value);
        }

        public static readonly DependencyProperty DisplayFormatProperty =
            DependencyProperty.Register(nameof(DisplayFormat), typeof(string), typeof(TelemetryGauge),
                new PropertyMetadata("0", OnValueChanged));

        /// <summary>Numeric format for the value ("0", "0.00", "0.0000").</summary>
        public string DisplayFormat
        {
            get => (string)GetValue(DisplayFormatProperty);
            set => SetValue(DisplayFormatProperty, value);
        }

        public static readonly DependencyProperty UnitProperty =
            DependencyProperty.Register(nameof(Unit), typeof(string), typeof(TelemetryGauge),
                new PropertyMetadata(string.Empty));

        public string Unit
        {
            get => (string)GetValue(UnitProperty);
            set => SetValue(UnitProperty, value);
        }

        public static readonly DependencyProperty LabelProperty =
            DependencyProperty.Register(nameof(Label), typeof(string), typeof(TelemetryGauge),
                new PropertyMetadata(string.Empty));

        /// <summary>Caption under the ring; rendered in upper case like the design.</summary>
        public string Label
        {
            get => (string)GetValue(LabelProperty);
            set => SetValue(LabelProperty, value);
        }

        public static readonly DependencyProperty ValueFontSizeProperty =
            DependencyProperty.Register(nameof(ValueFontSize), typeof(double), typeof(TelemetryGauge),
                new PropertyMetadata(18.0));

        /// <summary>Smaller for long readings such as a four decimal voltage.</summary>
        public double ValueFontSize
        {
            get => (double)GetValue(ValueFontSizeProperty);
            set => SetValue(ValueFontSizeProperty, value);
        }

        public static readonly DependencyProperty AccentBrushProperty =
            DependencyProperty.Register(nameof(AccentBrush), typeof(Brush), typeof(TelemetryGauge),
                new PropertyMetadata(new SolidColorBrush(Color.FromRgb(0x4C, 0xC9, 0x8A)), OnValueChanged));

        /// <summary>Fixed colour for this metric's arc, unit and glow.</summary>
        public Brush AccentBrush
        {
            get => (Brush)GetValue(AccentBrushProperty);
            set => SetValue(AccentBrushProperty, value);
        }

        public static readonly DependencyProperty GlowBlurRadiusProperty =
            DependencyProperty.Register(nameof(GlowBlurRadius), typeof(double), typeof(TelemetryGauge),
                new PropertyMetadata(6.0));

        /// <summary>Blur radius of the arc glow. Kept tight so the arc reads sharp instead of neon.</summary>
        public double GlowBlurRadius
        {
            get => (double)GetValue(GlowBlurRadiusProperty);
            set => SetValue(GlowBlurRadiusProperty, value);
        }

        public static readonly DependencyProperty GlowOpacityProperty =
            DependencyProperty.Register(nameof(GlowOpacity), typeof(double), typeof(TelemetryGauge),
                new PropertyMetadata(0.35));

        /// <summary>Opacity of the arc glow; a low value keeps the glow as a hint, not a halo.</summary>
        public double GlowOpacity
        {
            get => (double)GetValue(GlowOpacityProperty);
            set => SetValue(GlowOpacityProperty, value);
        }

        private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
            ((TelemetryGauge)d).UpdateVisuals();

        private void UpdateArc() => UpdateVisuals();

        private void UpdateVisuals()
        {
            if (ProgressArc == null || TrackRing == null || ValueText == null || ArcGlow == null)
            {
                return;
            }

            var accent = AccentBrush ?? Brushes.LimeGreen;
            ArcGlow.Color = accent is SolidColorBrush solid ? solid.Color : Colors.LimeGreen;

            ValueText.Text = double.IsNaN(Value)
                ? "--"
                : Value.ToString(string.IsNullOrWhiteSpace(DisplayFormat) ? "0" : DisplayFormat, CultureInfo.CurrentCulture);

            if (LabelText != null)
            {
                var label = Label?.Trim() ?? string.Empty;
                LabelText.Text = label.ToUpperInvariant();
            }

            TrackRing.Data = BuildTrack();
            ProgressArc.Data = BuildArc(Value, MaxValue);
        }

        // Ring geometry: stroke centred on a 38 px radius inside the 88 px box (8 px stroke).
        private const double GaugeCenter = 44.0;
        private const double GaugeRadius = 38.0;

        /// <summary>Full circle for the scale, built exactly like the arc so both strokes overlap.</summary>
        private static Geometry BuildTrack()
        {
            var start = new Point(GaugeCenter, GaugeCenter - GaugeRadius);
            var figure = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
            figure.Segments.Add(new ArcSegment(
                new Point(GaugeCenter, GaugeCenter + GaugeRadius),
                new Size(GaugeRadius, GaugeRadius), 0, false, SweepDirection.Clockwise, true));
            figure.Segments.Add(new ArcSegment(
                start,
                new Size(GaugeRadius, GaugeRadius), 0, false, SweepDirection.Clockwise, true));

            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            geometry.Freeze();
            return geometry;
        }

        /// <summary>
        /// Clockwise arc from 12 o'clock. The ring is 76 px wide with an 8 px stroke inside an 88 px
        /// box, so the stroke is centred on a radius of 38 px around (44, 44).
        /// </summary>
        private static Geometry BuildArc(double value, double maxValue)
        {
            if (double.IsNaN(value) || maxValue <= 0)
            {
                return Geometry.Empty;
            }

            var fraction = Math.Clamp(value / maxValue, 0.0, 0.9999);
            if (fraction <= 0.001)
            {
                return Geometry.Empty;
            }

            var angleDegrees = fraction * 360.0;
            var angleRadians = (angleDegrees - 90.0) * Math.PI / 180.0;

            var start = new Point(GaugeCenter, GaugeCenter - GaugeRadius);
            var end = new Point(
                GaugeCenter + (GaugeRadius * Math.Cos(angleRadians)),
                GaugeCenter + (GaugeRadius * Math.Sin(angleRadians)));

            var figure = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
            figure.Segments.Add(new ArcSegment
            {
                Point = end,
                Size = new Size(GaugeRadius, GaugeRadius),
                IsLargeArc = angleDegrees > 180.0,
                SweepDirection = SweepDirection.Clockwise,
                IsStroked = true
            });

            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            geometry.Freeze();
            return geometry;
        }
    }
}
