using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SalesManagement_SysDev;

// Displays the existing combined status caption as a label and count badge.
public sealed class StatusFilterCaption : Control
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(StatusFilterCaption), new PropertyMetadata(""));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }
}

public sealed class StatusFilterCaptionPart : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var parts = (value as string ?? "").Split('　', 2);
        return Equals(parameter, "Count") ? parts.ElementAtOrDefault(1) ?? "" : parts[0];
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
