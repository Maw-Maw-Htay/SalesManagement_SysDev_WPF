using System.Reflection;
using System.Windows;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckChumonListSelection()
    {
        var constructor = typeof(ChumonManagementViewModel).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(bool)], null)!;
        var model = (ChumonManagementViewModel)constructor.Invoke([false]);
        var load = typeof(ChumonManagementViewModel).GetMethod("ApplyLoadedRows",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var date = new DateTime(2026, 11, 25);
        var rows = Enumerable.Range(1, 25).Select(id => new OrderManagementRow
        {
            OrderId = id, CustomerId = id, Customer = $"顧客{id}",
            OfficeId = 1, Office = "北大阪営業所", OrderDate = date.AddDays(-id),
            State = id is 1 or 21 || id % 2 == 0 ? "未確定" : "確定済み", ManagementFlag = 0,
            Total = id == 25 ? 100_000m : id * 100m
        }).ToArray();
        load.Invoke(model, [rows]);
        Check(model.ResultCount == 25 && model.PageSize == 20 && model.Rows.Count == 20
            && model.PageCount == 2 && model.PageRangeText == "25件中1～20件を表示",
            "order list starts at 20 rows with the correct range");
        var viewConstructor = typeof(OrderManagementView).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(ChumonManagementViewModel)], null)!;
        var view = (OrderManagementView)viewConstructor.Invoke([model]);
        var host = new Window { Content = view, Width = 1180, Height = 700, Left = -30000, Top = -30000,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
        host.Show();
        host.UpdateLayout();
        FlushBindings();
        var count = Descendants<System.Windows.Controls.TextBlock>(view).Single(text => text.Name == "SelectionCount");
        var clear = Descendants<System.Windows.Controls.Button>(view).Single(button => button.Name == "ClearSelectionButton");
        var header = Descendants<System.Windows.Controls.Grid>(view).Single(grid => grid.Name == "ListHeader");
        Check(count.Visibility == Visibility.Collapsed && clear.Visibility == Visibility.Collapsed,
            "order selection controls are collapsed when no rows are checked");
        var rowButton = Descendants<System.Windows.Controls.Button>(view).First(button => Equals(button.Content, "⋯"));
        rowButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var rowMenu = rowButton.ContextMenu!;
        Check(rowMenu.IsOpen && rowMenu.PlacementTarget == rowButton
            && rowMenu.DataContext is OrderManagementRow
            && rowMenu.Items.OfType<System.Windows.Controls.MenuItem>().Select(item => item.Header)
                .SequenceEqual(new[] { "詳細を見る", "注文を確定する", "非表示にする" }),
            $"order row menu: open={rowMenu.IsOpen}, target={ReferenceEquals(rowMenu.PlacementTarget,rowButton)}, context={rowMenu.DataContext?.GetType().Name}, items={string.Join(",",rowMenu.Items.OfType<System.Windows.Controls.MenuItem>().Select(item=>item.Header))}");
        rowMenu.IsOpen = false;
        Check(model.PageLinks.Select(link => link.Number).SequenceEqual(new[] { 1, 2 })
            && model.PageLinks[0].IsCurrent,
            "order pagination exposes current and next page links");
        var initialHeaderHeight = header.ActualHeight;
        Render(view, "chumon-list");
        model.Rows[0].IsSelected = true;
        host.UpdateLayout();
        FlushBindings();
        Check(count.IsVisible && clear.IsVisible && clear.ActualHeight == 28
            && Math.Abs(header.ActualHeight - initialHeaderHeight) < 1,
            $"order selection controls: count={count.IsVisible}, clear={clear.IsVisible}/{clear.ActualHeight}, header={initialHeaderHeight}/{header.ActualHeight}");
        Render(view, "chumon-list-selection");
        model.GoToPageCommand.Execute(model.PageLinks[1]);
        Check(model.PageNumber == 2 && model.Rows.Count == 5 && model.Rows[0].OrderId == 21,
            "next page shows only the remaining orders");
        model.Rows[0].IsSelected = true;
        Check(model.SelectedCount == 2 && model.SelectionText == "2件選択中"
            && model.SelectedForConfirmation.Count == 2 && model.CanConfirm && model.CanHide,
            "order selection and confirmation include both pages");
        model.SortBy(nameof(OrderManagementRow.Total), System.ComponentModel.ListSortDirection.Descending);
        Check(model.PageSize == 20 && model.PageNumber == 1 && model.Rows[0].OrderId == 25
            && model.Rows[0].Total == 100_000m,
            "descending amount sort moves the highest order from page two to page one");
        Check(model.SelectedCount == 2 && model.Rows.Single(row => row.OrderId == 21).IsSelected
            && model.SelectedForConfirmation.Select(row => row.OrderId).ToHashSet().SetEquals([1, 21]),
            "sorting preserves checked orders across their new page positions");
        model.GoToPageCommand.Execute(model.PageLinks[1]);
        Check(model.Rows.Single(row => row.OrderId == 1).IsSelected,
            "checked order from the original first page remains selected after moving to page two");
        model.GoToPageCommand.Execute(model.PageLinks[0]);
        model.SortBy(nameof(OrderManagementRow.State), System.ComponentModel.ListSortDirection.Ascending);
        var stateSortedRows = new List<OrderManagementRow>();
        for (var page = 0; page < model.PageCount; page++)
        {
            model.GoToPageCommand.Execute(model.PageLinks[page]);
            stateSortedRows.AddRange(model.Rows);
        }
        var expectedStateOrder = rows.OrderBy(row => row.State).ThenByDescending(row => row.OrderId)
            .Select(row => (row.State, row.OrderId));
        Check(stateSortedRows.Select(row => (row.State, row.OrderId)).SequenceEqual(expectedStateOrder),
            "ascending order state sort is applied across every page before pagination");
        Check(stateSortedRows.Where(row => row.IsSelected).Select(row => row.OrderId).ToHashSet().SetEquals([1, 21])
            && model.SelectedCount == 2,
            "state sorting preserves checked orders across all pages");
        model.GoToPageCommand.Execute(model.PageLinks[0]);
        Check(ReferenceEquals(clear.Command, model.ClearSelectionCommand),
            "order clear button binds to the full selection command");
        clear.Command.Execute(null);
        host.UpdateLayout();
        FlushBindings();
        Check(count.Visibility == Visibility.Collapsed && clear.Visibility == Visibility.Collapsed,
            "order clear button immediately hides both selection controls");
        Check(!model.HasSelection && model.SelectedCount == 0 && !model.CanConfirm && !model.CanHide
            && rows.All(row => !row.IsSelected),
            "clear selection removes checked orders across every page");
        model.PageSize = 10;
        Check(model.PageNumber == 1 && model.PageCount == 3 && model.Rows.Count == 10,
            "changing order page size returns to the first page");
        model.NextPageCommand.Execute(null);
        model.QuickSearchText = "CH-000025";
        model.ClearConditions();
        Check(model.PageNumber == 1 && model.ResultCount == 25 && !model.HasSelection,
            "changing order conditions resets paging and selection");
        host.Close();
        var productStyle = (Style)assembly.GetType("SalesManagement_SysDev.OrderDetailDialog")!.GetMethod("ProductCellStyle",
            BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
        Check(productStyle.Setters.OfType<Setter>().Any(setter => setter.Property == System.Windows.Controls.TextBlock.TextWrappingProperty
                && Equals(setter.Value, TextWrapping.Wrap))
            && productStyle.Setters.OfType<Setter>().Any(setter => setter.Property == System.Windows.Controls.TextBlock.TextTrimmingProperty
                && Equals(setter.Value, TextTrimming.None)),
            "order detail preserves wrapped, untrimmed long product names");
    }
}
