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
            DeliveryDate = id % 7 == 0 ? null : date.AddDays(id % 5 - 2),
            State = id is 1 or 21 || id % 2 == 0 ? "未確定" : "確定済み", ManagementFlag = 0,
            Total = id == 25 ? 100_000m : id * 100m
        }).ToArray();
        model.SelectTab(0); // Exercise pagination across all visible orders.
        load.Invoke(model, [rows]);
        Check(model.ResultCount == 25 && model.PageSize == 20 && model.Rows.Count == 20
            && model.PageCount == 2 && model.PageRangeText == "25件中1～20件を表示",
            "order list starts at 20 rows with the correct range");
        var viewConstructor = typeof(OrderManagementView).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(ChumonManagementViewModel)], null)!;
        var view = (OrderManagementView)viewConstructor.Invoke([model]);
        var ordersGrid = (System.Windows.Controls.DataGrid)view.FindName("OrdersGrid");
        var orderDateColumn = ordersGrid.Columns.Single(column => Equals(column.Header, "注文日"));
        var deliveryDateColumn = ordersGrid.Columns.Single(column => Equals(column.Header, "納期"));
        Check(ordersGrid.Columns.IndexOf(orderDateColumn) < ordersGrid.Columns.IndexOf(deliveryDateColumn)
            && orderDateColumn.SortMemberPath == nameof(OrderManagementRow.OrderDate)
            && deliveryDateColumn.SortMemberPath == nameof(OrderManagementRow.DeliveryDate)
            && orderDateColumn.MinWidth >= 90 && deliveryDateColumn.MinWidth >= 90,
            "order date and delivery date have separate, sortable columns with readable widths");
        model.IsFiltersExpanded = true;
        var host = new Window { Content = view, Width = 1180, Height = 700, Left = -30000, Top = -30000,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
        host.Show();
        host.UpdateLayout();
        FlushBindings();
        var count = Descendants<System.Windows.Controls.TextBlock>(view).Single(text => text.Name == "SelectionCount");
        var clear = Descendants<System.Windows.Controls.Button>(view).Single(button => button.Name == "ClearSelectionButton");
        var hideSelected = Descendants<System.Windows.Controls.Button>(view).Single(button => Equals(button.Content, "選択を非表示"));
        var confirmSelected = Descendants<System.Windows.Controls.Button>(view).Single(button => Equals(button.Content, "選択を確定"));
        var header = Descendants<System.Windows.Controls.Grid>(view).Single(grid => grid.Name == "ListHeader");
        Check(count.Visibility == Visibility.Collapsed && clear.Visibility == Visibility.Collapsed,
            "order selection controls are collapsed when no rows are checked");
        Check(hideSelected.IsEnabled && confirmSelected.IsEnabled && model.CanHide && model.CanConfirm,
            "bulk selection actions stay enabled with no rows checked");
        confirmSelected.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(model.HasSelectionWarning && model.SelectionWarningText == "確定する受注を1件以上選択してください。",
            "confirm with no selection shows the inline warning");
        hideSelected.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(model.SelectionWarningText == "非表示にする受注を1件以上選択してください。",
            "hide with no selection replaces the inline warning");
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
            && header.ActualHeight <= initialHeaderHeight + 1 && !model.HasSelectionWarning,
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
        Check(!model.HasSelection && model.SelectedCount == 0 && model.CanConfirm && model.CanHide
            && rows.All(row => !row.IsSelected),
            "clear selection removes checked orders across every page");

        OrderManagementRow[] ReadAllRows()
        {
            var result = new List<OrderManagementRow>();
            for (var page = 1; page <= model.PageCount; page++)
            {
                model.ShowPage(page);
                result.AddRange(model.Rows);
            }
            return result.ToArray();
        }

        model.SortBy(nameof(OrderManagementRow.OrderDate), System.ComponentModel.ListSortDirection.Ascending);
        var orderDateAscending = ReadAllRows();
        Check(orderDateAscending.Select(row => row.OrderId).SequenceEqual(rows
                .OrderBy(row => row.OrderDate).ThenByDescending(row => row.OrderId).Select(row => row.OrderId))
            && orderDateColumn.SortDirection == System.ComponentModel.ListSortDirection.Ascending
            && deliveryDateColumn.SortDirection == null,
            "order date sorts ascending independently and activates only its header");
        model.SortBy(nameof(OrderManagementRow.OrderDate), System.ComponentModel.ListSortDirection.Descending);
        Check(ReadAllRows().Select(row => row.OrderId).SequenceEqual(rows
                .OrderByDescending(row => row.OrderDate).ThenByDescending(row => row.OrderId).Select(row => row.OrderId)),
            "order date sorts descending");

        model.SortBy(nameof(OrderManagementRow.DeliveryDate), System.ComponentModel.ListSortDirection.Ascending);
        var deliveryAscending = ReadAllRows();
        Check(deliveryAscending.Select(row => row.OrderId).SequenceEqual(rows
                .OrderBy(row => row.DeliveryDate).ThenByDescending(row => row.OrderId).Select(row => row.OrderId))
            && deliveryAscending.First().DeliveryDate == null
            && deliveryDateColumn.SortDirection == System.ComponentModel.ListSortDirection.Ascending
            && orderDateColumn.SortDirection == null,
            "delivery date sorts ascending with unset dates first and activates only its header");
        model.SortBy(nameof(OrderManagementRow.DeliveryDate), System.ComponentModel.ListSortDirection.Descending);
        var deliveryDescending = ReadAllRows();
        Check(deliveryDescending.Select(row => row.OrderId).SequenceEqual(rows
                .OrderByDescending(row => row.DeliveryDate).ThenByDescending(row => row.OrderId).Select(row => row.OrderId))
            && deliveryDescending.Last().DeliveryDate == null,
            "delivery date sorts descending with unset dates last");

        var refresh = typeof(ChumonManagementViewModel).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!;
        model.CustomerFilter = "顧客2";
        refresh.Invoke(model, [false]);
        model.SortBy(nameof(OrderManagementRow.DeliveryDate), System.ComponentModel.ListSortDirection.Ascending);
        var filteredSortedRows = ReadAllRows();
        var expectedFilteredRows = rows.Where(row => row.Customer.Contains("顧客2", StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(row => row.DeliveryDate).ThenByDescending(row => row.OrderId).Select(row => row.OrderId);
        Check(filteredSortedRows.All(row => row.Customer.Contains("顧客2", StringComparison.CurrentCultureIgnoreCase))
            && filteredSortedRows.Select(row => row.OrderId).SequenceEqual(expectedFilteredRows)
            && model.ResultCount == rows.Count(row => row.Customer.Contains("顧客2", StringComparison.CurrentCultureIgnoreCase)),
            "delivery date sorting preserves the customer search results");
        model.ClearConditions();

        model.PageSize = 10;
        Check(model.PageNumber == 1 && model.PageCount == 3 && model.Rows.Count == 10,
            "changing order page size returns to the first page");
        model.NextPageCommand.Execute(null);
        model.QuickSearchText = "CH-000025";
        model.ClearConditions();
        Check(model.PageNumber == 1 && model.ResultCount == 25 && !model.HasSelection,
            "changing order conditions resets paging and selection");
        var orderButtons = Descendants<System.Windows.Controls.WrapPanel>(view)
            .Single(panel => panel.Name == "OrderQuickRanges").Children.OfType<System.Windows.Controls.Primitives.ToggleButton>().ToArray();
        var deliveryButtons = Descendants<System.Windows.Controls.WrapPanel>(view)
            .Single(panel => panel.Name == "DeliveryQuickRanges").Children.OfType<System.Windows.Controls.Primitives.ToggleButton>().ToArray();
        var today = DateTime.Today;
        void ClickQuickDate(System.Windows.Controls.Primitives.ToggleButton[] buttons, string tag) =>
            buttons.Single(button => Equals(button.Tag, tag)).RaiseEvent(
                new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var tabBeforeOrderQuickDate = model.ActiveTab;
        Check(orderButtons.Select(button => button.Content).SequenceEqual(["今日", "直近7日", "今月", "全期間"])
            && deliveryButtons.Select(button => button.Content).SequenceEqual(["今日", "直近7日", "今月", "全期間"]),
            "order date and delivery each show the four quick date buttons");
        ClickQuickDate(orderButtons, "Today");
        Check(model.FromDate?.Date == today && model.ToDate?.Date == today
            && orderButtons.Single(button => Equals(button.Tag, "Today")).IsChecked == true,
            "order date Today sets both endpoints to today");
        ClickQuickDate(orderButtons, "SevenDays");
        Check(model.FromDate?.Date == today.AddDays(-6) && model.ToDate?.Date == today
            && orderButtons.Single(button => Equals(button.Tag, "SevenDays")).IsChecked == true,
            "order date SevenDays sets the trailing seven-day range");
        ClickQuickDate(orderButtons, "Month");
        Check(model.FromDate?.Date == new DateTime(today.Year, today.Month, 1) && model.ToDate?.Date == today,
            "order date Month sets the first day of this month through today");
        Check(orderButtons.Single(button => Equals(button.Tag, "Month")).IsChecked == true,
            "the selected quick date button is highlighted");
        Check(model.ActiveTab == tabBeforeOrderQuickDate,
            "order date presets leave the selected status tab unchanged");
        ClickQuickDate(orderButtons, "All");
        Check(model.FromDate == null && model.ToDate == null
            && orderButtons.Single(button => Equals(button.Tag, "All")).IsChecked == true,
            "order date All clears only the order date range");

        var manualDate = today.AddDays(-14);
        var orderDateFrom = Descendants<System.Windows.Controls.DatePicker>(view)
            .Single(picker => System.Windows.Automation.AutomationProperties.GetName(picker) == "注文日（開始）");
        var orderDateTo = Descendants<System.Windows.Controls.DatePicker>(view)
            .Single(picker => System.Windows.Automation.AutomationProperties.GetName(picker) == "注文日（終了）");
        orderDateFrom.Text = manualDate.ToString("yyyy/MM/dd");
        System.Windows.Input.Keyboard.Focus(orderDateTo);
        FlushBindings();
        Check(model.FromDate?.Date == manualDate,
            "manually entered order date updates the bound search condition");
        Check(orderButtons.All(button => button.IsChecked != true) && model.ActiveTab == tabBeforeOrderQuickDate,
            "manual order dates clear the preset highlight without changing the status tab");

        model.SelectTab(1);
        var orderFromBeforeDeliveryQuickDate = model.FromDate;
        var orderToBeforeDeliveryQuickDate = model.ToDate;
        var activeTabBeforeDeliveryQuickDate = model.ActiveTab;
        ClickQuickDate(deliveryButtons, "Month");
        Check(model.DeliveryFrom?.Date == new DateTime(today.Year, today.Month, 1) && model.DeliveryTo?.Date == today
            && model.FromDate == orderFromBeforeDeliveryQuickDate && model.ToDate == orderToBeforeDeliveryQuickDate
            && model.ActiveTab == activeTabBeforeDeliveryQuickDate
            && deliveryButtons.Single(button => Equals(button.Tag, "Month")).IsChecked == true,
            "delivery Month leaves order dates and the selected status tab unchanged");
        ClickQuickDate(deliveryButtons, "Today");
        Check(model.DeliveryFrom?.Date == today && model.DeliveryTo?.Date == today
            && deliveryButtons.Single(button => Equals(button.Tag, "Today")).IsChecked == true,
            "delivery Today sets both endpoints to today");
        ClickQuickDate(deliveryButtons, "SevenDays");
        Check(model.DeliveryFrom?.Date == today.AddDays(-6) && model.DeliveryTo?.Date == today
            && deliveryButtons.Single(button => Equals(button.Tag, "SevenDays")).IsChecked == true,
            "delivery SevenDays sets the trailing seven-day range");
        var deliveryDateTo = Descendants<System.Windows.Controls.DatePicker>(view)
            .Single(picker => System.Windows.Automation.AutomationProperties.GetName(picker) == "納期（終了）");
        var manualDeliveryDate = today.AddDays(-1);
        deliveryDateTo.Text = manualDeliveryDate.ToString("yyyy/MM/dd");
        FlushBindings();
        Check(model.DeliveryFrom?.Date == today.AddDays(-6) && model.DeliveryTo?.Date == manualDeliveryDate,
            "manually entered delivery date updates the bound search condition");
        Check(deliveryButtons.All(button => button.IsChecked != true),
            "manual delivery dates clear only the delivery preset highlight");

        ClickQuickDate(deliveryButtons, "All");
        Check(model.DeliveryFrom == null && model.DeliveryTo == null
            && model.FromDate == orderFromBeforeDeliveryQuickDate && model.ToDate == orderToBeforeDeliveryQuickDate
            && model.ActiveTab == activeTabBeforeDeliveryQuickDate
            && deliveryButtons.Single(button => Equals(button.Tag, "All")).IsChecked == true,
            "delivery All clears only delivery dates and preserves order dates and status tab");
        var firstOfMonth = new DateTime(2026, 12, 1);
        var seventhOfMonth = new DateTime(2026, 12, 7);
        Check(OrderManagementView.IdentifyQuickRangePreset(firstOfMonth, firstOfMonth, firstOfMonth, "Month") == "Month"
            && OrderManagementView.IdentifyQuickRangePreset(firstOfMonth, firstOfMonth, firstOfMonth, "Today") == "Today",
            "the clicked Today or Month preset remains selected when both ranges are one day");
        Check(OrderManagementView.IdentifyQuickRangePreset(firstOfMonth, seventhOfMonth, seventhOfMonth, "Month") == "Month"
            && OrderManagementView.IdentifyQuickRangePreset(firstOfMonth, seventhOfMonth, seventhOfMonth, "SevenDays") == "SevenDays",
            "the clicked Month or SevenDays preset remains selected when both ranges are seven days");

        model.OfficeFilter = 1;
        model.FromDate = today.AddDays(-6);
        model.ToDate = today;
        model.QuickSearchText = "顧客1";
        model.SelectTab(1);
        model.SortBy(nameof(OrderManagementRow.State), System.ComponentModel.ListSortDirection.Descending);
        var sortBeforeChipRemoval = (model.SortColumn, model.SortDirection);
        var officeChip = model.SearchUi.Chips.Single(chip => chip.Text.StartsWith("営業所：", StringComparison.Ordinal));
        officeChip.RemoveCommand.Execute(null);
        Check(model.OfficeFilter == -1 && model.FromDate?.Date == today.AddDays(-6) && model.ToDate?.Date == today,
            "removing only the chumon office chip retains its date filter");
        Check(model.SortColumn == sortBeforeChipRemoval.SortColumn && model.SortDirection == sortBeforeChipRemoval.SortDirection
            && model.ActiveTab == 1 && model.QuickSearchText == "顧客1",
            "removing chumon office preserves sort, status tab, and keyword");
        Check(model.SearchUi.Chips.Any(chip => chip.Text.StartsWith("注文期間：", StringComparison.Ordinal)),
            "remaining chumon date condition stays visible as a chip");
        model.SearchUi.ClearCommand.Execute(null);
        Check(model.FromDate == null && model.ToDate == null && model.QuickSearchText == ""
            && model.ActiveTab == 1 && model.SortColumn == sortBeforeChipRemoval.SortColumn
            && model.SortDirection == sortBeforeChipRemoval.SortDirection,
            "clear all removes chumon search conditions while preserving status tab and sort");
        model.SelectTab(0);
        model.ClearConditions();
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
