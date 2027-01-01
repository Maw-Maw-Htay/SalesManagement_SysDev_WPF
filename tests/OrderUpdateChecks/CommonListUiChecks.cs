using System.Windows;
using System.Windows.Controls;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckCommonOrderListUi()
    {
        SetRole("管理者");
        var lastPage = 0;
        var model = new OrderManagementViewModel(() => { }, () => { }, () => { }, _ => { }, _ => { }, false,
            () => { }, () => { }, page => lastPage = page);
        var row = new OrderListRow { OrderId = 123, OfficeId = 1, EmployeeInOffice = true, LineCount = 1 };
        model.ShowPage([row], [], 400, 6);
        Check(model.PageLinks.Select(link => link.Number).SequenceEqual(new[] { 1, 0, 4, 5, 6, 7, 8, 0, 20 }),
            "order paging retains first/last pages and ellipses around the current page");
        Check(model.PageLinks.Single(link => link.IsCurrent).Number == 6 && model.PageSize == 20,
            "order paging retains the current page and default size");
        var surface = new StackPanel { DataContext = model };
        foreach (var name in new[] { "OrderManagement", "OrderList" })
            surface.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"/SalesManagement_SysDev;component/Resources/{name}.xaml", UriKind.Relative) });
        var pages = new ContentControl { Style = (Style)surface.FindResource("ManagementPageLinks") };
        surface.Children.Add(pages);
        var clear = new Button { Content = "解除", Style = (Style)surface.FindResource("OrderCompactClearSelection"),
            Command = model.ClearSelectionCommand };
        surface.Children.Add(clear);
        var anchor = new Button { Content = "⋯", DataContext = row };
        surface.Children.Add(anchor);
        var host = new Window { Content = surface, Width = 700, Height = 220, Left = -2000,
            WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        host.Show(); FlushBindings();
        try
        {
            var page7 = Descendants<Button>(pages).Single(button => Equals(button.Content, 7));
            Check(page7.Command?.CanExecute(page7.CommandParameter) == true, "order page link has an executable bound command");
            page7.Command!.Execute(page7.CommandParameter);
            Check(lastPage == 7, "shared page buttons still invoke the order page command with the selected page");
            model.ShowPage([row], [], 400, 7); FlushBindings();
            Check(model.PageLinks.Single(link => link.IsCurrent).Number == 7,
                "shared page template follows the order model after page replacement");
            row.IsChecked = true; FlushBindings();
            Check(model.HasSelection && clear.IsEnabled, "order checkbox selection enables the extracted clear style");
            clear.Command.Execute(null); FlushBindings();
            Check(!row.IsChecked && !model.HasSelection, "order clear-selection command still clears selected orders");
            var menu = new ContextMenu { Style = (Style)surface.FindResource("OrderRowActionMenu") };
            menu.Items.Add(new MenuItem { Header = "詳細を見る", Style = (Style)surface.FindResource("OrderRowMenuItem") });
            var menus = new ManagementMenuController();
            menus.Open(menu, anchor, surface); FlushBindings();
            Check(menu.IsOpen && ReferenceEquals(menu.DataContext, row) && ReferenceEquals(menu.PlacementTarget, anchor),
                "extracted menu controller retains the order row and anchor");
            menus.InvalidateAnchor(anchor);
            WaitUntil(() => !menu.IsOpen && menu.PlacementTarget == null && menu.CustomPopupPlacementCallback == null);
            Check(!menu.IsOpen && menu.PlacementTarget == null && menu.CustomPopupPlacementCallback == null,
                "order menu recycling closes and releases the old anchor");
            var controls = new StackPanel(); var range = new TextBlock();
            ManagementPagination.Arrange(controls, range, true);
            Check(Grid.GetRow(controls) == 1 && Grid.GetColumnSpan(controls) == 3 && Grid.GetColumnSpan(range) == 2,
                "shared pagination retains the order narrow-window layout");
            ManagementPagination.Arrange(controls, range, false);
            Check(Grid.GetRow(controls) == 0 && Grid.GetColumn(controls) == 1 && Grid.GetColumnSpan(range) == 1,
                "shared pagination returns to the centered order wide-window layout");
            CheckOrderMenuPlacement();
        }
        finally { host.Close(); }
    }
}
