using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Data;

namespace IconGrid.Helpers
{
    /// <summary>
    /// Pulls the number out of a formatted telemetry string ("43°C", "1,4062 V", "1470 MHz") so a
    /// gauge can use it directly. Returns double.NaN when the string holds no reading (e.g. "--"),
    /// which the gauge renders as "--" instead of an arc.
    ///
    /// MHz readings are scaled to GHz (1470 MHz -> 1.47) so a clock gauge can use one 0-4.2 GHz
    /// scale no matter which unit the sensor reported.
    /// </summary>
    public sealed class FormattedNumberToDoubleConverter : IValueConverter
    {
        private static readonly Regex NumberPattern = new(@"[-+]?\d+(?:[.,]\d+)?", RegexOptions.Compiled);

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var text = value?.ToString();
            if (string.IsNullOrWhiteSpace(text))
            {
                return double.NaN;
            }

            var match = NumberPattern.Match(text);
            if (!match.Success)
            {
                return double.NaN;
            }

            var normalized = match.Value.Replace(',', '.');
            if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            {
                return double.NaN;
            }

            return ShouldScaleToGigahertz(text, parameter) ? parsed / 1000.0 : parsed;
        }

        /// <summary>ConverterParameter "raw" keeps the number in its own unit (MHz stays MHz).</summary>
        private static bool ShouldScaleToGigahertz(string text, object? parameter)
        {
            var keepRaw = parameter is string option &&
                          option.Equals("raw", StringComparison.OrdinalIgnoreCase);

            return !keepRaw && text.Contains("MHz", StringComparison.OrdinalIgnoreCase);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
