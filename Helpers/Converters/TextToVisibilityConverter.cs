using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace IconGrid.Helpers;

/// <summary>
/// Returns Visible when the bound value is a non-empty string; otherwise Collapsed.
/// Used by the per-GPU list on the Hardware page: the integrated part of a hybrid GPU exposes
/// no temperature/power/fan sensors, and a whole row of "—" reads like a bug instead of
/// "this device does not report that value".
/// </summary>
public class TextToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
