using System.Globalization;
using System.Windows.Data;

namespace CenterStage.WPF.Converters;

/// <summary>Converts between an enum value and a boolean for radio button bindings.</summary>
public class EnumToBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is not null && parameter is not null &&
        string.Equals(value.ToString(), parameter.ToString(), StringComparison.Ordinal);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        parameter is not null && value is true
            ? Enum.Parse(targetType, parameter.ToString()!, ignoreCase: false)
            : System.Windows.Data.Binding.DoNothing;
}
