using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace SalesManagement_SysDev;

public sealed partial class OrderExportDialog : UserControl
{
    internal OrderExportDialog(OrderExportSettingsViewModel settings) : this((ManagementExportSettings)settings) { }

    internal OrderExportDialog(ManagementExportSettings settings)
    {
        InitializeComponent();
        DataContext = settings;
    }

    internal OrderExportSettingsViewModel Settings => (OrderExportSettingsViewModel)DataContext;
    internal event Action? DismissRequested;
    internal event Action? SaveRequested;

    private void FocusScope(object sender, RoutedEventArgs e)
    {
        if (excelFormatChoice.IsVisible) excelFormatChoice.Focus();
        else searchResultsScopeChoice.Focus();
    }

    private void CloseClick(object sender, RoutedEventArgs e) => DismissRequested?.Invoke();
    private void SaveClick(object sender, RoutedEventArgs e) => SaveRequested?.Invoke();

    private void DialogPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        DismissRequested?.Invoke();
    }
}

public sealed class OrderExportChoiceConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => Equals(value?.ToString(), parameter);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true && parameter is string choice && Enum.TryParse(targetType, choice, out var option)
            ? option! : Binding.DoNothing;
}
