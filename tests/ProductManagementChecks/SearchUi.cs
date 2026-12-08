using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckManagementSearchUi()
    {
        AppSession.Employee = null; // Every service must reject before accessing the live database.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        foreach (var name in new[] { "Colors", "Typography", "Controls", "IconResources", "Layouts" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri($"/SalesManagement_SysDev;component/Resources/{name}.xaml", UriKind.Relative) });
        using var errors = new System.IO.StringWriter();
        var listener = new TextWriterTraceListener(errors);
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        var host = new Window { Width = 1200, Height = 760, ShowInTaskbar = false, ShowActivated = false,
            Left = -3000, Top = -3000, WindowStartupLocation = WindowStartupLocation.Manual };
        try
        {
            var customer = new CustomerManagementViewModel(() => ([], [new CustomerOffice(2, "兵庫営業所")]));
            var employee = new EmployeeManagementViewModel(() => new EmployeeDirectory([], [new(2, "兵庫営業所")], [new(3, "管理者", "管理者")]));
            var product = new ProductManagementViewModel(() => new ProductCatalog([], [new(2, "試験メーカー")], [new(4, "電子機器")]));
            var arrivalView = new ArrivalManagementView();
            var arrival = (ArrivalManagementViewModel)arrivalView.DataContext;
            var shipmentView = new ShipmentManagementView();
            var shipment = (ShipmentManagementViewModel)shipmentView.DataContext;
            var salesView = new SalesManagementView();
            var sales = (SalesManagementViewModel)salesView.DataContext;
            var purchase = new PurchaseOrderManagementViewModel();
            var inbound = new WarehouseMovementViewModel(WarehouseMovementKind.Inbound, false);
            var outbound = new WarehouseMovementViewModel(WarehouseMovementKind.Outbound, false);
            var chumonView = new OrderManagementView();
            var chumon = (ChumonManagementViewModel)chumonView.DataContext;
            var inventoryQueries = 0;
            var inventory = new InventoryManagementViewModel((filter, page, size, summary, token) =>
            {
                inventoryQueries++;
                return Task.FromResult(new InventoryPage([], 0, 1, new InventorySummary(0, 0, 0, 0, 0)));
            });
            PumpSearchUi();
            customer.OfficeFilterId = 2;
            Check(customer.SearchUi.Chips.Single().Text == "担当営業所：兵庫営業所", "customer chips show the selected office name");
            customer.SearchUi.Chips.Single().RemoveCommand.Execute(null);
            Check(customer.OfficeFilterId == null, "removing a customer office restores its actual default");
            employee.LoginFilter = false;
            Check(employee.SearchUi.AdvancedCount == 1 && employee.SearchUi.Chips.Single().Text.Contains("無効"),
                "a false nullable login filter is active and uses its Japanese label");
            employee.SearchUi.Chips.Single().RemoveCommand.Execute(null);
            Check(employee.LoginFilter == null, "clearing the login chip restores all login states");
            product.ClassificationFilter = 4;
            product.StockSelection = 0;
            Check(product.SearchUi.AdvancedCount == 2 && product.SearchUi.Chips.Any(c => c.Text == "カテゴリ：電子機器")
                && product.SearchUi.Chips.Any(c => c.Text == "在庫状態：正常"), "product chips display category names and treat status zero as active");
            product.SearchUi.ClearCommand.Execute(null);
            Check(product.StockSelection == -1 && product.ClassificationFilter == null, "product clearing preserves the screen's default sentinels");
            chumon.StateFilter = 0;
            Check(chumon.SearchUi.AdvancedCount == 1 && chumon.SearchUi.Chips.Single().Text.Contains("未確定"),
                "order status zero is active while the minus-one default is excluded");
            chumon.SearchUi.Chips.Single().RemoveCommand.Execute(null);
            Check(chumon.StateFilter == -1 && chumon.SearchUi.AdvancedCount == 0, "order chip removal restores all states");
            outbound.ArrivalSelection = 0;
            Check(outbound.SearchUi.Chips.Single().Text == "入荷状況：未連携", "outbound chips include the actual unlinked-arrival filter");
            outbound.SearchUi.Chips.Single().RemoveCommand.Execute(null);
            Check(outbound.ArrivalSelection == -1, "outbound arrival reset does not select the zero status");
            var cases = new (string Name, FrameworkElement View, ViewModelBase Model, string Keyword, string Advanced)[]
            {
                ("顧客管理", new CustomerManagementView(customer), customer, "QuickSearch", "CodeFilter"),
                ("社員管理", new EmployeeManagementView(employee), employee, "QuickSearch", "NameFilter"),
                ("商品管理", new ProductManagementView(product), product, "QuickSearch", "NameFilter"),
                ("在庫管理", new InventoryManagementView(inventory), inventory, "QuickSearch", "NameFilter"),
                ("注文管理", chumonView, chumon, "QuickSearchText", "CustomerFilter"),
                ("売上管理", salesView, sales, "Keyword", "MinimumAmount"),
                ("発注管理", new PurchaseOrderManagementView(purchase), purchase, "Keyword", "OrderCode"),
                ("入荷管理", arrivalView, arrival, "Keyword", "OfficeSelection"),
                ("出荷管理", shipmentView, shipment, "Keyword", "SelectedState"),
                ("入庫管理", new WarehouseMovementManagementView(inbound), inbound, "Keyword", "Supplier"),
                ("出庫管理", new OutboundManagementView(outbound), outbound, "Keyword", "Customer"),
            };
            host.Show();
            foreach (var item in cases)
            {
                item.Model.GetType().GetProperty("IsFiltersExpanded")!.SetValue(item.Model, true);
                host.Content = item.View;
                PumpSearchUi();
                host.UpdateLayout();
                if (item.Model is ChumonManagementViewModel or ArrivalManagementViewModel or ShipmentManagementViewModel or WarehouseMovementViewModel)
                    Check(((MenuItem)item.View.FindName("PendingTab")).IsChecked && !((MenuItem)item.View.FindName("AllTab")).IsChecked,
                        item.Name + " opens with the pending status selected");
                var bar = Descendants(item.View).OfType<SearchBarControl>().Single();
                Check(bar.ActualHeight == 40 && !string.IsNullOrWhiteSpace(bar.Placeholder), item.Name + " uses the shared 40-DIP search bar and its own placeholder");
                var clear = Descendants(bar).OfType<Button>().Single();
                Check(clear.Visibility == Visibility.Collapsed, item.Name + " hides the keyword clear button when empty");
                var state = item.Model.SearchUi;
                Check(state.AdvancedCount == 0, item.Name + " excludes defaults from the filter count");
                var property = item.Model.GetType().GetProperty(item.Advanced)!;
                object value = property.PropertyType == typeof(string) ? "1" : property.PropertyType.IsEnum
                    ? Enum.GetValues(property.PropertyType).GetValue(1)! : 2;
                property.SetValue(item.Model, value);
                item.Model.GetType().GetProperty(item.Keyword)!.SetValue(item.Model, "keyword");
                PumpSearchUi();
                Check(state.AdvancedCount == 1 && clear.Visibility == Visibility.Visible, item.Name + " counts its advanced field and excludes the keyword");
                clear.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(bar.Text == "" && state.AdvancedCount == 1, item.Name + " keyword clear preserves advanced conditions");
                item.Model.GetType().GetProperty("IsFiltersExpanded")!.SetValue(item.Model, false);
                host.UpdateLayout();
                Check(state.Chips.Count == 1 && Descendants(item.View).OfType<ItemsControl>()
                    .Any(c => ReferenceEquals(c.ItemsSource, state.Chips) && c.IsVisible), item.Name + " retains visible chips when collapsed");
                state.Chips.Single().RemoveCommand.Execute(null);
                Check(state.AdvancedCount == 0, item.Name + " removes only the selected advanced condition");
                item.Model.GetType().GetProperty("IsFiltersExpanded")!.SetValue(item.Model, true);
                host.UpdateLayout();
                foreach (var range in Descendants(item.View).OfType<DateRangeFilterControl>())
                {
                    range.QuickCommand.Execute("SevenDays");
                    range.QuickCommand.Execute("SevenDays");
                    host.UpdateLayout();
                    Check(range.QuickRange == "SevenDays" && range.Error.Length == 0 && state.AdvancedCount == 1,
                        item.Name + " date shortcut synchronizes one active range");
                    var pickers = Descendants(range).OfType<DatePicker>().ToArray();
                    Check(pickers[0].SelectedDate == DateTime.Today.AddDays(-6) && pickers[1].SelectedDate == DateTime.Today,
                        item.Name + " last seven days includes today and six preceding days");
                    pickers[0].SelectedDate = DateTime.Today.AddDays(1);
                    Check(range.Error.Length > 0 && range.QuickRange == "", item.Name + " validates reversed dates near their controls");
                    pickers[0].Text = "invalid-date";
                    Check(range.Error.Length > 0 && state.HasInvalidDates, item.Name + " rejects invalid date text without a binding exception");
                    state.ClearCommand.Execute(null);
                    Check(pickers.All(p => p.SelectedDate == null) && state.AdvancedCount == 0 && !state.HasConditions,
                        item.Name + " condition clear resets dates, chips and count");
                }
                if (item.Model == inventory)
                {
                    inventoryQueries = 0;
                    inventory.NameFilter = "a"; inventory.NameFilter = "ab"; inventory.NameFilter = "abc";
                    Check(inventoryQueries == 0, "inventory text changes wait for the debounce before querying");
                    WaitFor(() => inventoryQueries == 1, "inventory combines rapid text changes into one query");
                    inventory.SearchUi.Chips.Single().RemoveCommand.Execute(null);
                    Check(inventoryQueries == 2, "removing an inventory chip refreshes immediately with one query");
                    inventory.CodeFilter = "P-0001"; inventory.NameFilter = "abc";
                    inventory.SearchUi.ClearCommand.Execute(null);
                    Check(inventoryQueries == 3, "clear-all batches inventory field resets into one query");
                }
                if (item.Model is ArrivalManagementViewModel or ShipmentManagementViewModel)
                    CheckOperationalStatusTabs(item.View, item.Model);
                foreach (var width in new[] { 1200d, 680d, 560d })
                {
                    host.Width = width; host.UpdateLayout();
                    Check(Descendants(item.View).OfType<ResponsiveFilterGrid>().All(g => g.ColumnDefinitions.Count is >= 1 and <= 4
                        && g.ActualWidth <= item.View.ActualWidth), item.Name + $" fields fit at width {width}");
                    Check(Descendants(item.View).OfType<SearchToolbarGrid>().All(g => g.Children[0].RenderSize.Width > 180),
                        item.Name + $" search keeps usable width at {width}");
                    var hasPageControls = item.Name is "顧客管理" or "社員管理" or "商品管理" or "在庫管理" or "注文管理" or "発注管理" or "入庫管理" or "出庫管理";
                    CheckManagementListLayout(item.View, hasPageControls, item.Name + $" at width {width}");
                }
                if (item.Name is "商品管理" or "入庫管理" or "注文管理")
                {
                    host.Width = 1000;
                    host.UpdateLayout();
                    SavePreview(item.View, "search-" + item.View.GetType().Name);
                }
                host.Content = null;
            }
            var comparisonRows = CheckChumonPagination(host, chumonView, chumon);
            // Check the actual order window's detached content, as used by the shell.
            var orders = new F_OrderManagement();
            host.Content = orders.DetachView();
            var orderModel = (OrderManagementViewModel)((FrameworkElement)orders.FindName("orderRoot")).DataContext;
            Check(orderModel.SelectedTab == OrderStatusTab.Pending && ((MenuItem)orders.FindName("pendingMenuItem")).IsChecked,
                "actual order screen opens with pending selected before its first query");
            orderModel.IsFiltersExpanded = true;
            orderModel.SearchOfficeOptions = [new(2, "兵庫営業所")];
            orderModel.SelectedOfficeId = 2;
            Check(orderModel.SearchUi.Chips.Single().Text == "受付営業所：兵庫営業所", "actual order screen uses the shared named-office chips");
            orderModel.SelectedOfficeId = -1;
            PumpSearchUi();
            var due = (CheckBox)orders.FindName("deliveryUnsetOnly");
            due.IsChecked = true;
            Check(!((DatePicker)orders.FindName("deliveryFromDate")).IsEnabled && !((DatePicker)orders.FindName("deliveryToDate")).IsEnabled,
                "unset-only delivery disables both date inputs");
            orderModel.SearchUi.ClearCommand.Execute(null);
            Check(orderModel.IsFiltersExpanded && orderModel.SearchUi.AdvancedCount == 0, "actual order clear keeps the expanded state");
            orderModel.IsFiltersExpanded = false;
            host.UpdateLayout();
            CheckManagementListLayout((FrameworkElement)host.Content, true, "受注管理");
            RenderOrderDesignReference(host, orders, orderModel, comparisonRows);
            host.Content = null;
            orders.Close();
            var history = new HistoryManagementView(_ => { });
            host.Content = history;
            PumpSearchUi();
            var historyActor = (TextBox)history.FindName("ActorFilter");
            historyActor.Text = "試験担当者";
            Check(history.SearchUi.AdvancedCount == 1 && history.SearchUi.Chips.Single().Text == "実行担当者：試験担当者",
                "central history chips describe the actual field and value");
            history.SearchUi.ClearCommand.Execute(null);
            Check(historyActor.Text == "" && history.SearchUi.AdvancedCount == 0, "history condition clear resets its own conditions");
            host.Content = null;
            var hidden = new HiddenDataView(new HiddenDataViewModel((_, _) =>
                Task.FromResult(new HiddenDataPage([], 0, 0, 20)), (_, _, _) => throw new InvalidOperationException()));
            host.Content = hidden;
            PumpSearchUi();
            Check(Descendants(hidden).OfType<SearchBarControl>().Count() == 1 && Descendants(hidden).OfType<AdvancedFilterPanel>().Count() == 1,
                "hidden-data workspace uses the common search components");
            CheckManagementListLayout(hidden, true, "非表示データ");
            host.Content = null;
            // No session: the stock service rejects the read before any database access.
            host.Content = new StockUpdateHistoryView();
            PumpSearchUi();
            Check(Descendants((DependencyObject)host.Content).OfType<SearchBarControl>().Count() == 1,
                "stock history keeps product-code search independent from advanced product-name filtering");
            CheckManagementListLayout((FrameworkElement)host.Content, true, "在庫更新履歴");
            host.Content = null;
            CheckManagementPageReflow();
            listener.Flush();
            Check(string.IsNullOrWhiteSpace(errors.ToString()), "all management search layouts have no WPF binding errors: " + errors);
        }
        finally
        {
            host.Close();
            PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
            app.Shutdown();
        }
    }

    private static OrderManagementRow[] CheckChumonPagination(Window host, OrderManagementView view, ChumonManagementViewModel model)
    {
        var today = DateTime.Today;
        var fixtures = Enumerable.Range(1, 49).Select(i => new OrderManagementRow
        {
            OrderId = i, CustomerId = 3000 + i, RelatedOrderId = 5000 + i,
            Customer = i == 46 ? "大阪中央システムソリューションズ株式会社" : i % 2 == 0 ? "北大阪電機" : "兵庫商事",
            OfficeId = i % 2 + 1, Office = i % 2 == 0 ? "北大阪営業所" : "兵庫営業所",
            OrderDate = today.AddDays(i - 46), DeliveryDate = i == 45 ? null : today.AddDays(i - 42),
            LineCount = i % 4 + 1, TotalQuantity = i % 10 + 1, Total = i == 45 ? null : i * 24500m,
            State = i is 47 or 48 ? "確定済み" : "未確定", ManagementFlag = i == 49 ? 2 : 0
        }).ToArray();
        typeof(ChumonManagementViewModel).GetMethod("ApplyLoadedRows", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(model, [fixtures]);
        model.IsFiltersExpanded = false;
        host.Width = 876;
        host.Height = 748;
        host.Content = view;
        var grid = (DataGrid)view.FindName("OrdersGrid");
        var filters = (AdvancedFilterPanel)view.FindName("AdvancedFilters");
        var fields = (ResponsiveFilterGrid)view.FindName("AdvancedFields");
        var actions = (ResponsiveToolbarGrid)view.FindName("ListActions");
        var count = (TextBlock)((StackPanel)actions.Children[0]).Children[2];
        var clear = (Button)((StackPanel)actions.Children[0]).Children[3];
        var bulk = ((Grid)actions.Children[1]).Children.OfType<Button>().ToArray();
        var footer = (Border)view.FindName("Pagination");
        void Layout() { PumpSearchUi(); host.UpdateLayout(); }
        void Invoke(ButtonBase button) => button.Command.Execute(button.CommandParameter);
        Layout();
        var pageSize = Descendants(footer).OfType<ComboBox>().Single();
        var initialGridTop = grid.TranslatePoint(new Point(), view).Y;
        var initialFooterTop = footer.TranslatePoint(new Point(), view).Y;
        var initialHeaderHeight = actions.ActualHeight;
        var scroller = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
        Check(model.PageSize == 20 && grid.Items.Count == 20 && model.Rows[0].OrderNumber == "CH-000046"
            && model.PageRange == "46件中 1～20件を表示" && model.PendingCount == 46 && model.ConfirmedCount == 2 && model.AllCount == 48,
            "注文管理 opens the real pending tab count and the latest 20 orders, with hidden orders excluded");
        Check(Grid.GetRow(actions.Children[1]) == 0 && scroller.ComputedHorizontalScrollBarVisibility != Visibility.Visible
            && scroller.ComputedVerticalScrollBarVisibility == Visibility.Visible && filters.Visibility == Visibility.Collapsed,
            "注文管理 fits the standard shell content width with one action row and an internal vertical scrollbar");
        Check(Descendants(grid).OfType<TextBlock>().Single(text => text.Text == "明細数").ActualHeight
            < grid.ColumnHeaderHeight / 2 + 2, "the detail-count heading fits on one line at the standard width");
        Check(count.Visibility == Visibility.Collapsed && clear.Visibility == Visibility.Collapsed && bulk.All(button => !button.IsEnabled),
            "注文管理 collapses the selection controls and disables both bulk actions at zero selection");

        var row = model.Rows[0];
        var rowCheck = Descendants(grid).OfType<CheckBox>().First(check => ReferenceEquals(check.DataContext, row));
        rowCheck.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        Layout();
        Check(model.AllPageSelected is null && count.Text == "1件選択中" && clear.IsVisible && actions.ActualHeight == initialHeaderHeight,
            "the row checkbox shows a partial page selection without moving the list header");
        var rowMenu = Descendants(grid).OfType<Button>().First(button => Equals(button.Content, "⋯") && ReferenceEquals(button.DataContext, row));
        rowMenu.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(rowMenu.ContextMenu.IsOpen && rowMenu.ContextMenu.Items.OfType<MenuItem>()
            .Select(item => item.Header).SequenceEqual(new object[] { "詳細を見る", "注文を確定する", "非表示にする" }),
            "注文管理 retains the shared row menu and its three order actions");
        Invoke(Descendants(footer).OfType<Button>().Single(button => Equals(button.Content, "›")));
        Layout();
        var pageCheck = Descendants(grid).OfType<CheckBox>().Single(check => ReferenceEquals(check.Command, model.TogglePageSelectionCommand));
        Invoke(pageCheck);
        Layout();
        Check(!rowMenu.ContextMenu.IsOpen && model.PageRange == "46件中 21～40件を表示" && pageCheck.IsChecked == true
            && model.SelectedCount == 21 && model.SelectedForConfirmation.Count() == 21 && model.SelectedForHiding.Count() == 21,
            "the header checkbox selects the current page and preserves bulk targets across pages");
        Check(CancelDialog<F_OrderNotice>(bulk[1], "21 件の注文を確定")
            && CancelDialog<OrderHideConfirmationDialog>(bulk[0], "21 件の注文を非表示") && model.SelectedCount == 21,
            "both existing bulk dialogs show the cross-page selection and can be cancelled with the rows intact");
        Invoke(clear);
        Layout();
        Check(fixtures.All(item => !item.IsSelected) && count.Visibility == Visibility.Collapsed && bulk.All(button => !button.IsEnabled),
            "clear selection removes checked rows from every page");

        pageSize.SelectedItem = 50;
        Layout();
        Check(grid.Items.Count == 46 && model.PageNumber == 1 && footer.IsVisible && grid.TranslatePoint(new Point(), view).Y == initialGridTop
            && footer.TranslatePoint(new Point(), view).Y == initialFooterTop,
            "page-size changes keep the grid and footer in place");
        pageSize.SelectedItem = 10;
        var sort = Descendants(grid).OfType<Button>().Single(button => ReferenceEquals(button.Command, model.SortAscendingCommand)
            && Equals(button.CommandParameter, nameof(OrderManagementRow.OrderId)));
        Invoke(sort);
        Layout();
        var pageFive = Descendants(footer).OfType<Button>().Single(button => Equals(button.Content, 5));
        Invoke(pageFive);
        Layout();
        Check(model.Rows.Select(item => item.OrderId).SequenceEqual(Enumerable.Range(41, 6)) && !model.NextPageCommand.CanExecute(null)
            && grid.Columns[1].SortDirection == ListSortDirection.Ascending,
            "ascending order-number sort is numeric across all pages and the final page has six orders");

        var quickSearch = (SearchBarControl)view.FindName("QuickSearch");
        quickSearch.SetCurrentValue(TextBox.TextProperty, "3046");
        WaitFor(() => model.ResultCount == 1 && model.Rows[0] == fixtures[45], "automatic orders search resets to the first page and matches the customer ID");
        model.SearchUi.ClearCommand.Execute(null);
        model.OfficeFilter = 1;
        Check(model.ResultCount == 23 && model.Rows.All(item => item.OfficeId == 1), "reception office filters the result set before paging");
        model.SearchUi.ClearCommand.Execute(null);
        ((MenuItem)view.FindName("ConfirmedTab")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Layout();
        Check(model.Rows.Select(item => item.OrderId).SequenceEqual(new[] { 47, 48 }) && !pageCheck.IsEnabled && !model.CanConfirm,
            "confirmed tab filters the result without enabling confirmation");
        ((MenuItem)view.FindName("PendingTab")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        model.SortDescendingCommand.Execute(nameof(OrderManagementRow.OrderDate));
        pageSize.SelectedItem = 20;
        ((Button)view.FindName("ToggleFiltersButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Layout();
        Check(fields.ColumnDefinitions.Count == 4 && fields.RowDefinitions.Count == 2
            && fields.Children.Cast<UIElement>().Take(4).Select(Grid.GetColumn).SequenceEqual(Enumerable.Range(0, 4))
            && fields.Children.Cast<UIElement>().Skip(4).All(field => Grid.GetRow(field) == 1 && Grid.GetColumnSpan(field) == 2),
            "注文管理 uses four compact fields followed by two half-width date ranges");
        host.Width = 1060;
        fixtures[45].IsSelected = true;
        Layout();
        SavePreview(view, "chumon-filters");
        model.IsFiltersExpanded = false;
        Layout();
        SavePreview(view, "chumon-list");
        model.ClearSelectionCommand.Execute(null);
        model.IsFiltersExpanded = true;
        host.Width = 540;
        host.Height = 525;
        Layout();
        var footerBottom = footer.TranslatePoint(new Point(), view).Y + footer.ActualHeight;
        Check(Grid.GetRow(actions.Children[1]) == 1 && grid.ActualHeight > grid.ColumnHeaderHeight && footerBottom <= view.ActualHeight,
            $"a short narrow shell wraps bulk actions and keeps the list and pager visible with filters open (list {grid.ActualHeight}, footer ends at {footerBottom}/{view.ActualHeight})");

        host.Width = 1060;
        host.Height = 748;
        host.Content = null;
        return fixtures;

        static bool CancelDialog<T>(Button button, string expected) where T : Window
        {
            var matched = false;
            var close = button.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
            {
                if (Application.Current.Windows.OfType<T>().SingleOrDefault(window => window.IsVisible) is not { } dialog) return;
                matched = Descendants(dialog).OfType<TextBlock>().Any(text => text.Text.Contains(expected));
                dialog.DialogResult = false;
            }));
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (close.Status == DispatcherOperationStatus.Pending) close.Abort();
            return matched;
        }
    }

    private static void RenderOrderDesignReference(Window host, F_OrderManagement orders, OrderManagementViewModel model, OrderManagementRow[] comparisonRows)
    {
        // The detached reference view was constructed without a session. Populate its normal page bindings with the same sample rows.
        var grid = (DataGrid)orders.FindName("grid");
        typeof(F_OrderManagement).GetMethod("ConfigureOrderGrid", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(orders, [grid]);
        var rows = comparisonRows.Take(46).Reverse().Take(20).Select(row => new OrderListRow
        {
            OrderId = row.RelatedOrderId, CustomerName = row.Customer, EmployeeName = "営業担当", OfficeName = row.Office,
            OfficeId = row.OfficeId, EmployeeInOffice = true, OrderDate = row.OrderDate,
            DeliveryDate = row.DeliveryDate, LineCount = row.LineCount, Subtotal = row.Total ?? 0
        }).ToArray();
        AppSession.Employee = Employee("管理者");
        try
        {
            model.ShowPage(rows, [], 46, 1);
            ((TextBlock)orders.FindName("resultCount")).Text = "（46件）";
            ((TextBlock)orders.FindName("pendingCount")).Text = "46";
            ((TextBlock)orders.FindName("confirmedCount")).Text = "2";
            ((TextBlock)orders.FindName("allCount")).Text = "48";
            ((TextBlock)orders.FindName("orderEmptyState")).Visibility = Visibility.Collapsed;
            orders.SetRegistrationVisibility(true);
            rows[0].IsChecked = true;
            host.UpdateLayout();
            SavePreview((FrameworkElement)host.Content, "order-reference-list");
            model.IsFiltersExpanded = true;
            host.UpdateLayout();
            SavePreview((FrameworkElement)host.Content, "order-reference-filters");
        }
        finally { AppSession.Employee = null; }
    }

    private static void CheckManagementPageReflow()
    {
        var range = new Border { Width = 125, Height = 30 };
        var navigation = new Border { Width = 182, Height = 30, HorizontalAlignment = HorizontalAlignment.Center };
        var pageSize = new Border { Width = 140, Height = 34, HorizontalAlignment = HorizontalAlignment.Right };
        var footer = new ManagementListFooterGrid { Children = { range, navigation, pageSize } };

        footer.Measure(new Size(390, 120));
        footer.Arrange(new Rect(0, 0, 390, footer.DesiredSize.Height));
        var below = navigation.TranslatePoint(new Point(), footer);
        Check(Grid.GetRow(navigation) == 1 && below.Y >= pageSize.ActualHeight + 4,
            "narrow list footers move navigation below the range and page size");

        footer.Measure(new Size(600, 120));
        footer.Arrange(new Rect(0, 0, 600, footer.DesiredSize.Height));
        Check(Grid.GetRow(navigation) == 0 && Math.Abs(navigation.TranslatePoint(new Point(), footer).X + navigation.ActualWidth / 2 - 300) < 1,
            "wide list footers restore centered navigation");
    }

    private static void CheckManagementListLayout(FrameworkElement view, bool hasPageControls, string description)
    {
        var card = Descendants(view).OfType<Border>().Single(border => border.IsVisible
            && ReferenceEquals(border.Style, border.FindResource("ManagementListCard")));
        var table = Descendants(card).OfType<DataGrid>().Single(grid => grid.IsVisible);
        var title = Descendants(card).OfType<TextBlock>().Single(text => text.IsVisible
            && ReferenceEquals(text.Style, text.FindResource("ManagementListTitle")));
        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(card).TransformBounds(new Rect(element.RenderSize));
        Check(card.Padding == new Thickness(8) && table.RowHeight == 44 && table.ColumnHeaderHeight == 42
            && table.GridLinesVisibility == DataGridGridLinesVisibility.Horizontal
            && Bounds(title).Bottom <= Bounds(table).Top && Math.Abs(Bounds(title).Left - Bounds(table).Left) < 1,
            description + " uses the common list card, table sizing and title alignment");

        var footer = Descendants(card).OfType<ManagementListFooterGrid>().SingleOrDefault();
        Check((footer != null) == hasPageControls, description + " retains its paging controls");
        if (footer == null) return;
        var range = Bounds((FrameworkElement)footer.Children[0]);
        var navigation = Bounds((FrameworkElement)footer.Children[1]);
        var pageSize = Bounds((FrameworkElement)footer.Children[2]);
        Check(Bounds(table).Bottom <= Bounds(footer).Top
            && (Grid.GetRow(footer.Children[1]) == 0
                ? range.Right <= navigation.Left + 1 && navigation.Right <= pageSize.Left + 1
                : navigation.Top >= Math.Max(range.Bottom, pageSize.Bottom) - 1)
            && Math.Abs(navigation.Left + navigation.Width / 2 - Bounds(footer).Left - footer.ActualWidth / 2) < 1,
            description + " aligns the range, navigation and page size without overlap");
    }

    private static void PumpSearchUi()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void CheckOperationalStatusTabs(FrameworkElement view, ViewModelBase model)
    {
        var states = new int?[] { 0, 1, null };
        object rows = model is ArrivalManagementViewModel
            ? states.Select((state, i) => new ArrivalRecord(i + 1, 1, 1, "試験顧客", 1, "試験営業所",
                1, "試験担当者", DateTime.Today, state, 0, null, 1, 5)).ToArray()
            : states.Select((state, i) => new ShipmentRecord(i + 1, 1, 1, "試験顧客", 1, "試験営業所",
                1, "試験担当者", DateTime.Today, state, 0, null, 1, 5)).ToArray();
        model.GetType().GetField("source", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(model, rows);
        var grid = Descendants(view).OfType<DataGrid>().Single();
        void Click(string name)
        {
            ((MenuItem)view.FindName(name)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            PumpSearchUi();
        }
        Click("PendingTab");
        Check(grid.Items.Count == 1 && ((MenuItem)view.FindName("PendingTab")).IsChecked,
            view.GetType().Name + " pending button filters to state zero");
        Click("ConfirmedTab");
        Check(grid.Items.Count == 1 && ((MenuItem)view.FindName("ConfirmedTab")).IsChecked,
            view.GetType().Name + " confirmed button filters to state one");
        Click("AllTab");
        Check(grid.Items.Count == 3, view.GetType().Name + " all includes records whose state needs review");
        var sample = grid.Items[0];
        grid.ScrollIntoView(sample, grid.Columns[^1]);
        grid.UpdateLayout();
        Check(Descendants(grid).OfType<Button>().Any(button => Equals(button.Content, "詳細") && ReferenceEquals(button.Tag, sample)),
            view.GetType().Name + " shows a detail action for the corresponding row");
        grid.ScrollIntoView(sample, grid.Columns[0]);
        Click("PendingTab");
        model.SearchUi.ClearCommand.Execute(null);
        PumpSearchUi();
        Check(grid.Items.Count == 1 && ((MenuItem)view.FindName("PendingTab")).IsChecked && model.SearchUi.AdvancedCount == 0,
            view.GetType().Name + " clear-search preserves the selected status button");
        Click("AllTab");
    }
}
