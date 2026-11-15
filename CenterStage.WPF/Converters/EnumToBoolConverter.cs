using System;
using System.Globalization;
using System.Windows.Data;

namespace CenterStage.WPF.Converters;

/// <summary>
/// Converts between an enum value and a boolean for radio button bindings.
/// </summary>
public class EnumToBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null || parameter is null)
        {
            return false;
        }

        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.Ordinal);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (parameter is null || value is not bool boolValue || !boolValue)
        {
            return System.Windows.Data.Binding.DoNothing;
        }

        return Enum.Parse(targetType, parameter.ToString()!, ignoreCase: false);
    }
}
