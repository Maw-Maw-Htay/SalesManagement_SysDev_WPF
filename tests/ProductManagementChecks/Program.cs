using System.Collections.Specialized;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static int checks;

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Contains("--verify-live-read"))
            {
                CheckLiveData();
                Console.WriteLine($"PASS: {checks} LocalDB read checks. No records were written.");
                return 0;
            }
            if (args.Contains("--verify-isolated-write"))
            {
                CheckIsolatedWrites();
                Console.WriteLine($"PASS: {checks} disposable LocalDB write checks.");
                return 0;
            }
            CheckValidation();
            CheckPermissions();
            CheckInventoryStatus();
            CheckRelatedPrice();
            CheckWindows(args.Contains("--render-preview"));
            Console.WriteLine($"PASS: {checks} product management checks.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static void CheckValidation()
    {
        var valid = new ProductInput("4901234567890", "ノートPC", 1, 2, "MODEL-01", "黒", DateTime.Today, 88000, 5);
        Check(ProductService.ValidateInput(valid) == null, "valid product fields pass validation");
        Check(ProductService.ValidateInput(valid with { Name = "  " }) != null, "product name is required");
        Check(ProductService.ValidateInput(valid with { Name = new string('あ', 51) }) != null, "product name respects database length");
        Check(ProductService.ValidateInput(valid with { ModelNumber = "" }) != null, "model number is required");
        Check(ProductService.ValidateInput(valid with { ModelNumber = new string('A', 21) }) != null, "model number respects database length");
        Check(ProductService.ValidateInput(valid with { Color = new string('黒', 21) }) != null, "color respects database length");
        Check(ProductService.ValidateInput(valid with { MakerId = 0 }) != null, "manufacturer selection is required");
        Check(ProductService.ValidateInput(valid with { ClassificationId = 0 }) != null, "classification selection is required");
        Check(ProductService.ValidateInput(valid with { Price = -1 }) != null, "price cannot be negative");
        Check(ProductService.ValidateInput(valid with { Price = 10.5m }) != null, "price follows integer database precision");
        Check(ProductService.ValidateInput(valid with { Price = 1_000_000_000m }) != null, "price respects decimal database range");
        Check(ProductService.ValidateInput(valid with { SafetyStock = -1 }) != null, "safety stock cannot be negative");
        Check(ProductService.ValidateInput(valid with { ReleaseDate = default }) != null, "release date is required");
        Check(ProductService.ValidateInput(valid with { JanCode = new string('1', 14) }) != null, "JAN code respects database length");
        Check(ProductService.ValidateInput(valid with { JanCode = null }) == null, "JAN code is optional");
    }

    private static void CheckPermissions()
    {
        AppSession.Employee = Employee("物流");
        Check(ProductService.CanView && ProductService.CanEdit, "logistics can maintain products");
        Check(ProductService.CanViewHidden && !ProductService.CanViewOrders,
            "logistics can view hidden products and cannot view order details");
        AppSession.Employee = Employee("営業");
        var denied = ProductService.Create(1, new ProductInput(null, "", 0, 0, "", "", default, -1, -1));
        Check(!denied.Succeeded && denied.Message.Contains("権限"), "product write rejects unauthorized role before database access");
        Check(!ProductService.CanView && !ProductService.CanEdit && !ProductService.CanViewHidden, "sales cannot access product management");
        AppSession.Employee = Employee("管理者");
        Check(ProductService.CanEdit && ProductService.CanViewHidden, "administrator can maintain products and view hidden products");
        AppSession.Employee = null;
        Check(!ProductService.CanView && !ProductService.CanEdit, "missing session denies product access");
    }

    private static void CheckRelatedPrice()
    {
        var row = new ProductOrderRow(1, DateTime.Today, "", 3, 384_000, 1, 0);
        Check(row.RecordedUnitPrice == 128_000m && row.Amount == 384_000m, "history derives its unit amount from the recorded line");
        Check((row with { Quantity = 0 }).RecordedUnitPrice == null, "missing quantity never substitutes the master price");
        var unknown = new OrderDetailItemRow(new OrderDetailLine { Quantity = 0, Subtotal = 100, HasKnownUnitPrice = false }, 1);
        Check(unknown.DisplayUnitPrice == null && unknown.Subtotal == 100m, "shared detail preserves the amount and marks an unavailable unit price");
        Check(ProductService.HiddenFlag == 2 && ProductService.IsRestorable(1)
            && ProductService.IsRestorable(2) && !ProductService.IsRestorable(0) && !ProductService.IsRestorable(3),
            "only recognized product hide states can be restored");
    }

    private static void CheckWindows(bool renderPreview)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        AppSession.Employee = Employee("管理者");
        try
        {
            var assembly = typeof(F_Main).Assembly;
            foreach (var dictionary in new[] { "Colors", "Typography", "Controls", "IconResources", "Layouts", "Search" })
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri($"/{assembly.GetName().Name};component/Resources/{dictionary}.xaml", UriKind.Relative) });
            var rows = Enumerable.Range(1, 47).Select(id => new ProductRowData(id, $"{4900000000000L + id}", $"試験商品 {id}", 1, "試験メーカー",
                id == 3 ? 2 : 1, id == 3 ? "パソコン / モバイル" : "周辺機器 / ケーブル", "MODEL", "黒", new DateTime(2025, 1, id % 10 + 1),
                id * 1000, 10, id == 3 ? 2 : id == 4 ? null : 30, id >= 46 ? ProductService.HiddenFlag : ProductService.ActiveFlag,
                id == 46 ? "試験理由" : null)).ToArray();
            var catalog = new ProductCatalog(rows, [new(1, "試験メーカー")], [new(1, "周辺機器 / ケーブル"), new(2, "パソコン / モバイル")]);
            var vm = (ProductManagementViewModel)Create(typeof(ProductManagementViewModel), (Func<ProductCatalog>)(() => catalog));
            var view = (ProductManagementView)Create(typeof(ProductManagementView), vm);
            var host = new Window
            {
                Width = 870, Height = 530, ShowActivated = false, ShowInTaskbar = false,
                Left = -2000, WindowStartupLocation = WindowStartupLocation.Manual, Content = view
            };
            host.Show();
            WaitFor(() => vm.CanRegister, "authorized directory loads and enables registration");
            host.UpdateLayout();
            if (renderPreview) SavePreview(view, "product-list");
            var grid = (DataGrid)view.FindName("ProductGrid");
            var scroll = Descendants(grid).OfType<ScrollViewer>().First();
            Check(grid.IsReadOnly && scroll.ScrollableWidth < 1 && scroll.ScrollableHeight > 0 && !vm.IsFiltersExpanded,
                "compact grid fits the normal content width and scrolls while filters start collapsed");
            Check(grid.Columns.Single(x => Equals(x.Header, "カテゴリ")).ActualWidth > 100,
                "the category column uses spare room to keep names readable");
            Check(vm.AllCount == 45 && vm.VisibleCount == 45 && vm.HiddenCount == 2 && vm.Rows.Count == 20, "management counts only currently visible products");
            vm.PageNumber = 3;
            Check(vm.Rows.Count == 5 && !vm.CanGoForward, "last page shows the remaining visible products");
            vm.PageSize = 10;
            Check(vm.PageNumber == 1 && vm.Rows.Count == 10, "page size resets the first page");
            vm.IsFiltersExpanded = true;
            host.UpdateLayout();
            Check(grid.ActualHeight >= 85 && ((ScrollViewer)view.FindName("AdvancedFieldsScroll")).ScrollableHeight > 0,
                "expanded filters scroll independently and leave room for results in short windows");
            if (renderPreview) SavePreview(view, "product-filters");
            vm.IsFiltersExpanded = false;

            Check(view.FindName("HiddenTab") == null,
                "hidden products are accessed from history management");
            Check(view.FindName("VisibleTab") == null && view.FindName("AllTab") == null,
                "product management no longer exposes redundant all and visible status tabs");

            var search = (TextBox)view.FindName("QuickSearchBox");
            search.Text = "p-000003";
            WaitFor(() => vm.Rows.Count == 1 && vm.Rows[0].Id == 3, "quick search resolves padded product codes by ID");
            search.Text = "モバイル";
            vm.MinimumPrice = "2,000"; vm.MaximumPrice = "4,000"; vm.StockSelection = (int)InventoryCondition.Low;
            WaitFor(() => vm.Rows.Count == 1 && vm.Rows[0].Id == 3, "category search combines with price and inventory state");
            vm.MinimumPrice = "5000";
            WaitFor(() => vm.HasFilterError && vm.Rows.Count == 0, "reversed price range shows validation and no results");
            vm.MinimumPrice = "1000";
            vm.ReleaseFrom = new DateTime(2025, 1, 7); vm.ReleaseTo = new DateTime(2025, 1, 2);
            WaitFor(() => vm.FilterError.Contains("発売日") && vm.Rows.Count == 0, "reversed release date range shows validation");
            vm.ClearConditions();
            int selectionNotifications = 0;
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.SelectedCount)) selectionNotifications++; };
            vm.SelectAllVisible(true);
            Check(vm.Rows.Count == 10 && vm.PageNumber == 1 && vm.SelectedRows.Count == 45, "clear resets the page while select all covers filtered pages");
            Check(selectionNotifications == 1 && vm.VisibleSelectionState == true,
                "bulk selection publishes one final selection update across all pages");
            int pageResets = 0;
            vm.Rows.CollectionChanged += (_, e) => { if (e.Action == NotifyCollectionChangedAction.Reset) pageResets++; };
            var reload = vm.LoadAsync();
            WaitFor(() => reload.IsCompleted, "product catalog reload completes");
            reload.GetAwaiter().GetResult();
            Check(pageResets == 1 && vm.SelectedRows.Count == 45,
                "a catalog reload publishes the page once and retains eligible selections");
            Check(rows[3].Inventory.QuantityText == "未登録" && rows[2].Inventory.Condition == InventoryCondition.Low,
                "product stock display distinguishes missing balances and uses the inventory rules");

            var dialogType = assembly.GetType("SalesManagement_SysDev.ProductDetailDialog")!;
            var detail = (Window)Create(dialogType, rows[^1], true, host);
            detail.Show(); detail.UpdateLayout();
            var tabs = Descendants(detail).OfType<TabControl>().Single();
            Check(tabs.Items.Cast<TabItem>().Select(x => x.Header).SequenceEqual(new[] { "基本情報", "在庫情報" }),
                "product detail leaves history browsing to history management");
            Check(!Descendants(detail).OfType<Button>().Any(x => Equals(x.Content, "表示を復元"))
                && !Descendants(detail).OfType<Button>().Any(x => Equals(x.Content, "非表示にする")), "hidden product detail has no restore action");
            tabs.SelectedIndex = 1; detail.UpdateLayout();
            Check(Descendants(detail).OfType<TextBlock>().Any(x => x.Text == "安全在庫数"), "stock tab exposes the stored threshold");
            if (renderPreview) SavePreview(detail, "product-stock");
            detail.Close();

            var editor = (Window)Create(assembly.GetType("SalesManagement_SysDev.ProductEditorDialog")!, vm, null, host);
            editor.Show(); editor.UpdateLayout();
            Check(!Descendants(editor).OfType<Button>().Single(x => Equals(x.Content, "商品を登録")).IsEnabled
                && !Descendants(editor).OfType<TextBox>().Any(x => System.Windows.Automation.AutomationProperties.GetName(x).Contains("現在庫")),
                "registration prevents incomplete save and has no current-stock input");
            if (renderPreview) SavePreview(editor, "product-registration");
            editor.Close();
            CheckInventoryScreen(host);
            CheckInventoryMakerFilter(host);
            host.Close();
        }
        finally { AppSession.Employee = null; app.Shutdown(); }
    }

    private static void CheckInventoryScreen(Window host)
    {
        var date = new DateTime(2025, 1, 1);
        var catalog = Enumerable.Range(1, 52).Select(id => new InventoryRowData(id, id, "",
            $"試験商品 {id}", "試験メーカー", "試験分類", "型番", "白", date,
            id == 6 ? 32 : id == 10 ? 40 : 60, 50, 0)).ToArray();
        catalog[5] = catalog[5] with { Classification = new string('長', 40) + " / テストカテゴリ" };
        Task<InventoryPage> LoadPage(InventoryFilters filters, int page, int pageSize, bool includeSummary, CancellationToken cancellation)
        {
            var matches = catalog.Where(row => !filters.Condition.HasValue || row.Condition == filters.Condition).ToArray();
            var counts = includeSummary ? new InventorySummary(52, 50, 2, 0, 3072) : null;
            return Task.FromResult(new InventoryPage(matches.Skip((page - 1) * pageSize).Take(pageSize).ToArray(), matches.Length, page, counts));
        }

        var vm = (InventoryManagementViewModel)Create(typeof(InventoryManagementViewModel),
            (Func<InventoryFilters, int, int, bool, CancellationToken, Task<InventoryPage>>)LoadPage);
        var view = (InventoryManagementView)Create(typeof(InventoryManagementView), vm);
        host.Width = 1280;
        host.Height = 560;
        host.Content = view;
        var grid = (DataGrid)view.FindName("InventoryGrid");
        WaitFor(() => grid.Items.Count == 20, "inventory starts with one page of active products");
        grid.ScrollIntoView(grid.Items[19]);
        host.UpdateLayout();
        var originalRows = vm.Rows;
        ((MenuItem)view.FindName("LowTab")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        WaitFor(() => grid.Items.Count == 2, "inventory shortage tab binds exactly two records");
        host.UpdateLayout();
        WaitFor(() => Descendants(grid).OfType<DataGridRow>()
            .Where(row => row.IsVisible && row.Item is InventoryRowData)
            .Select(row => ((InventoryRowData)row.Item).ProductId).SequenceEqual(new[] { 6, 10 }),
            "inventory displays each shortage row once after scrolling the previous page");
        Check(!ReferenceEquals(originalRows, vm.Rows) && originalRows.Count == 20,
            "inventory gives the grid a complete replacement page without mutating the previous page");
        var categoryText = Descendants(grid).OfType<TextBlock>().First(text => text.ToolTip as string == catalog[5].Classification);
        Check(categoryText.TextTrimming == TextTrimming.CharacterEllipsis && categoryText.TextWrapping == TextWrapping.NoWrap,
            "long inventory categories ellipsize and retain the full category in their tooltip");
        var lowQuantity = Descendants(grid).OfType<TextBlock>().First(text => ReferenceEquals(text.DataContext, vm.Rows[0]) && text.Text == vm.Rows[0].QuantityText);
        Check(lowQuantity.TextAlignment == TextAlignment.Right && ((SolidColorBrush)lowQuantity.Foreground).Color
            == ((SolidColorBrush)view.FindResource("ThemeWarning")).Color, "low stock uses the warning color and right-aligned quantity");
        Check(grid.Columns.Count(column => Enum.TryParse<InventorySort>(column.SortMemberPath, out _)) == 8
            && grid.Columns.Where(column => !Enum.TryParse<InventorySort>(column.SortMemberPath, out _)).All(column => !column.CanUserSort),
            "exactly eight inventory data columns sort while checkbox and operation columns do not");
        Check(view.FindName("QuickSearch") is SearchBarControl, "inventory uses the shared search component");
        Check(vm.PageSizes.SequenceEqual(new[] { 10, 20, 50, 100 }), "inventory uses the order page-size choices");
        var hideSelected = (Button)view.FindName("HideSelectedButton");
        var gridTop = grid.TransformToAncestor(view).Transform(new Point()).Y;
        Check(hideSelected.IsVisible && hideSelected.IsEnabled, "unselected inventory permits inline bulk-hide validation on the right");
        vm.Rows[0].IsMarked = true; host.UpdateLayout();
        Check(hideSelected.Visibility == Visibility.Visible && Math.Abs(grid.TransformToAncestor(view).Transform(new Point()).Y - gridTop) < .1,
            "inventory selection shows actions without moving the table");
        Check(vm.SelectedRows.Count == 1 && vm.PageSelectionState == null, "row checkbox updates aggregate selection");
        vm.TogglePageSelection();
        Check(vm.SelectedRows.Count == 2 && vm.PageSelectionState == true, "header checkbox selects this page");
        vm.SortDescendingCommand.Execute(nameof(InventorySort.Quantity));
        Check(vm.SelectedRows.Count == 2 && grid.Columns.Single(column => column.SortMemberPath == "Quantity").SortDirection == System.ComponentModel.ListSortDirection.Descending,
            "shared sort arrows change inventory ordering and retain checkbox selection");
        ((MenuItem)view.FindName("AllTab")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        WaitFor(() => vm.Rows.Count == 20, "inventory all-tab reload completes");
        Check(vm.SelectedRows.Count == 0, "changing inventory status clears selection");
        vm.Rows[0].IsMarked = true;
        var secondPage = vm.GoToPageAsync(2);
        WaitFor(() => secondPage.IsCompleted, "inventory page navigation completes");
        Check(vm.SelectedRows.Count == 0 && vm.Rows.All(row => !row.IsMarked), "selection clears across inventory pages like orders");
        vm.TogglePageSelection();
        Check(vm.SelectedRows.Count == 20, "header checkbox selects only current-page records");
        vm.RemoveSelection(new[] { 21 });
        Check(vm.SelectedRows.Count == 19, "successful hide IDs can be removed without clearing failed selections");
        var firstPage = vm.GoToPageAsync(1);
        WaitFor(() => firstPage.IsCompleted, "return to inventory first page completes");
        host.UpdateLayout();
        var anchor = Descendants(grid).OfType<Button>().First(button => Equals(button.Content, "⋯") && button.IsVisible);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        anchor.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var menu = anchor.ContextMenu!;
        Check(menu.IsOpen && menu.Items.OfType<MenuItem>().Select(item => item.Header).SequenceEqual(new[]
            { "詳細を表示", "在庫数量調整", "発注方式を設定する", "非表示にする" })
            && menu.Items[3] is Separator, "inventory shared row menu has the required action order and divider");
        menu.UpdateLayout(); SavePreview(menu, "inventory-actions");
        menu.IsOpen = false;
        var file = (Button)view.FindName("InventoryFileButton");
        var export = file.ContextMenu!.Items.OfType<MenuItem>().Single(item => item.Header.ToString()!.Contains("保存"));
        file.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Check(file.ContextMenu.IsOpen && export.IsEnabled, "inventory file menu enables shared export for loaded results");
        file.ContextMenu.IsOpen = false;
        var detail = CreateInventoryDetail(catalog[0], host, SampleMovements(catalog[0]));
        detail.Show(); detail.UpdateLayout();
        Check(!Descendants(detail).OfType<TextBox>().Any() && !Descendants(detail).OfType<PasswordBox>().Any(),
            "inventory detail is read-only and has no adjustment or approval fields");
        Check(detail.FindName("HideInventoryButton") is Button && detail.FindName("UpdateInventoryButton") is Button, "inventory detail exposes the existing hide and approved-adjustment entry points");
        host.Width = 1280; host.UpdateLayout();
        Descendants(grid).OfType<ScrollViewer>().First().ScrollToLeftEnd(); host.UpdateLayout();
        SavePreview(view, "inventory-list"); SavePreview(detail, "inventory-detail");
        host.Width = 620; host.UpdateLayout();
        Check(Grid.GetRow((FrameworkElement)view.FindName("InventoryPageControls")) == 1,
            "inventory shares the order pagination wrapping behavior in narrow windows");
        host.Width = 1280; host.UpdateLayout();
        detail.Close();
        vm.IsFiltersExpanded = true; host.UpdateLayout();
        Check(grid.ActualHeight >= 85, "compact inventory filters leave usable list space in a short window");
        SavePreview(view, "inventory-filters");
        Check(Descendants(view).OfType<MenuItem>().Count(item => new[] { "AllTab", "NormalTab", "LowTab", "EmptyTab" }.Contains(item.Name)) == 4,
            "inventory shows the four registered-inventory status tabs");
        Check(view.FindName("UnavailableTab") == null, "inventory has no unregistered status tab");
        vm.IsFiltersExpanded = false;
        CheckInventoryDialogs(host, catalog[0]);
        vm.QuickSearch = "新しい条件";
        Check(!export.IsEnabled && vm.SelectedRows.Count == 0, "pending inventory search clears selection and prevents stale export");
        var totals = new InventorySummary(8, 2, 1, 1, 34);
        Check(totals.Unavailable == 4 && totals.Normal + totals.Low + totals.Empty + totals.Unavailable == totals.Registered,
            "unavailable inventory is accounted for without treating missing balances as zero");
        CheckInventoryVisibility();
        CheckInventoryDetailLevels(host, catalog[0]);
    }

    private static void CheckInventoryVisibility()
    {
        var attempts = new List<int>();
        var model = new VisibilityChangeViewModel(new[] { 1, 2 }, () => { }, false, "在庫", id => $"P-{id:0000}",
            (id, _, reason) =>
            {
                attempts.Add(id);
                return Task.FromResult(new VisibilityChangeResult(id, id == 1 || attempts.Count > 2, "競合"));
            }, maximumReasonLength: InventoryService.MaximumHideReasonLength);
        model.Reason = "　 ";
        model.HideAsync().GetAwaiter().GetResult();
        Check(attempts.Count == 0 && model.ReasonError.Length > 0, "inventory hide rejects whitespace before invoking service");
        model.Reason = new string('あ', 501);
        Check(!model.CanHide, "inventory confirmation retains the existing reason length limit");
        model.Reason = " 調査のため\n非表示 ";
        model.HideAsync().GetAwaiter().GetResult();
        Check(model.SuccessfulIds.SequenceEqual(new[] { 1 }) && model.FailureDetails.Contains("P-0002"),
            "inventory confirmation retains partial success and identifies failed product");
        model.HideAsync().GetAwaiter().GetResult();
        Check(attempts.SequenceEqual(new[] { 1, 2, 2 }) && model.IsComplete,
            "inventory confirmation retries only failed records");
    }

    private static void CheckLiveData()
    {
        using var db = new SalesManagementContext();
        try
        {
            void ActAs(string role)
            {
                var employee = db.MEmployees.AsNoTracking().Where(x => x.EmFlag == 0 && x.Po.PoFlag == 0 && x.Po.PoName == role)
                    .Select(x => new { x.EmId, x.SoId }).First();
                AppSession.Employee = Employee(role);
                AppSession.Employee.EmId = employee.EmId;
                AppSession.Employee.SoId = employee.SoId;
            }
            ActAs("管理者");
            var catalog = ProductService.Load();
            Check(catalog.Products.Count == db.MProducts.Count() && catalog.Products.Any(x => ProductService.IsRestorable(x.ManagementFlag)),
                "live catalog uses the verified product status flags and real records");
            CheckSharedStock(db);
            var line = db.TOrderDetails.AsNoTracking().Where(x => x.OrQuantity > 0)
                .OrderBy(x => x.OrDetailId).Select(x => new { x.PrId, x.OrId }).First();
            var detail = ProductService.ReadDetail(line.PrId);
            var balances = db.TStocks.AsNoTracking().Where(x => x.PrId == line.PrId && x.StFlag == 0).Select(x => (long)x.StQuantity).ToList();
            Check(detail?.Id == line.PrId && detail.StockQuantity == (balances.Count > 0 ? balances.Sum() : (long?)null),
                "live product detail matches its existing active stock balances");
            var query = db.TOrderDetails.AsNoTracking().Where(x => x.PrId == line.PrId && (x.OrQuantity != 0 || x.OrTotalPrice != 0m));
            var expectedLines = query.OrderByDescending(x => x.Or.OrDate).ThenByDescending(x => x.OrId).ThenByDescending(x => x.OrDetailId)
                .Take(20).Select(x => new { x.OrId, x.OrQuantity, x.OrTotalPrice }).ToList();
            var history = ProductOrderHistory.ReadPage(line.PrId, 1);
            Check(history.Total == query.Count() && history.Rows.Select(x => (x.OrderId, x.Quantity, x.Amount))
                .SequenceEqual(expectedLines.Select(x => (x.OrId, x.OrQuantity, x.OrTotalPrice))), "live related history uses only recorded lines for this product");
            Check(ProductOrderHistory.ReadDetail(line.PrId, line.OrId)?.Lines.Any(x => x.ProductId == line.PrId) == true
                && ProductOrderHistory.ReadDetail(int.MaxValue, line.OrId) == null, "live detail navigation rechecks the product-order relationship");
            ActAs("営業");
            Check(!ProductService.CanViewOrders, "sales cannot access order history through product management");
        }
        finally { AppSession.Employee = null; }
    }

    private static void CheckSharedStock(SalesManagementContext db)
    {
        var active = db.MProducts.AsNoTracking().Where(x => x.PrFlag == 0).Select(x => x.PrId).ToArray();
        var stockRows = db.TStocks.AsNoTracking().ToLookup(x => x.PrId);
        var readStock = typeof(InventoryService).GetMethod("ReadCurrentStock", BindingFlags.NonPublic | BindingFlags.Static)!;
        var editorStock = (IReadOnlyDictionary<int, InventoryStockLookup>)readStock.Invoke(null, [db, active])!;
        var manufacturerNames = InventoryService.LoadMakerNamesAsync().GetAwaiter().GetResult();
        var expectedNames = db.MProducts.AsNoTracking().Where(p => p.PrFlag == 0).Select(p => p.Ma.MaName).ToArray()
            .Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()).Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.CurrentCulture).ToArray();
        Check(manufacturerNames.SequenceEqual(expectedNames), "live manufacturer options match distinct sorted nonblank product-master names");
        var filters = new InventoryFilters("", "", "", "", "", null, null, null, InventorySort.Code, false);
        var inventory = InventoryService.LoadPageAsync(filters, 1, active.Length + 1, true, CancellationToken.None).GetAwaiter().GetResult();
        var totals = inventory.Summary!;
        Check(totals.Registered == totals.Normal + totals.Low + totals.Empty + totals.Unavailable,
            $"live inventory counts reconcile: total={totals.Registered}, normal={totals.Normal}, low={totals.Low}, empty={totals.Empty}, unavailable={totals.Unavailable}");
        Check(inventory.Rows.Count(row => row.Condition == InventoryCondition.Unavailable) == totals.Unavailable,
            "live unavailable count agrees with actual missing or untrusted balances");
        var differences = inventory.Rows.Where(row => editorStock[row.ProductId].State != row.StockState
            || editorStock[row.ProductId].Quantity != row.Quantity).ToArray();
        var hiddenProducts = stockRows.Where(group => group.Any(stock => stock.StFlag == 2) && group.All(stock => stock.StFlag != 0))
            .Select(group => group.Key).ToHashSet();
        var visibleProducts = active.Where(id => editorStock[id].State == InventoryStockState.Available
            && db.MProducts.AsNoTracking().Any(p => p.PrId == id && p.PrSafetyStock >= 0)).ToHashSet();
        Check(inventory.Rows.Select(row => row.ProductId).ToHashSet().SetEquals(visibleProducts) && differences.Length == 0,
            $"live inventory and order stock reads agree for every visible active product (rows {inventory.Rows.Count}/{visibleProducts.Count}, "
            + $"differences {differences.Length}: {string.Join(", ", differences.Take(3).Select(row => $"{row.ProductId} {row.StockState}/{editorStock[row.ProductId].State}"))})");
        Console.WriteLine($"Inventory active products excluded by stock hiding: {active.Length - visibleProducts.Count}; unavailable states: "
            + string.Join(", ", inventory.Rows.Where(row => row.Condition == InventoryCondition.Unavailable).GroupBy(row => row.StockState)
                .Select(group => $"{group.Key}={group.Count()}")));
        Check(inventory.Rows.Where(row => !stockRows.Contains(row.ProductId)).All(row =>
                row.StockState == InventoryStockState.MissingRecord && row.Quantity is null && row.QuantityText == "未登録")
            && inventory.Rows.Where(row => stockRows.Contains(row.ProductId) && stockRows[row.ProductId].All(stock => stock.StFlag != 0)).All(row =>
                row.StockState == InventoryStockState.InactiveRecord && row.Quantity is null && row.QuantityText == "—"),
            "live rows distinguish absent stock from inactive balances");
        Check(inventory.Rows.Where(row => row.StockState == InventoryStockState.Available).All(row =>
            stockRows[row.ProductId].Where(stock => stock.StFlag == 0).Single().StQuantity == row.Quantity),
            "live available quantities match the stored active stock rows");

        var fixture = db.TStocks.FromSqlRaw("""
            SELECT s.StID, s.PrID, s.StQuantity, s.StFlag
            FROM (VALUES (1,1,0,0), (2,2,12,0), (3,2,6,0), (4,3,-1,0), (5,4,50,2), (6,5,7,0), (7,5,50,2))
                AS s(StID, PrID, StQuantity, StFlag)
            """).AsNoTracking();
        var query = typeof(InventoryService).GetMethod("QueryStockBalances", BindingFlags.NonPublic | BindingFlags.Static)!;
        var rows = ((System.Collections.IEnumerable)query.Invoke(null, [fixture])!).Cast<object>().ToDictionary(
            row => (int)row.GetType().GetProperty("ProductId")!.GetValue(row)!,
            row => new InventoryStockLookup((InventoryStockState)row.GetType().GetProperty("State")!.GetValue(row)!,
                (int?)row.GetType().GetProperty("Quantity")!.GetValue(row)));
        Check(rows[1] == new InventoryStockLookup(InventoryStockState.Available, 0)
            && rows[2] == new InventoryStockLookup(InventoryStockState.DuplicateActiveRecords)
            && rows[3] == new InventoryStockLookup(InventoryStockState.InvalidQuantity)
            && rows[4] == new InventoryStockLookup(InventoryStockState.InactiveRecord)
            && rows[5] == new InventoryStockLookup(InventoryStockState.Available, 7),
            "SQL classifies zero, duplicate, negative and inactive balances without writing fixture rows");
    }

    private static object Create(Type type, params object?[] arguments) =>
        Activator.CreateInstance(type, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, arguments, null)!;

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void WaitFor(Func<bool> condition, string name)
    {
        var timeout = Stopwatch.StartNew();
        while (!condition() && timeout.Elapsed < TimeSpan.FromSeconds(5))
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(10);
        }
        Check(condition(), name);
    }

    private static void SavePreview(FrameworkElement element, string name)
    {
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth),
            (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = System.IO.File.Create(System.IO.Path.Combine(AppContext.BaseDirectory, name + ".png"));
        encoder.Save(stream);
    }

    private static void CheckInventoryStatus()
    {
        var baseRow = new InventoryRowData(1, 1, "490000000001", "商品", "メーカー", "分類", "型番", "黒", DateTime.Today, 10, 10, 0);
        Check(baseRow.Condition == InventoryCondition.Normal, "stock at the safety threshold is normal");
        Check((baseRow with { Quantity = 9 }).Condition == InventoryCondition.Low, "positive stock below the safety threshold is low");
        Check((baseRow with { SafetyStock = null }).Condition == InventoryCondition.Unavailable, "an unknown safety threshold does not classify positive stock");
        Check((baseRow with { Quantity = null }).Condition == InventoryCondition.Unavailable, "missing stock is not counted as zero");
        Check((baseRow with { Quantity = 11 }).Condition == InventoryCondition.Normal, "stock above reorder point is normal");
        Check((baseRow with { Quantity = 0, SafetyStock = 0 }).Condition == InventoryCondition.Empty, "zero stock is empty even when threshold is zero");
        Check((baseRow with { Quantity = 1, SafetyStock = 0 }).Condition == InventoryCondition.Normal, "zero reorder threshold does not mark positive stock low");
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + name);
        checks++;
        Console.WriteLine("PASS " + name);
    }

    private static MEmployee Employee(string role) => new()
    {
        EmId = 1, EmFlag = 0, SoId = 4,
        Po = new MPosition { PoName = role },
        So = new MSalesOffice { SoId = 4, SoName = "北大阪" }
    };
}
