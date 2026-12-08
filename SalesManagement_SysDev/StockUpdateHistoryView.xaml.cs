using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

public partial class StockUpdateHistoryView : UserControl
{
    private readonly StockUpdateHistoryViewModel model = new();
    private readonly HashSet<DatePicker> invalidDates = [];

    public StockUpdateHistoryView()
    {
        InitializeComponent();
        DataContext = model;
        model.SearchUi.Cleared += invalidDates.Clear;
    }

    private void View_Loaded(object sender, RoutedEventArgs e) => model.Activate();
    private void View_Unloaded(object sender, RoutedEventArgs e) => model.Deactivate();
    private void ToggleFilters_Click(object sender, RoutedEventArgs e) => model.IsFiltersExpanded = !model.IsFiltersExpanded;

    private void Date_Invalid(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        if (sender is DatePicker picker) invalidDates.Add(picker);
        model.SetInvalidDate(invalidDates.Count > 0);
    }

    private void Date_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (sender is DatePicker picker && invalidDates.Remove(picker)) model.SetInvalidDate(invalidDates.Count > 0);
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        invalidDates.Clear();
        StartDate.Text = EndDate.Text = "";
        model.ClearFilters();
    }
}
