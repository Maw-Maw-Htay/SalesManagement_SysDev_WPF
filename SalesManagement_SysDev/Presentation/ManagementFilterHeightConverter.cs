using System.Globalization;
using System.Windows.Data;

namespace SalesManagement_SysDev;

public sealed class ManagementFilterHeightConverter : IValueConverter, IMultiValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double height ? Math.Clamp(height * 0.42, 100, 285) : 260d;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length is not (3 or 4) || values[0] is not double height
            || values[1] is not double toolbarHeight || values[2] is not double statusHeight) return 100d;
        // Reserve the extra height used when the reference 40px toolbar and 36px tabs wrap.
        var summaryHeight = values.Length == 4 && values[3] is double summary ? summary : 0;
        var minimum = parameter as string == "86" ? 86 : 100;
        return Math.Clamp(height * 0.42 - Math.Max(0, toolbarHeight - 40)
            - Math.Max(0, statusHeight - 36) - summaryHeight, minimum, 285);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
