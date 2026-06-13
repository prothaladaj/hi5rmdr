using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Hi5Rmdr.Converters;

/// <summary>
/// Converts TimeSpan to a simple "hh:mm:ss" string for editing thresholds.
/// Handles two-way conversion for TextBox binding.
/// </summary>
public sealed class TimeSpanToStringConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is TimeSpan ts)
        {
            return $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}";
        }
        return "00:00:00";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string s)
        {
            if (TimeSpan.TryParse(s, out var ts))
            {
                return ts;
            }
        }
        return DependencyProperty.UnsetValue;
    }
}
