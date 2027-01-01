using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckChumonListSelection(bool interactive = false)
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
        if (interactive)
        {
            var inputPreview = new Window
            {
                Title = "注文管理 — 入力検証", Content = view, Width = 1040, Height = 540,
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };
            inputPreview.ShowDialog();
            return;
        }
        var ordersGrid = (System.Windows.Controls.DataGrid)view.FindName("OrdersGrid");
        Check(ordersGrid.Columns.All(column => !Equals(column.Header, "管理状態"))
            && ordersGrid.Columns.Single(column => Equals(column.Header, "注文番号")).MinWidth >= 120,
            "normal orders show complete numbers without a management-state column");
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
        var bulkConfirm = (Button)view.FindName("BulkConfirmButton");
        var bulkHide = (Button)view.FindName("BulkHideButton");
        var toolbar = (ManagementSelectionToolbar)view.FindName("SelectionToolbar");
        var alert = (Grid)toolbar.Template.FindName("AlertPanel", toolbar);
        var alertText = (TextBlock)toolbar.Template.FindName("InlineValidation", toolbar);
        Check(bulkConfirm.IsVisible && bulkConfirm.IsEnabled && bulkHide.IsVisible && bulkHide.IsEnabled
            && alert.Visibility == Visibility.Collapsed, "bulk actions are clickable before any rows are checked");
        var windowCount = Application.Current.Windows.Count;
        var gridTopBeforeValidation = ordersGrid.TranslatePoint(new Point(), view).Y;
        bulkHide.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        FlushBindings();
        Check(alert.IsVisible && toolbar.HasValidation && alertText.Text == "非表示にする注文を選択してください。" && toolbar.ValidationText == alertText.Text
            && Application.Current.Windows.Count == windowCount && !model.IsBusy,
            "empty hide shows an inline alert without starting an operation or opening a dialog");
        Check(Math.Abs(ordersGrid.TranslatePoint(new Point(), view).Y - gridTopBeforeValidation) < .1
            && ((ManagementSelectionToolbar)view.FindName("SelectionToolbar")).ActualHeight == 40,
            "order inline validation stays in the fixed common toolbar without shifting the table");
        bulkConfirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        FlushBindings();
        Check(alert.IsVisible && toolbar.HasValidation && alertText.Text == "確定する注文を選択してください。" && toolbar.ValidationText == alertText.Text
            && Application.Current.Windows.Count == windowCount && !model.IsBusy,
            "empty confirmation shows its own inline alert without starting an operation or opening a dialog");
        Render(view, "chumon-list-empty-selection");
        model.SelectTab(1);
        FlushBindings();
        Check(alert.Visibility == Visibility.Collapsed, "changing tabs clears the inline alert");
        model.SelectTab(0);
        host.UpdateLayout();
        FlushBindings();
        Check(model.PageLinks.Select(link => link.Number).SequenceEqual(new[] { 1, 2 })
            && model.PageLinks[0].IsCurrent,
            "order pagination exposes current and next page links");
        var initialHeaderHeight = header.ActualHeight;
        Render(view, "chumon-list");
        bulkConfirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        model.Rows[0].IsSelected = true;
        host.UpdateLayout();
        FlushBindings();
        Check(count.IsVisible && clear.IsVisible && clear.ActualHeight == 28 && alert.Visibility == Visibility.Collapsed && !model.HasSelectionWarning
            && Math.Abs(header.ActualHeight - initialHeaderHeight) < 1,
            $"order selection controls: count={count.IsVisible}, clear={clear.IsVisible}/{clear.ActualHeight}, header={initialHeaderHeight}/{header.ActualHeight}");
        Render(view, "chumon-list-selection");
        Check(ordersGrid.SelectedItems.Count == 1 && model.PageSelectionState == null,
            "the checkbox selects the same grid row and makes the header indeterminate");
        ordersGrid.SelectedItems.Add(model.Rows[1]);
        Check(model.SelectedCount == 2 && model.SelectionText == "2件選択中" && model.Rows[1].IsSelected,
            "multiple native grid selections update checkboxes and the selected count");
        ordersGrid.SelectedItems.Remove(model.Rows[0]);
        Check(model.SelectedCount == 1 && !model.Rows[0].IsSelected,
            "deselecting a grid row unchecks its checkbox");
        var headerCheckBox = Descendants<CheckBox>(ordersGrid).Single(checkBox =>
            System.Windows.Automation.AutomationProperties.GetName(checkBox) == "表示中の注文をすべて選択／解除");
        headerCheckBox.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(model.PageSelectionState == true && ordersGrid.SelectedItems.Count == 20,
            "header selection targets exactly the visible page");
        headerCheckBox.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(model.PageSelectionState == false && ordersGrid.SelectedItems.Count == 0,
            "the checked header clears the current page");
        model.ToggleSelectVisible(true);
        model.GoToPageCommand.Execute(model.PageLinks[1]);
        Check(model.PageNumber == 2 && model.Rows.Count == 5 && model.Rows[0].OrderId == 21
            && model.SelectedCount == 0 && ordersGrid.SelectedItems.Count == 0,
            "moving to the next page clears both the model and grid selection");
        model.Rows[0].IsSelected = true;
        model.GoToPageCommand.Execute(model.PageLinks[0]);
        Check(!model.HasSelection && rows.All(row => !row.IsSelected),
            "selection does not carry back from the second page");
        model.SortBy(nameof(OrderManagementRow.Total), System.ComponentModel.ListSortDirection.Descending);
        Check(model.PageSize == 20 && model.PageNumber == 1 && model.Rows[0].OrderId == 25
            && model.Rows[0].Total == 100_000m,
            "descending amount sort moves the highest order from page two to page one");
        model.SortBy(nameof(OrderManagementRow.State), System.ComponentModel.ListSortDirection.Ascending);
        var stateSortedRows = new List<OrderManagementRow>();
        for (var page = 1; page <= model.PageCount; page++)
        {
            model.ShowPage(page);
            stateSortedRows.AddRange(model.Rows);
        }
        var expectedStateOrder = rows.OrderBy(row => row.State).ThenByDescending(row => row.OrderId)
            .Select(row => (row.State, row.OrderId));
        Check(stateSortedRows.Select(row => (row.State, row.OrderId)).SequenceEqual(expectedStateOrder),
            "ascending order state sort is applied across every page before pagination");
        model.GoToPageCommand.Execute(model.PageLinks[0]);
        model.Rows[0].IsSelected = true;
        Check(ReferenceEquals(clear.Command, model.ClearSelectionCommand),
            "order clear button binds to the full selection command");
        clear.Command.Execute(null);
        host.UpdateLayout();
        FlushBindings();
        Check(count.Visibility == Visibility.Collapsed && clear.Visibility == Visibility.Collapsed,
            "order clear button immediately hides both selection controls");
        Check(!model.HasSelection && model.SelectedCount == 0 && bulkConfirm.IsEnabled && bulkHide.IsEnabled
            && model.CanConfirm && model.CanHide && rows.All(row => !row.IsSelected),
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
        refresh.Invoke(model, [false, 1]);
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
        model.ClearConditions();
        ((System.Windows.Controls.MenuItem)view.FindName("ConfirmedTab"))
            .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        model.ToggleSelectVisible(true);
        Check(model.ResultCount == model.ConfirmedCount && model.SelectedCount == model.Rows.Count
            && bulkHide.IsEnabled && bulkConfirm.Visibility == Visibility.Collapsed,
            "confirmed orders can be selected for hiding without showing confirmation");
        host.UpdateLayout();
        FlushBindings();
        var confirmedMenu = Descendants<System.Windows.Controls.Button>(view).First(button => Equals(button.Content, "⋯"));
        confirmedMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        FlushBindings();
        Check(confirmedMenu.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>()
            .Where(item => item.Visibility == Visibility.Visible).Select(item => item.Header)
            .SequenceEqual(new[] { "詳細を見る", "非表示にする" }), "confirmed row menu offers details and hide only");
        confirmedMenu.ContextMenu.IsOpen = false;
        model.SelectTab(1);
        Check(model.ResultCount == model.PendingCount && !model.HasSelection, "pending tab count matches its rows");
        model.SelectTab(0);
        Check(model.ResultCount == model.AllCount && model.AllCount == model.PendingCount + model.ConfirmedCount,
            "all status counts match the active order data");
        host.Close();
        CheckChumonDetailLayout(model);
    }

    private static void CheckChumonDetailLayout(ChumonManagementViewModel model)
    {
        var row = new OrderManagementRow { OrderId = 177 };
        var available = new OrderLineView(1, "PRODUCT-CODE-00000001", "長い商品名の表示を検証するテスト商品", 2, 1000, 2000,
            new(InventoryStockState.Available, 2), 2, 1);
        var missing = new OrderLineView(2, "P-000002", "在庫未登録のテスト商品", 3, 2000, 6000,
            new(InventoryStockState.MissingRecord), 3, 2);
        var detail = new OrderDetailView(177, 4, "検証用顧客", "000-0000-0000", "大阪府大阪市", "大阪営業所",
            DateTime.Today.AddDays(-2), DateTime.Today.AddDays(-1), "未確定", "通常表示", 5, 8000, [available, missing]);
        var dialog = new OrderDetailDialog(detail, model, row, null) { ShowActivated = false };
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Left = -30000;
        dialog.Top = -30000;
        dialog.Show();
        dialog.UpdateLayout();
        FlushBindings();
        var grid = (System.Windows.Controls.DataGrid)dialog.FindName("LinesGrid");
        var customerFields = (ItemsControl)dialog.FindName("CustomerFields");
        Check(Descendants<HeaderedContentControl>(customerFields).Select(field => field.Header)
            .SequenceEqual(new[] { "顧客ID", "顧客名", "電話番号", "住所" })
            && Descendants<TextBlock>(customerFields).Any(value => value.Text == "C-0004")
            && Descendants<TextBlock>(customerFields).Any(value => value.Text == detail.CustomerName
                && value.FontWeight == FontWeights.Bold && value.TextWrapping == TextWrapping.Wrap),
            "customer information shows the formatted ID, bold name, phone and address in order");
        var search = (SearchBarControl)dialog.FindName("ProductSearch");
        var confirm = (System.Windows.Controls.Button)dialog.FindName("ConfirmButton");
        Check(grid.Columns.Select(column => column.Header).SequenceEqual(
            new[] { "No.", "商品コード", "商品名", "単価", "数量", "小計", "現在庫", "在庫確認" }),
            "detail grid has separate product codes and names, amount and inventory columns");
        Check(detail.IsOverdue && detail.ProductCount == 2 && detail.TotalQuantity == 5 && !confirm.IsEnabled,
            "detail counts all products and disables confirmation for missing stock");
        var productStyle = ((System.Windows.Controls.DataGridTextColumn)grid.Columns[2]).ElementStyle;
        Check(productStyle.Setters.OfType<Setter>().Any(setter => setter.Property == System.Windows.Controls.TextBlock.TextWrappingProperty
            && Equals(setter.Value, TextWrapping.Wrap)), "long product text wraps in the detail grid");
        Render((FrameworkElement)dialog.Content, "chumon-detail");
        search.Text = "長い商品名";
        Check(grid.Items.Count == 1 && ReferenceEquals(grid.Items[0], available) && detail.Total == 8000 && !confirm.IsEnabled,
            "product-name search retains order total and the original stock validation");
        search.Text = "p-000002";
        Check(grid.Items.Count == 1 && ReferenceEquals(grid.Items[0], missing), "product-code search is case insensitive");
        search.Text = "";
        var darkSurface = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(17, 28, 46));
        dialog.Resources["ThemeSurface"] = darkSurface;
        dialog.Resources["ThemeCanvas"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 39, 60));
        dialog.Resources["ThemeText"] = System.Windows.Media.Brushes.WhiteSmoke;
        dialog.Resources["ThemeSecondaryText"] = System.Windows.Media.Brushes.LightGray;
        dialog.Resources["ThemeBorder"] = System.Windows.Media.Brushes.SlateGray;
        dialog.Resources["ThemeDangerText"] = System.Windows.Media.Brushes.LightPink;
        dialog.UpdateLayout();
        FlushBindings();
        Check(((System.Windows.Controls.Border)dialog.Content).Background == darkSurface
            && grid.Background == darkSurface && grid.Foreground == System.Windows.Media.Brushes.WhiteSmoke
            && search.Background == darkSurface && search.Foreground == System.Windows.Media.Brushes.WhiteSmoke,
            "detail surface, product search and table follow dark palette overrides");
        Render((FrameworkElement)dialog.Content, "chumon-detail-dark-palette");
        dialog.Close();

        var single = new OrderDetailDialog(detail with { Lines = [available], Total = 2000 }, model, row, null);
        var singleConfirm = (System.Windows.Controls.Button)single.FindName("ConfirmButton");
        Check(singleConfirm.Visibility == Visibility.Visible && singleConfirm.IsEnabled, "valid single-product order can be confirmed");
        single.Close();
        var confirmed = new OrderDetailDialog(detail with { State = "確定済み" }, model, row, null, readOnly: true);
        Check(((System.Windows.Controls.Button)confirmed.FindName("ConfirmButton")).Visibility == Visibility.Collapsed
            && ((System.Windows.Controls.Button)confirmed.FindName("HideButton")).Visibility == Visibility.Collapsed,
            "read-only confirmed snapshot exposes no write actions");
        confirmed.Close();
        CheckChumonDetailScrolling(model, row, detail, available);
        var preview = new ChumonConfirmationPreview();
        var first = detail with { Lines = [available], Total = 2000 };
        Check(preview.Evaluate(row, first) && preview.EligibleCount == 1 && preview.EligibleTotal == "¥2,000",
            "single eligible order uses its saved total");
        var second = new OrderManagementRow { OrderId = 178 };
        Check(!preview.Evaluate(second, first with { OrderId = 178 })
            && preview.Blocked.Single().Issues.Single().Shortage == 2 && preview.EligibleTotal == "¥2,000",
            "bulk preview excludes stock already allocated to an earlier eligible order");
        var allEligible = new ChumonConfirmationPreview();
        var ample = first with { Lines = [available with { Stock = new(InventoryStockState.Available, 4) }] };
        Check(allEligible.Evaluate(row, ample) && allEligible.Evaluate(second, ample with { OrderId = 178 })
            && allEligible.EligibleCount == 2 && allEligible.BlockedCount == 0 && allEligible.EligibleTotal == "¥4,000",
            "bulk preview accepts both orders when the shared balance covers the combined demand");
        var unavailable = new ChumonConfirmationPreview();
        Check(!unavailable.Evaluate(row, detail) && !unavailable.CanConfirm
            && unavailable.Blocked.Single().Issues.Single().Current == "未登録"
            && unavailable.Blocked.Single().Issues.Single().Shortage == null,
            "all-ineligible selection preserves missing stock without a numeric shortage");
        var confirmation = new ChumonConfirmationDialog(preview, null) { ShowActivated = false };
        confirmation.Show();
        confirmation.UpdateLayout();
        FlushBindings();
        var toggle = Descendants<ToggleButton>(confirmation).Single(button => Equals(button.Content, "明細"));
        Check(toggle.IsChecked == false, "confirmation stock details start collapsed");
        toggle.IsChecked = true;
        confirmation.UpdateLayout();
        Check(Descendants<TextBlock>(confirmation).Any(text => text.Text == available.ProductName && text.ActualWidth > 0)
            && Descendants<TextBlock>(confirmation).Any(text => text.Text == "エラー理由" && text.ActualWidth > 0),
            "blocked stock details expand with the product name and error reason columns");
        Render((FrameworkElement)confirmation.Content, "chumon-confirmation");
        confirmation.Close();
    }

    private static void CheckChumonDetailScrolling(ChumonManagementViewModel model, OrderManagementRow row,
        OrderDetailView detail, OrderLineView available)
    {
        var lines = Enumerable.Range(1, 60).Select(number => available with
        {
            Number = number, ProductId = number, ProductCode = $"P-{number:000000}"
        }).ToArray();
        var dialog = new OrderDetailDialog(detail with { Lines = lines, Total = lines.Sum(line => line.LineTotal) }, model, row, null)
        {
            ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000
        };
        dialog.Show();
        dialog.UpdateLayout();
        FlushBindings();
        var grid = (DataGrid)dialog.FindName("LinesGrid");
        var body = Descendants<ScrollViewer>(grid).Single();
        var tableHeader = Descendants<DataGridColumnHeadersPresenter>(grid).Single();
        var title = (FrameworkElement)dialog.FindName("TitleBar");
        var footer = (FrameworkElement)dialog.FindName("Footer");
        var origin = new Point(0, 0);
        var titlePosition = title.TranslatePoint(origin, dialog);
        var footerPosition = footer.TranslatePoint(origin, dialog);
        var headerPosition = tableHeader.TranslatePoint(origin, dialog);
        Check(body.ScrollableHeight > body.ViewportHeight
            && body.ComputedVerticalScrollBarVisibility == Visibility.Visible
            && ((ScrollViewer)dialog.FindName("InformationScroll")).ComputedVerticalScrollBarVisibility == Visibility.Collapsed,
            "many products use the detail grid scrollbar");
        body.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
        {
            RoutedEvent = Mouse.MouseWheelEvent
        });
        dialog.UpdateLayout();
        FlushBindings();
        Check(body.VerticalOffset > 0, "mouse wheel scrolls the product grid");
        body.ScrollToEnd();
        dialog.UpdateLayout();
        FlushBindings();
        var lastRow = (DataGridRow?)grid.ItemContainerGenerator.ContainerFromIndex(lines.Length - 1);
        Check(Math.Abs(body.VerticalOffset - body.ScrollableHeight) < 1 && lastRow != null
            && lastRow.TranslatePoint(new Point(0, lastRow.ActualHeight), dialog).Y <= footerPosition.Y
            && tableHeader.TranslatePoint(origin, dialog) == headerPosition
            && title.TranslatePoint(origin, dialog) == titlePosition && footer.TranslatePoint(origin, dialog) == footerPosition,
            "the last product is reachable with the table header, title and footer fixed");
        Render((FrameworkElement)dialog.Content, "chumon-detail-scrolled");
        dialog.Width = dialog.MinWidth;
        dialog.Height = dialog.MinHeight;
        dialog.UpdateLayout();
        FlushBindings();
        Check(grid.ActualHeight > tableHeader.ActualHeight && footer.TranslatePoint(origin, dialog).Y < dialog.ActualHeight
            && grid.Columns.All(column => column.ActualWidth >= column.MinWidth),
            "the minimum dialog size leaves space for products and keeps the footer visible");
        dialog.Close();
    }
}
