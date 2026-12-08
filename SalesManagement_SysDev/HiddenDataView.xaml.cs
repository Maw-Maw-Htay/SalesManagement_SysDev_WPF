using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

public partial class HiddenDataView : UserControl
{
    private readonly HiddenDataViewModel model;
    private readonly HashSet<DatePicker> invalidDates = [];

    public HiddenDataView() : this(new HiddenDataViewModel()) { }

    internal HiddenDataView(HiddenDataViewModel model)
    {
        this.model = model;
        InitializeComponent();
        DataContext = model;
        model.SearchUi.Cleared += () =>
        {
            invalidDates.Clear();
            FromPicker.Text = ToPicker.Text = "";
        };
    }

    private void View_Loaded(object sender, RoutedEventArgs e) => model.Activate();
    private void View_Unloaded(object sender, RoutedEventArgs e) => model.Deactivate();
    private void ToggleFilters_Click(object sender, RoutedEventArgs e) => model.IsFiltersExpanded = !model.IsFiltersExpanded;
    private void Reload_Click(object sender, RoutedEventArgs e) => model.Reload();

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

    private void SelectPage_Click(object sender, RoutedEventArgs e) => model.TogglePageSelection();

    private void Grid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        var descending = model.Sort(e.Column.SortMemberPath);
        foreach (var column in HiddenGrid.Columns) column.SortDirection = null;
        e.Column.SortDirection = descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
    }

    private async void RestoreSelection_Click(object sender, RoutedEventArgs e) => await ConfirmAsync(model.CheckedRows());

    private async void RestoreRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: HiddenDataSelection row } && row.Data.CanRestore)
            await ConfirmAsync([row.Data]);
    }

    private async Task ConfirmAsync(IReadOnlyList<HiddenDataRow> rows)
    {
        if (rows.Count == 0 || !model.CanSelect || Window.GetWindow(this) is not { } owner) return;
        var dialog = new RestoreConfirmationWindow(rows) { Owner = owner };
        if (dialog.ShowDialog() != true) return;
        await model.RestoreAsync(rows, dialog.Reason);
    }
}
