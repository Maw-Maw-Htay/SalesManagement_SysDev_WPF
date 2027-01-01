using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckAllManagementSelection()
    {
        SetRole("管理者");
        var host = new Window { Width = 1280, Height = 780, Left = -30000, Top = -30000,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false };
        host.Show();
        try
        {
            var product = new ProductManagementViewModel(() => new ProductCatalog(
                Enumerable.Range(100, 45).Select(SelectionRecord<ProductRowData>).ToArray(), [new(1, "メーカー")], [new(1, "分類")]));
            CheckSelectionList(host, "商品", new ProductManagementView(product), "ProductGrid", () => product.Rows,
                row => row.Id, () => product.CanHideSelected, false);
            CheckCrossPageSelection(host, (DataGrid)((ProductManagementView)host.Content).FindName("ProductGrid"),
                () => product.SelectedCount, () => product.SelectAllVisible(true), () => product.PageNumber = 2);

            var customer = new CustomerManagementViewModel(() => (
                Enumerable.Range(100, 45).Select(SelectionRecord<CustomerRecord>).ToArray(), new CustomerOffice[] { new(1, "営業所") }));
            CheckSelectionList(host, "顧客", new CustomerManagementView(customer), "CustomerGrid", () => customer.Rows,
                row => row.Id, () => customer.CanHideSelected, false);
            CheckCrossPageSelection(host, (DataGrid)((CustomerManagementView)host.Content).FindName("CustomerGrid"),
                () => customer.SelectedCount, () => customer.SelectAllVisible(true), () => customer.PageNumber = 2);

            var employee = new EmployeeManagementViewModel(() => new EmployeeDirectory(
                Enumerable.Range(100, 45).Select(SelectionRecord<EmployeeRecord>).ToArray(), [new(1, "営業所")], [new(1, "営業", "営業")]));
            CheckSelectionList(host, "社員", new EmployeeManagementView(employee), "EmployeeGrid", () => employee.Rows,
                row => row.Data.Id, () => employee.CanHide, true);
            var employeeGrid = (DataGrid)((EmployeeManagementView)host.Content).FindName("EmployeeGrid");
            var actorId = AppSession.Employee!.EmId;
            AppSession.Employee.EmId = employee.Rows[0].Data.Id;
            employeeGrid.SelectedItems.Add(employee.Rows[0]); FlushBindings();
            Check(employee.SelectedCount == 0 && employeeGrid.SelectedItems.Count == 0,
                "employee selection keeps the existing self-account exclusion");
            AppSession.Employee.EmId = actorId;
            employeeGrid.SelectedItems.Add(employee.Rows[0]); employee.PageNumber = 2; FlushBindings();
            Check(employee.SelectedCount == 0 && employeeGrid.SelectedItems.Count == 0, "employee page changes keep the existing page-local selection rule");

            var sales = new SalesManagementViewModel(() => new SalesDirectory(
                Enumerable.Range(100, 45).Select(SelectionRecord<SalesRecord>).ToArray(), [], [], new(45, 4500)));
            CheckSelectionList(host, "売上", new SalesManagementView(sales), "SalesGrid", () => sales.Rows,
                row => row.Data.Id, () => sales.CanHideSelected, true);
            sales.Rows[0].IsSelected = true; sales.Rows[1].IsSelected = true;
            Check(sales.SelectedCount == 2 && sales.SelectedRow == null && !sales.CanHideSelected,
                "multiple sales never select an arbitrary record for the existing single-sale hide command");
            sales.ClearSelection();

            var purchase = new PurchaseOrderManagementViewModel(loadOnCreate: false);
            typeof(PurchaseOrderManagementViewModel).GetField("source", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(purchase, Enumerable.Range(100, 45).Select(id => SelectionRecord<PurchaseOrderRecord>(id) with { WarehouseFlag = 0 }).ToArray());
            purchase.SelectTab(PurchaseManagementTab.Unconfirmed);
            CheckSelectionList(host, "発注", new PurchaseOrderManagementView(purchase), "OrdersGrid", () => purchase.Rows,
                row => row.Data.Id, () => purchase.CanBulkConfirm && purchase.CanBulkHide, false);
            var purchaseToolbar = (ManagementSelectionToolbar)((UserControl)host.Content).FindName("SelectionToolbar");
            var purchaseHide = Descendants<Button>(purchaseToolbar).Single(button => Equals(button.Content, "選択を非表示"));
            purchase.OrderCode = "PO-000100"; FlushBindings();
            var windowsBeforePendingHide = Application.Current.Windows.Count;
            purchaseHide.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
            Check(!purchaseHide.IsEnabled && !purchase.CanRequestHide && Application.Current.Windows.Count == windowsBeforePendingHide,
                "pending purchase search disables hide immediately and rejects direct invocation");
            WaitUntil(() => purchase.CanRequestHide && purchase.Rows.Count == 1);
            purchase.OrderCode = ""; WaitUntil(() => purchase.CanRequestHide && purchase.Rows.Count == 20); FlushBindings();
            Check(purchaseHide.IsEnabled, "purchase hide becomes available again after the current search completes");
            CheckPurchaseDraftSelection(host, (PurchaseOrderManagementView)host.Content);

            var inbound = new WarehouseMovementViewModel(WarehouseMovementKind.Inbound, () => new(
                Enumerable.Range(100, 45).Select(id => SelectionRecord<WarehouseMovementRecord>(id) with { Kind = WarehouseMovementKind.Inbound }).ToArray(),
                [], [], new(45, 45, 0))) { PageSize = 20 };
            CheckSelectionList(host, "入庫", new WarehouseMovementManagementView(inbound), "MovementsGrid", () => inbound.Rows,
                row => row.Data.Id, () => inbound.CanConfirmReceipt, true);
            var inboundGrid = (DataGrid)((UserControl)host.Content).FindName("MovementsGrid");
            inbound.Rows.Clear();
            var confirmedReceipt = new WarehouseMovementRow(SelectionRecord<WarehouseMovementRecord>(100) with { Kind = WarehouseMovementKind.Inbound, BusinessState = 1 });
            inbound.Rows.Add(confirmedReceipt); FlushBindings(); inboundGrid.SelectedItems.Add(confirmedReceipt); FlushBindings();
            Check(inboundGrid.SelectedItems.Count == 1 && !inbound.CanConfirmReceipt && inbound.SelectedReceipt == null,
                "confirmed inbound selection is available for hiding without enabling receipt confirmation");

            var outbound = new WarehouseMovementViewModel(WarehouseMovementKind.Outbound, () => new(
                Enumerable.Range(100, 45).Select(id => SelectionRecord<WarehouseMovementRecord>(id) with { Kind = WarehouseMovementKind.Outbound }).ToArray(),
                [], [], new(45, 45, 0)));
            CheckSelectionList(host, "出庫", new OutboundManagementView(outbound), "MovementsGrid", () => outbound.Rows, row => row.Data.Id);
            CheckPresentationFilterReset((UserControl)host.Content, "MovementsGrid", () => outbound.Rows,
                () => outbound.Keyword = "試験100", outbound.LoadAsync);
            CheckRejectedHide((UserControl)host.Content, "MovementsGrid", outbound.Rows,
                new WarehouseMovementRow(SelectionRecord<WarehouseMovementRecord>(100) with { Kind = WarehouseMovementKind.Outbound, BusinessState = 99 }));

            var arrival = new ArrivalManagementViewModel(() => new(
                Enumerable.Range(100, 45).Select(SelectionRecord<ArrivalRecord>).ToArray(), [], [], new(45, 45, 0)));
            CheckSelectionList(host, "入荷", new ArrivalManagementView(arrival), "ArrivalsGrid", () => arrival.Rows, row => row.Data.Id);
            CheckPresentationFilterReset((UserControl)host.Content, "ArrivalsGrid", () => arrival.Rows,
                () => arrival.Keyword = "試験100", arrival.LoadAsync);
            CheckRejectedHide((UserControl)host.Content, "ArrivalsGrid", arrival.Rows,
                new ArrivalRow(SelectionRecord<ArrivalRecord>(100) with { ArrivalState = 99 }));

            var shipping = new ShipmentManagementViewModel(() => new(
                Enumerable.Range(100, 45).Select(SelectionRecord<ShipmentRecord>).ToArray(), new(45, 45, 0)));
            CheckSelectionList(host, "出荷", new ShipmentManagementView(shipping), "ShipmentsGrid", () => shipping.Rows, row => row.Data.Id);
            CheckPresentationFilterReset((UserControl)host.Content, "ShipmentsGrid", () => shipping.Rows,
                () => shipping.Keyword = "試験100", shipping.LoadAsync);
            CheckRejectedHide((UserControl)host.Content, "ShipmentsGrid", shipping.Rows,
                new ShipmentRow(SelectionRecord<ShipmentRecord>(100) with { State = 99 }));
            CheckReceivedOrderSelection(host);
            CheckReceivedOrderToolbar(host);
            CheckHistoryListSelection(host);
        }
        finally { host.Close(); }
    }

    private static void CheckSelectionList<T>(Window host, string name, UserControl view, string gridName,
        Func<IReadOnlyList<T>> rows, Func<T, object> id, Func<bool>? canAct = null, bool singleOperation = false) where T : class
    {
        host.Content = view;
        WaitUntil(() => rows().Count >= 8); FlushBindings();
        var grid = (DataGrid)view.FindName(gridName);
        var context = (ManagementSelectionPresenter<T>)ManagementSelection.GetContext(grid)!;
        Check(context != null && grid.SelectionMode == DataGridSelectionMode.Extended && grid.SelectionUnit == DataGridSelectionUnit.FullRow,
            $"{name} uses the shared Extended/FullRow selection presenter");
        Check(!context!.HasSelection && (canAct == null || !canAct()), $"{name} starts with no selection or enabled selection operation");
        var toolbar = Descendants<ManagementSelectionToolbar>(view).FirstOrDefault();
        var tableTop = grid.TranslatePoint(new Point(), view).Y;
        if (toolbar != null)
        {
            var hide = Descendants<Button>(toolbar).Single(button => Equals(button.Content, "選択を非表示"));
            var windows = Application.Current.Windows.Count;
            Check(hide.IsEnabled && hide.Height == 36 && toolbar.ActualHeight == 40,
                $"{name} reuses the fixed common row and permits empty-selection validation");
            hide.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
            Check(toolbar.ValidationText == $"非表示にする{name}を選択してください。" && Application.Current.Windows.Count == windows
                && Math.Abs(grid.TranslatePoint(new Point(), view).Y - tableTop) < .1,
                $"{name} empty hide is inline and never moves the DataGrid or opens a dialog");
            Check(Descendants<TextBlock>(toolbar).Count(text => text.IsVisible && text.Text == toolbar.ValidationText) == 1,
                $"{name} displays exactly one inline validation message");
            Render(view, $"toolbar-{name}-empty");
            var confirm = Descendants<Button>(toolbar).SingleOrDefault(button => Equals(button.Content, "選択を確定"));
            if (confirm != null)
            {
                var hidePosition = hide.TranslatePoint(new Point(), view);
                var confirmPosition = confirm.TranslatePoint(new Point(), view);
                Check(confirm.IsEnabled && confirm.Height == hide.Height && confirm.FontSize == hide.FontSize
                    && confirmPosition.X > hidePosition.X && Math.Abs(confirmPosition.Y - hidePosition.Y) < .1
                    && ((System.Windows.Media.SolidColorBrush)confirm.Foreground).Color == System.Windows.Media.Colors.White
                    && ((System.Windows.Media.SolidColorBrush)confirm.Background).Color == ((System.Windows.Media.SolidColorBrush)view.FindResource("OrderHeader")).Color
                    && Equals(confirm.Tag?.ToString(), view.FindResource("IconCheck").ToString()),
                    $"{name} shares navy/check confirmation styling to the right of red/eye-off hide");
                confirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
                Check(toolbar.ValidationText == $"確定する{name}を選択してください。" && Application.Current.Windows.Count == windows
                    && Math.Abs(grid.TranslatePoint(new Point(), view).Y - tableTop) < .1
                    && confirm.TranslatePoint(new Point(), view) == confirmPosition,
                    $"{name} empty confirmation replaces hide validation in the same stable row");
                var alert = (Grid)toolbar.Template.FindName("AlertPanel", toolbar);
                Check(alert.IsVisible && Descendants<LucideIcon>(alert).Single().Stroke != null,
                    $"{name} reuses the common red warning icon for confirmation");
                hide.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
                Check(toolbar.ValidationText == $"非表示にする{name}を選択してください。", $"{name} hide replaces the previous confirmation alert");
                confirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
            }
            var width = host.Width; host.Width = 900; host.UpdateLayout(); FlushBindings();
            var narrowTop = grid.TranslatePoint(new Point(), view).Y;
            var message = toolbar.ValidationText;
            toolbar.ValidationText = string.Concat(Enumerable.Repeat("対象の状態と操作権限を確認してください。", 10)); FlushBindings();
            var actionRight = hide.TranslatePoint(new Point(hide.ActualWidth, 0), view).X;
            Check(toolbar.ActualHeight == 40 && Math.Abs(grid.TranslatePoint(new Point(), view).Y - narrowTop) < .1
                && actionRight <= view.ActualWidth + 1,
                $"{name} keeps long validation and bulk actions in one stable row at 900px");
            Render(view, $"toolbar-{name}-900");
            toolbar.ValidationText = message; host.Width = width; host.UpdateLayout(); FlushBindings();
        }
        using var input = new SelectionWindowInput(host, grid);
        FrameworkElement Cell(int index)
        {
            grid.ScrollIntoView(rows()[index]); host.UpdateLayout(); FlushBindings();
            var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(rows()[index]);
            return Descendants<DataGridCell>(row).First(cell => cell.Column.DisplayIndex == 1);
        }
        bool Same(IEnumerable<T> wanted) => grid.SelectedItems.Cast<T>().Select(id).ToHashSet().SetEquals(wanted.Select(id));
        input.Click(Cell(0));
        if (toolbar != null) Check(toolbar.ValidationText.Length == 0, $"{name} eligible row selection clears the current inline error");
        Check(context.SelectedCount == 1 && Same([rows()[0]]) && (canAct == null || canAct()), $"{name} single click synchronizes selection and existing action eligibility");
        input.Click(Cell(2), ModifierKeys.Control);
        Check(context.SelectedCount == 2 && Same([rows()[0], rows()[2]]) && (canAct == null || canAct() == !singleOperation),
            $"{name} Ctrl selection keeps single-record commands disabled for multiple rows");
        if (toolbar != null && name is "入庫" or "出庫" or "入荷" or "出荷")
        {
            var windows = Application.Current.Windows.Count;
            Descendants<Button>(toolbar).Single(button => Equals(button.Content, "選択を確定")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
            Check(toolbar.ValidationText == $"{name}は1件ずつ確定してください。" && Application.Current.Windows.Count == windows,
                $"{name} preserves its single-record confirmation workflow for multiple selections");
        }
        if (toolbar != null && name is "売上" or "社員")
        {
            Descendants<Button>(toolbar).Single(button => Equals(button.Content, "選択を非表示")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
            Check(toolbar.ValidationText == $"{name}は1件ずつ非表示にしてください。", $"{name} preserves its single-record hide restriction with an inline explanation");
        }
        input.Click(Cell(4), ModifierKeys.Shift);
        Check(context.SelectedCount == 3 && Same(rows().Skip(2).Take(3)), $"{name} Shift selects a continuous range");
        input.Click(Cell(6), ModifierKeys.Control | ModifierKeys.Shift);
        Check(context.SelectedCount == 5 && Same(rows().Skip(2).Take(5)), $"{name} Ctrl+Shift adds a continuous range");
        input.Drag(Cell(1), Cell(5));
        Check(context.SelectedCount == 5 && Same(rows().Skip(1).Take(5)), $"{name} mouse drag selects the crossed rows through WPF");
        _ = Cell(0);
        var first = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(rows()[0]);
        var checkbox = Descendants<CheckBox>(first).Single();
        input.Click(checkbox);
        Check(context.SelectedCount == 6 && grid.SelectedItems.Contains(rows()[0]), $"{name} checkbox adds one row without replacing the existing range (count={context.SelectedCount}, grid={grid.SelectedItems.Count}, first={grid.SelectedItems.Contains(rows()[0])})");
        input.Click(checkbox);
        Check(context.SelectedCount == 5 && !grid.SelectedItems.Contains(rows()[0]), $"{name} checkbox clears only its own row");
        var summary = Descendants<ManagementSelectionSummary>(view).Single(control => ReferenceEquals(control.DataContext, context));
        Check(summary.IsVisible && ((TextBlock)summary.FindName("SelectionCount")).Text == "5件選択中",
            $"{name} shows the shared count and clear beside the title");
        Render(view, $"selection-{name}-selected");
        var header = ((StackPanel)grid.Columns[0].Header).Children.OfType<CheckBox>().Single();
        Check(context.PageSelectionState == null && header.IsChecked == null, $"{name} header displays the indeterminate state");
        input.Click(header);
        Check(context.SelectedCount == rows().Count && header.IsChecked == true, $"{name} mixed header selects the eligible page");
        Keyboard.Focus(grid); input.Key(Key.Escape);
        Check(!context.HasSelection && grid.SelectedItems.Count == 0, $"{name} Esc clears model and grid selection");
        input.Key(Key.A, ModifierKeys.Control);
        Check(context.SelectedCount == rows().Count && context.PageSelectionState == true, $"{name} Ctrl+A selects the current eligible page");
        input.Click(header);
        Check(!context.HasSelection && context.PageSelectionState == false, $"{name} checked header deselects the page");
        input.Click(Cell(0));
        ((Button)summary.FindName("ClearSelectionButton")).Command.Execute(null); FlushBindings();
        Check(!context.HasSelection && !summary.IsVisible, $"{name} shared clear command hides the selection summary");
        if (name is "入荷" or "出荷" or "出庫")
            Check(Descendants<Button>(view).Count(button => Equals(button.Content, "選択を確定")) == 1
                && Descendants<Button>(view).Count(button => Equals(button.Content, "選択を非表示")) == 1,
                $"{name} exposes one hide action and one entry to its existing single-record confirmation");
        if (toolbar != null)
        {
            if (name is "入庫" or "出庫" or "入荷" or "出荷")
            {
                grid.SelectedItems.Add(rows()[0]); FlushBindings();
                var busy = view.GetType().GetField("isOpeningDetail", BindingFlags.Instance | BindingFlags.NonPublic)!;
                busy.SetValue(view, true); toolbar.RefreshActions(); FlushBindings();
                var busyConfirm = Descendants<Button>(toolbar).Single(button => Equals(button.Content, "選択を確定"));
                var busyWindows = Application.Current.Windows.Count;
                busyConfirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); busyConfirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
                Check(!busyConfirm.IsEnabled && !toolbar.HasValidation && Application.Current.Windows.Count == busyWindows,
                    $"{name} rejects duplicate confirmation requests while an existing operation is processing");
                busy.SetValue(view, false); toolbar.RefreshActions(); FlushBindings();
                Check(busyConfirm.IsEnabled, $"{name} restores confirmation availability after processing finishes");
                context.ClearSelectionCommand.Execute(null); FlushBindings();
            }
            var actor = AppSession.Employee; AppSession.Employee = null; context.Refresh(); FlushBindings();
            var hide = Descendants<Button>(toolbar).Single(button => Equals(button.Content, "選択を非表示"));
            Check(!hide.IsEnabled, $"{name} hide is disabled without an authorized session");
            var confirm = Descendants<Button>(toolbar).SingleOrDefault(button => Equals(button.Content, "選択を確定"));
            if (confirm != null)
            {
                confirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
                Check(!confirm.IsEnabled && !toolbar.HasValidation, $"{name} confirmation remains unauthorized even with a direct click event");
            }
            var windows = Application.Current.Windows.Count;
            hide.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
            Check(Application.Current.Windows.Count == windows && !context.HasSelection, $"{name} direct hide invocation without permission starts no dialog or operation");
            AppSession.Employee = actor; context.Refresh(); FlushBindings();
        }
        Render(view, $"selection-{name}");
    }

    private static void CheckReceivedOrderSelection(Window host)
    {
        var model = new OrderManagementViewModel(() => { }, () => { }, () => { }, _ => { }, _ => { }, false,
            () => { }, () => { }, _ => { });
        var first = Enumerable.Range(1, 20).Select(id => new OrderListRow
        { OrderId = id, OfficeId = 1, EmployeeInOffice = true, LineCount = 1 }).ToArray();
        model.ShowPage(first, [], 40, 1);
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, RowHeight = 44 };
        grid.Columns.Add(new DataGridTemplateColumn());
        grid.Columns.Add(new DataGridTextColumn { Header = "受注番号", Binding = new System.Windows.Data.Binding(nameof(OrderListRow.OrderNumber)) });
        grid.SetBinding(ItemsControl.ItemsSourceProperty, new System.Windows.Data.Binding(nameof(model.Rows)) { Source = model });
        var root = new UserControl();
        NameScope.SetNameScope(root, new NameScope()); root.RegisterName("ReceivedGrid", grid);
        var layout = new Grid(); layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); layout.RowDefinitions.Add(new RowDefinition());
        root.Content = layout; Grid.SetRow(grid, 1); layout.Children.Add(grid);
        var presenter = new ManagementSelectionPresenter<OrderListRow>(grid, model, () => model.Rows, row => row.SelectionKey,
            _ => model.CanUseOrderList, _ => Task.CompletedTask, selected: row => row.IsChecked,
            setSelected: (row, value) => row.IsChecked = value, clear: model.ClearSelection,
            totalCount: () => model.SelectedCount, canInteract: () => model.CanUseOrderList, noun: "受注");
        var summary = new ManagementSelectionSummary { DataContext = presenter };
        summary.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding(nameof(presenter.HasSelection))
        { Source = presenter, Converter = (System.Windows.Data.IValueConverter)grid.FindResource("OrderBooleanVisibility") });
        layout.Children.Add(summary);
        CheckSelectionList(host, "受注", root, "ReceivedGrid", () => model.Rows, row => row.SelectionKey,
            () => model.SelectedOrders.Any(row => row.CanConfirm), false);
        first[0].IsChecked = true;
        var next = new OrderListRow { OrderId = 21, OfficeId = 1, EmployeeInOffice = true, LineCount = 1 };
        model.ShowPage([next], [first[0]], 40, 2); FlushBindings();
        Check(model.SelectedCount == 1 && presenter.SelectedCount == 1 && grid.SelectedItems.Count == 0,
            "received orders preserve their selected off-page records");
        next.IsChecked = true; FlushBindings();
        Check(model.SelectedCount == 2 && grid.SelectedItems.Count == 1, "received orders synchronize page checkboxes while preserving off-page IDs");
        Keyboard.Focus(grid); using var input = new SelectionWindowInput(host, grid); input.Key(Key.Escape);
        Check(model.SelectedCount == 0 && model.SelectedOrderIds.Count == 0 && !next.IsChecked,
            "received-order Esc clears the existing full selection");
        model.SelectTab(OrderStatusTab.Draft);
        var drafts = new[] { new OrderListRow { DraftToken = new(Guid.NewGuid()) }, new OrderListRow { DraftToken = new(Guid.NewGuid()) } };
        model.ShowPage(drafts, [], 2, 1); FlushBindings();
        Keyboard.Focus(grid); input.Key(Key.A, ModifierKeys.Control);
        Check(model.SelectedCount == 2 && grid.SelectedItems.Count == 2,
            "received-order draft selection uses distinct draft IDs even though both order IDs are zero");
        presenter.ClearSelectionCommand.Execute(null);
    }

    private static void CheckPurchaseDraftSelection(Window host, PurchaseOrderManagementView view)
    {
        view.ShowDrafts(); FlushBindings();
        var grid = (DataGrid)view.FindName("DraftsGrid");
        var form = new PurchaseDraftForm(null, DateTime.Today, "2026/12/31", null, "", "1", []);
        var drafts = Enumerable.Range(0, 3).Select(_ => new PurchaseDraftSnapshot(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.Now, form)).ToArray();
        grid.ItemsSource = drafts; host.UpdateLayout(); FlushBindings();
        var presenter = (ManagementSelectionPresenter<PurchaseDraftSnapshot>)ManagementSelection.GetContext(grid)!;
        using var input = new SelectionWindowInput(host, grid);
        Keyboard.Focus(grid); input.Key(Key.A, ModifierKeys.Control);
        Check(presenter.SelectedCount == 3 && grid.SelectedItems.Count == 3,
            "purchase drafts select distinct stable draft IDs using the same shared behavior");
        grid.Items.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(PurchaseDraftSnapshot.UpdatedAt), System.ComponentModel.ListSortDirection.Descending));
        FlushBindings();
        Check(presenter.SelectedCount == 3, "purchase draft native sorting preserves selected IDs");
        grid.ItemsSource = new[] { drafts[0] with { Version = Guid.NewGuid() } }; FlushBindings();
        Check(!presenter.HasSelection && grid.SelectedItems.Count == 0,
            "reloading purchase draft snapshots clears presentation selection without changing draft commands");
    }

    private static void CheckReceivedOrderToolbar(Window host)
    {
        var window = new F_OrderManagement(false, null, loadOnCreate: false);
        var grid = (DataGrid)window.FindName("grid");
        var toolbar = (ManagementSelectionToolbar)window.FindName("SelectionToolbar");
        var model = (OrderManagementViewModel)((FrameworkElement)window.FindName("orderRoot")).DataContext;
        var rows = Enumerable.Range(1, 4).Select(id => new OrderListRow
        { OrderId = id, OfficeId = 1, EmployeeInOffice = true, LineCount = 1 }).ToArray();
        model.ShowPage(rows, [], rows.Length, 1);
        var shell = (FrameworkElement)window.DetachView(); host.Content = shell; host.UpdateLayout(); FlushBindings();
        var top = grid.TranslatePoint(new Point(), shell).Y;
        Check(model.HideSelectedCommand.CanExecute(null), "received-order hide permits empty-selection inline validation");
        model.HideSelectedCommand.Execute(null); FlushBindings();
        Check(toolbar.ValidationText == "非表示にする受注を選択してください。" && Math.Abs(grid.TranslatePoint(new Point(), shell).Y - top) < .1,
            "real received-order toolbar displays its inline error without shifting the grid");
        var actions = Descendants<Button>(toolbar).Where(button => Equals(button.Content, "選択を確定") || Equals(button.Content, "選択を非表示")).ToArray();
        var hide = actions.Single(button => Equals(button.Content, "選択を非表示"));
        var confirm = actions.Single(button => Equals(button.Content, "選択を確定"));
        Check(confirm.IsEnabled && confirm.TranslatePoint(new Point(), shell).X > hide.TranslatePoint(new Point(), shell).X
            && Equals(confirm.Tag?.ToString(), window.FindResource("IconCheck").ToString()), "real received-order confirmation is enabled empty and uses the rightmost simple-check primary action");
        model.ConfirmSelectedCommand.Execute(null); FlushBindings();
        Check(toolbar.ValidationText == "確定する受注を選択してください。" && Math.Abs(grid.TranslatePoint(new Point(), shell).Y - top) < .1,
            "real received-order confirmation replaces the hide alert inline without opening a MessageBox");
        rows[0].IsChecked = true; FlushBindings();
        Check(toolbar.ValidationText.Length == 0 && toolbar.ActualHeight == 40,
            "real received-order eligible selection clears the common inline validation");
        model.IsBusy = true; FlushBindings();
        model.ConfirmSelectedCommand.Execute(null); model.HideSelectedCommand.Execute(null); FlushBindings();
        Check(!confirm.IsEnabled && !hide.IsEnabled && !toolbar.HasValidation, "received-order processing disables both actions and rejects duplicate requests");
        model.IsBusy = false;
        model.ClearSelection();
        Render(shell, "toolbar-受注");
        host.Content = null; window.Close();
    }

    private static void CheckPresentationFilterReset<T>(UserControl view, string name, Func<IReadOnlyList<T>> rows,
        Action filter, Func<Task> reload) where T : class
    {
        var grid = (DataGrid)view.FindName(name);
        var presenter = (ManagementSelectionPresenter<T>)ManagementSelection.GetContext(grid)!;
        var toolbar = (ManagementSelectionToolbar)view.FindName("SelectionToolbar");
        toolbar.ValidateConfirm(name, 0, 0);
        filter(); FlushBindings();
        Check(!toolbar.HasValidation, $"{name} changing filters immediately clears outdated confirmation alerts");
        grid.SelectedItems.Add(rows()[0]); WaitUntil(() => rows().Count == 1); FlushBindings();
        Check(!presenter.HasSelection && grid.SelectedItems.Count == 0,
            $"{name} filtering clears presentation selection when its rows are rebuilt");
        grid.SelectedItems.Add(rows()[0]); Wait(reload()); FlushBindings();
        Check(!presenter.HasSelection && grid.SelectedItems.Count == 0,
            $"{name} reload does not carry selection to a replacement DTO with the same ID");
    }

    private static void CheckRejectedHide<T>(UserControl view, string name, System.Collections.ObjectModel.ObservableCollection<T> rows, T invalid) where T : class
    {
        var grid = (DataGrid)view.FindName(name);
        var toolbar = (ManagementSelectionToolbar)view.FindName("SelectionToolbar");
        rows.Clear(); rows.Add(invalid); FlushBindings(); grid.SelectedItems.Add(invalid); FlushBindings();
        var windows = Application.Current.Windows.Count;
        Descendants<Button>(toolbar).Single(button => Equals(button.Content, "選択を非表示")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
        Check(toolbar.ValidationText.Contains("非表示にできません") && Application.Current.Windows.Count == windows,
            $"{name} rejects an unsupported selected state inline before opening a confirmation or accessing a service");
        Descendants<Button>(toolbar).Single(button => Equals(button.Content, "選択を確定")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
        Check(toolbar.ValidationText.Contains("確定できません") && Application.Current.Windows.Count == windows,
            $"{name} replaces hide validation with an ineligible-confirmation explanation before any service call");
    }

    private static void CheckHistoryListSelection(Window host)
    {
        // Rehost the real grids without their database-loading parent views.
        var history = new HistoryManagementView(_ => { });
        var grid = (DataGrid)history.FindName("HistoryGrid");
        var events = Enumerable.Range(1, 20).Select(i => new HistoryEventRow(i, DateTimeOffset.Now,
            "受注管理", "更新", $"ORD-{i:000000}", "対象", "変更", "担当者", "", i, null, null, null)).ToArray();
        grid.ItemsSource = events;
        var root = RehostSelectionGrid(grid);
        CheckSelectionList(host, "操作履歴", root, "TestGrid", () => events, row => (row.SharedEventId.HasValue, row.Module, row.EventId),
            () => ((Button)history.FindName("TimelineButton")).IsEnabled, true);
        grid.SelectedItems.Add(events[0]);
        grid.ItemsSource = new[] { events[0] with { Summary = "再取得" } }; FlushBindings();
        Check(grid.SelectedItems.Count == 0 && !((Button)history.FindName("TimelineButton")).IsEnabled,
            "operation-history reload clears selection and its existing single-record timeline command");

        var hidden = (HiddenDataPanel)history.FindName("HiddenPanel");
        var hiddenGrid = (DataGrid)hidden.FindName("HiddenGrid");
        var records = Enumerable.Range(1, 20).Select(i => new HiddenSelectionRow(
            new HiddenHistoryRow("受注管理", i, $"ORD-{i:000000}", "対象", "理由", DateTimeOffset.Now), true)).ToArray();
        hiddenGrid.ItemsSource = records;
        var hiddenRoot = RehostSelectionGrid(hiddenGrid);
        CheckSelectionList(host, "非表示履歴", hiddenRoot, "TestGrid", () => records, row => (row.Record.Module, row.Record.Id),
            () => ((Button)hidden.FindName("RestoreButton")).IsEnabled, false);
        var excluded = new HiddenSelectionRow(new HiddenHistoryRow("注文管理", 1, "CH-000001", "対象", "理由", null), false);
        hiddenGrid.ItemsSource = new[] { records[0], excluded }; FlushBindings();
        Keyboard.Focus(hiddenGrid); using var input = new SelectionWindowInput(host, hiddenGrid); input.Key(Key.A, ModifierKeys.Control);
        Check(records[0].IsSelected && !excluded.IsSelected && hiddenGrid.SelectedItems.Count == 1,
            "hidden-history select-all preserves the existing restorable-state eligibility");
        ((ManagementSelectionPresenter<HiddenSelectionRow>)ManagementSelection.GetContext(hiddenGrid)!).ClearSelectionCommand.Execute(null);
    }

    private static UserControl RehostSelectionGrid(DataGrid grid)
    {
        ((Panel)grid.Parent).Children.Remove(grid);
        var root = new UserControl(); NameScope.SetNameScope(root, new NameScope()); root.RegisterName("TestGrid", grid);
        var layout = new Grid(); layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); layout.RowDefinitions.Add(new RowDefinition());
        root.Content = layout; Grid.SetRow(grid, 1); layout.Children.Add(grid);
        var summary = new ManagementSelectionSummary { DataContext = ManagementSelection.GetContext(grid) };
        summary.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding("HasSelection")
        { Converter = (System.Windows.Data.IValueConverter)grid.FindResource("OrderBooleanVisibility") });
        layout.Children.Add(summary);
        return root;
    }

    private static void CheckCrossPageSelection(Window host, DataGrid grid, Func<int> count, Action selectAll, Action nextPage)
    {
        selectAll(); FlushBindings();
        Check(count() == 45 && grid.SelectedItems.Count == 20, "existing all-page selection stays in the module while the grid selects its own page");
        nextPage(); FlushBindings();
        Check(count() == 45 && grid.SelectedItems.Count == 20, "page navigation retains existing cross-page selected IDs");
        var header = ((StackPanel)grid.Columns[0].Header).Children.OfType<CheckBox>().Single();
        using var input = new SelectionWindowInput(host, grid);
        input.Click(header);
        Check(count() == 25 && grid.SelectedItems.Count == 0, "header deselection keeps selections on other pages intact");
        Keyboard.Focus(grid); input.Key(Key.Escape);
        Check(count() == 0, "Esc uses the module clear command to clear off-page selection too");
    }

    private static T SelectionRecord<T>(int id) where T : class
    {
        var constructor = typeof(T).GetConstructors().Single();
        return (T)constructor.Invoke(constructor.GetParameters().Select(parameter =>
        {
            var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
            var name = parameter.Name!.ToLowerInvariant();
            if (type == typeof(string)) return name.Contains("hidden") ? null : (object)$"試験{id}";
            if (type == typeof(int)) return (object)(name == "id" ? id : name.Contains("flag") || name.Contains("state") ? 0 : 1);
            if (type == typeof(long)) return (object)100L;
            if (type == typeof(decimal)) return (object)100m;
            if (type == typeof(DateTime)) return (object)DateTime.Today;
            if (type == typeof(bool)) return (object)false;
            if (type.IsEnum) return Enum.GetValues(type).GetValue(0);
            return parameter.HasDefaultValue ? parameter.DefaultValue : null;
        }).ToArray());
    }
}
