using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace IconGrid.Helpers
{
    /// <summary>
    /// Binds a Grid row/column height to a boolean: true gives a star-sized track, false gives 0,
    /// so a sidebar panel can be switched off entirely (and the others grow into the space).
    /// The optional converter parameter sets the star weight (default 1).
    /// </summary>
    public sealed class BoolToGridLengthConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not bool visible || !visible)
            {
                return new GridLength(0);
            }

            var weight = 1.0;
            if (parameter is string text &&
                double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
                parsed > 0)
            {
                weight = parsed;
            }

            return new GridLength(weight, GridUnitType.Star);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            System.Windows.Data.Binding.DoNothing;
    }
}
