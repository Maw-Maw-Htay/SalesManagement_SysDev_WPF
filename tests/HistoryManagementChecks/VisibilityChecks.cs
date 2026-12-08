using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckHiddenWorkspace()
    {
        AppSession.Employee = Employee("管理者");
        var date = new DateTimeOffset(2026, 12, 4, 16, 20, 0, OrderHistoryService.JapanOffset);
        var first = new HiddenDataRow("商品管理", 4, "P-0004", "エアコンA", "取扱終了", date, "検証担当者", "", true)
        { CanRecordRestore = true };
        var second = new HiddenDataRow("在庫管理", 4, "P-0004", "エアコンA", "廃番商品", null, "", "", true);
        var remaining = new List<HiddenDataRow> { first, second };
        HiddenDataFilter? lastFilter = null;
        HiddenDataRow[] restored = [];
        var model = new HiddenDataViewModel((filter, _) =>
        {
            lastFilter = filter;
            var found = remaining.Where(row => filter.Module == "すべて" || filter.Module == row.Module).ToArray();
            return Task.FromResult(new HiddenDataPage(found, found.Length, 0, filter.PageSize));
        }, (rows, reason, _) =>
        {
            restored = rows.ToArray();
            remaining.RemoveAll(row => rows.Any(chosen => chosen.Key == row.Key));
            return Task.FromResult(new HiddenDataRestoreResult(true, rows.Count, "復元しました。"));
        });

        _ = new StockUpdateHistoryView();
        var view = new HiddenDataView(model);
        var host = new Window { Content = view, Width = 990, Height = 590, ShowInTaskbar = false, Opacity = 0 };
        host.Show();
        try
        {
            var grid = (DataGrid)view.FindName("HiddenGrid")!;
            var bulk = (Button)view.FindName("RestoreSelectionButton")!;
            var clear = Descendants<Button>(view).Single(button => Equals(button.Content, "解除"));
            var selectionCount = ((StackPanel)clear.Parent).Children.OfType<TextBlock>().Last();
            Check(grid.Columns.Count == 8 && grid.EnableRowVirtualization && grid.EnableColumnVirtualization && grid.IsReadOnly,
                "hidden data loads a read-only virtualized table with row actions");
            Check(model.Rows.Count == 2 && !bulk.IsEnabled && model.Rows[1].HiddenTime == "未記録" && model.Rows[1].Actor == "未記録",
                "hidden data shows actual counts and leaves unrecorded audit metadata explicit");
            model.TogglePageSelection();
            Check(model.PageSelection == true && bulk.IsEnabled && model.CheckedRows().Select(row => row.Key).Distinct().Count() == 2,
                "page selection distinguishes the same code and ID in different modules");
            Check(selectionCount.Text == "2件選択中" && clear.IsEnabled, "hidden data shows the selected count beside the total");
            typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(clear, null);
            Check(clear.Visibility == Visibility.Collapsed && selectionCount.Visibility == Visibility.Collapsed && !bulk.IsEnabled
                && model.PageSelection == false && restored.Length == 0 && remaining.Count == 2,
                "clearing hidden data only unchecks rows and performs no restoration");
            model.Module = "在庫管理";
            model.Keyword = "P-0004";
            model.Reason = "廃番商品";
            model.From = date.Date;
            model.To = date.Date;
            model.PageSize = 10;
            model.Sort(nameof(HiddenDataRow.Name));
            Check(lastFilter is { Module: "在庫管理", Keyword: "P-0004", Reason: "廃番商品", PageSize: 10, SortBy: "Name", Descending: false }
                && lastFilter.From == date.Date && lastFilter.To == date.Date && model.Rows.Count == 1 && !model.CanRestore,
                "filters, page size and sort are passed to the data service and reset prior selection");
            model.ClearFilters();
            Check(model.Rows.Count == 2 && lastFilter is { Module: "すべて", Keyword: "", Reason: "すべて", From: null, To: null },
                "clearing hidden-data conditions restores the unfiltered view");
            model.TogglePageSelection();
            var confirmation = new RestoreConfirmationWindow(model.CheckedRows()) { Owner = host };
            Check(confirmation.Reason.Length == 0 && ((DataGrid)confirmation.FindName("Targets")!).Items.Count == 2,
                "restore confirmation displays both records and accepts an optional reason");
            confirmation.Close();
            var single = new RestoreConfirmationWindow([first]) { Owner = host };
            var fields = ((ItemsControl)single.FindName("TargetFields")!).Items.Cast<HistoryDetailField>().ToArray();
            Check(fields.Any(field => field is { Name: "非表示日時", Value: "2026/12/04 16:20" })
                && fields.Any(field => field is { Name: "実行担当者", Value: "検証担当者" }), "the confirmation shows recorded hiding metadata");
            single.Close();
            host.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
                Application.Current.Windows.OfType<RestoreConfirmationWindow>().Single(window => window.IsVisible).DialogResult = false);
            bulk.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(restored.Length == 0 && model.Rows.Count == 2, "cancelling the confirmation leaves both records untouched");
            var result = model.RestoreAsync(model.CheckedRows(), "").GetAwaiter().GetResult();
            Check(result.Succeeded && restored.Length == 2 && model.Rows.Count == 0 && model.ShowEmpty,
                "a successful bulk restore clears the display and updates the count");
        }
        finally { host.Close(); }
    }

    private static async Task CheckIsolatedVisibilityAsync()
    {
        const string variable = "SALESMANAGEMENT_CONNECTION_STRING";
        var previousConnection = Environment.GetEnvironmentVariable(variable);
        var previousEmployee = AppSession.Employee;
        using var configuration = new SalesManagementContext();
        var settings = new SqlConnectionStringBuilder(configuration.Database.GetDbConnection().ConnectionString);
        if (!settings.DataSource.StartsWith("(localdb)\\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Visibility integration checks need a local disposable database.");
        settings.InitialCatalog = "SalesManagement_HistoryChecks_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(variable, settings.ConnectionString);
        var created = false;
        try
        {
            using var db = new SalesManagementContext();
            created = await db.Database.EnsureCreatedAsync();
            if (!created) throw new InvalidOperationException("Expected a new disposable history database.");
            var office = new MSalesOffice { SoName = "検証営業所" };
            var otherOffice = new MSalesOffice { SoName = "別営業所" };
            var administrator = new MEmployee { EmId = 1, EmName = "検証管理者", So = office, Po = new MPosition { PoName = "管理者" }, EmPassword = "test" };
            var sales = new MEmployee { EmId = 2, EmName = "検証営業", So = office, Po = new MPosition { PoName = "営業" }, EmPassword = "test" };
            var customer = new MClient { ClName = "検証顧客", So = office };
            var otherCustomer = new MClient { ClName = "別営業所顧客", So = otherOffice };
            var maker = new MMaker { MaName = "検証仕入先" };
            var classification = new MSmallClassification { ScName = "検証商品分類", Mc = new MMajorClassification { McName = "検証部門" } };
            MProduct Product(string name, string jan) => new()
            {
                PrName = name, PrJcode = jan, Ma = maker, Sc = classification, Price = 100, PrReleaseDate = DateTime.Today
            };
            var product = Product("テスト商品", "4900000000001");
            var duplicate = Product("重複非表示商品", "4900000000002");
            var activeDuplicate = Product("重複表示商品", "4900000000002");
            var order = new TOrder { So = office, Em = administrator, Cl = customer, OrDate = DateTime.Today, OrStateFlag = 1 };
            var sale = new TSale { Or = order, So = office, Em = administrator, Cl = customer, SaDate = DateTime.Today,
                TSaleDetails = [new TSaleDetail { Pr = product, SaQuantity = 1, SaPrTotalPrice = 975m }] };
            var transactionOrder = new TChumon { Or = order, So = office, Cl = customer, ChDate = DateTime.Today,
                TChumonDetails = [new TChumonDetail { Pr = product, ChQuantity = 2 }] };
            db.AddRange(administrator, sales, customer, otherCustomer, product, duplicate, activeDuplicate, order, sale,
                transactionOrder, new TStock { Pr = product, StQuantity = 50 });
            foreach (var entry in db.ChangeTracker.Entries())
            foreach (var property in entry.Properties.Where(property => property.Metadata.ClrType == typeof(string)
                         && !property.Metadata.IsNullable && property.CurrentValue == null))
                property.CurrentValue = "test";
            await db.SaveChangesAsync();
            AppSession.Employee = administrator;
            var failedHide = await CustomerService.HideCustomersAsync([customer.ClId, int.MaxValue], administrator.EmId, "登録ミス");
            Check(!failedHide.Succeeded && await db.MClients.Where(row => row.ClId == customer.ClId).Select(row => row.ClFlag).SingleAsync() == 0
                && !await db.VisibilityHistory.AnyAsync(), "a failed bulk hide commits neither flags nor audit rows");
            Check((await InventoryService.SetVisibilityAsync([product.PrId], true, "取扱終了", "在庫側の記録")).Succeeded,
                "inventory visibility stages a separate durable history record");
            Check(ProductService.Hide(administrator.EmId, product.PrId, "取扱終了").Succeeded
                && ProductService.Hide(administrator.EmId, duplicate.PrId, "重複登録").Succeeded
                && CustomerService.Hide(administrator.EmId, customer.ClId, "登録ミス").Succeeded
                && CustomerService.Hide(administrator.EmId, otherCustomer.ClId, "登録ミス").Succeeded
                && SalesService.Hide(administrator.EmId, sale.SaId, "登録ミス").Succeeded
                && BusinessService.SetOrderVisibility(order.OrId, administrator.EmId, true, "登録ミス", out _),
                "existing module hide actions continue to archive records");

            var hidden = await HiddenDataService.ReadAsync(new() { PageSize = 10 });
            Check(hidden.Total == 7 && hidden.Rows.All(row => row.HiddenAt.HasValue && row.Actor == administrator.EmName)
                && hidden.Rows.Single(row => row.Module == "在庫管理").Comment == "在庫側の記録",
                "SQL combines hidden records with the correct native and common visibility history");
            var matches = await HiddenDataService.ReadAsync(new() { Keyword = $"P-{product.PrId:0000}", Reason = "取扱終了",
                From = DateTimeOffset.UtcNow.ToOffset(OrderHistoryService.JapanOffset).Date,
                To = DateTimeOffset.UtcNow.ToOffset(OrderHistoryService.JapanOffset).Date });
            Check(matches.Total == 2 && matches.Rows.All(row => row.Id == product.PrId),
                "server-side keyword, reason and inclusive dates return the two separate management records");

            var productRow = hidden.Rows.Single(row => row.Module == "商品管理" && row.Id == product.PrId);
            var duplicateRow = hidden.Rows.Single(row => row.Module == "商品管理" && row.Id == duplicate.PrId);
            var orderRow = hidden.Rows.Single(row => row.Module == "受注管理");
            var hiddenOrderEvent = (await HistoryManagementService.ReadAsync(db, new() { Module = "受注管理", OperationGroup = "非表示" })).Rows.Single();
            Check(!await HistoryManagementService.CanOpenDetailTargetAsync(db, hiddenOrderEvent),
                "an audit detail cannot open a currently hidden order");
            var failed = await HiddenDataService.RestoreAsync([productRow, duplicateRow], "");
            Check(!failed.Succeeded && await db.MProducts.AsNoTracking().CountAsync(row => row.PrFlag == ProductService.HiddenFlag) == 2
                && !await db.VisibilityHistory.AsNoTracking().AnyAsync(row => row.Operation == "再表示"),
                "a duplicate JAN rolls the entire batch back with no restore audit");
            var inventoryRow = hidden.Rows.Single(row => row.Module == "在庫管理");
            var saleRow = hidden.Rows.Single(row => row.Module == "売上管理");
            var restored = await HiddenDataService.RestoreAsync([productRow, inventoryRow, orderRow, saleRow], "検証");
            Check(restored.Succeeded && restored.Count == 4 && (await HiddenDataService.ReadAsync(new())).Total == 3,
                "mixed modules restore atomically and disappear from the hidden list");
            var currentOrder = await db.TOrders.AsNoTracking().SingleAsync(row => row.OrId == order.OrId);
            Check(currentOrder is { OrFlag: 0, OrStateFlag: 1, OrHidden: "登録ミス" }
                && await db.TStocks.Where(row => row.PrId == product.PrId).Select(row => row.StQuantity).SingleAsync() == 50
                && await db.TSaleDetails.Where(line => line.SaId == sale.SaId).SumAsync(line => line.SaPrTotalPrice) == 975m,
                "restore preserves the order state, stock balance, and recorded sales total");
            Check(await HiddenDataService.RestoreAsync([productRow], "") is { Succeeded: false } stale && stale.Message.Contains("すでに復元"),
                "a stale selection cannot create a second restore event");
            var events = await HistoryManagementService.ReadAsync(db, new() { OperationGroup = "復元", PageSize = 10 });
            Check(events.Total == 4 && events.Rows.All(row => row.Result == "成功" && row.OperationLabel == "復元"),
                "operation history merges native order and inventory events with the common restore log");
            var orderEvent = events.Rows.Single(row => row.Module == "受注管理");
            Check(await HistoryManagementService.CanOpenDetailTargetAsync(db, orderEvent), "an authorized visible order has a read-only detail link");
            var saleEvent = events.Rows.Single(row => row.Module == "売上管理");
            var saleDetail = new OperationHistoryDetail(saleEvent);
            Check(saleDetail.ShowMissingComparison && saleDetail.Fields.Any(field => field is { Name: "操作理由", Value: "検証" }),
                "shared visibility detail displays the stored reason and identifies missing comparisons");

            Check(BusinessService.ConfirmChumon(transactionOrder.ChId, administrator.EmId, out var confirmation, out _),
                "order confirmation still performs the existing transaction: " + confirmation);
            var stockUpdates = await InventoryService.ReadStockUpdatesAsync(new($"P-{product.PrId:0000}", product.PrName,
                administrator.EmName, null, null, StockUpdateDirection.Decrease, 1, 20), CancellationToken.None);
            Check(stockUpdates.Entries.Single() is { Before: 50, After: 48, Kind: InventoryActivityKind.OrderConfirmation },
                "the stock history filters show the quantity snapshots recorded by order confirmation");
            var movement = (await HistoryManagementService.ReadAsync(db, new() { Module = "在庫管理", OperationGroup = "在庫更新" })).Rows.Single();
            var movementDetail = new OperationHistoryDetail(movement);
            Check(movementDetail.Comparisons[0] is { Field: "現在庫数", Before: "50", After: "48" }
                && movementDetail.Comparisons[1] is { Field: "増減", After: "-2" }, "central stock detail uses the recorded before and after quantities");

            Check(!BusinessService.ConfirmChumon(transactionOrder.ChId, administrator.EmId, out _, out _)
                && await db.TSyukkos.CountAsync(row => row.OrId == order.OrId) == 1
                && await db.TStocks.Where(row => row.PrId == product.PrId).Select(row => row.StQuantity).SingleAsync() == 48,
                "repeating order confirmation does not create another outbound record or decrement stock again");
            var archive = await BusinessService.HideChumonsAsync([transactionOrder.ChId], administrator.EmId, "検証");
            var hiddenChumon = (await HiddenDataService.ReadAsync(new() { Module = "注文管理" })).Rows.Single();
            Check(archive.Succeeded && hiddenChumon.Id == transactionOrder.ChId
                && await db.TChumons.AsNoTracking().AnyAsync(row => row.ChId == transactionOrder.ChId && row.ChFlag == 2 && row.ChStateFlag == 1)
                && await db.TSyukkos.CountAsync(row => row.OrId == order.OrId) == 1
                && await db.TStocks.Where(row => row.PrId == product.PrId).Select(row => row.StQuantity).SingleAsync() == 48,
                "bulk hiding preserves the confirmed order, outbound record, and stock and exposes the order in central hidden data");
            Check((await HiddenDataService.RestoreAsync([hiddenChumon], "検証")).Succeeded,
                "central hidden data can restore the archived order");

            AppSession.Employee = sales;
            var scoped = await HiddenDataService.ReadAsync(new() { Module = "顧客管理" });
            Check(scoped.Total == 1 && scoped.Rows[0].Id == customer.ClId && !(await HiddenDataService.RestoreAsync([orderRow], "")).Succeeded,
                "sales cannot browse another office or restore an order");
            var competing = await Task.WhenAll(HiddenDataService.RestoreAsync([scoped.Rows[0]], ""),
                HiddenDataService.RestoreAsync([scoped.Rows[0]], ""));
            Check(competing.Count(result => result.Succeeded) == 1 && await db.VisibilityHistory.CountAsync(entry =>
                entry.Module == "顧客管理" && entry.TargetId == customer.ClId && entry.Operation == "再表示") == 1,
                "concurrent restores commit one flag change and one audit record");
            using var deniedCsv = new StringWriter();
            try
            {
                await HistoryManagementService.ExportAsync(db, new(), deniedCsv, CancellationToken.None);
                Check(false, "sales export must be denied");
            }
            catch (UnauthorizedAccessException) { Check(deniedCsv.ToString().Length == 0, "the service denies staff CSV before writing output"); }

            AppSession.Employee = administrator;
            await CheckLargeHistoryAsync(db, product.PrId, administrator);
            await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.T_VisibilityHistory");
            var legacy = (await HiddenDataService.ReadAsync(new() { Module = "顧客管理" })).Rows.Single();
            Check(legacy is { HiddenAt: null, Actor: "", CanRestore: true, CanRecordRestore: false, Reason: "登録ミス" },
                "a legacy hidden record uses stored visibility and reason without inferring date or actor");
            Check((await HiddenDataService.RestoreAsync([legacy], "")).Succeeded
                && await db.MClients.AsNoTracking().AnyAsync(row => row.ClId == legacy.Id && row.ClFlag == 0 && row.ClHidden == "登録ミス")
                && (await HiddenDataService.ReadAsync(new() { Module = "顧客管理" })).Total == 0,
                "restore works without the optional audit table and updates only the visibility flag");
            Check(!await VisibilityHistoryStore.IsAvailableAsync(db), "viewing and restoring without the optional table leaves its schema unchanged");
        }
        finally
        {
            AppSession.Employee = previousEmployee;
            try
            {
                if (created)
                {
                    using var cleanup = new SalesManagementContext();
                    await cleanup.Database.EnsureDeletedAsync();
                }
            }
            finally { Environment.SetEnvironmentVariable(variable, previousConnection); }
        }
    }

    private static async Task CheckLargeHistoryAsync(SalesManagementContext db, int productId, MEmployee actor)
    {
        const int volume = 2105;
        const string recordedProduct = "=検証\"式";
        var start = new DateTimeOffset(2026, 1, 5, 9, 0, 0, OrderHistoryService.JapanOffset);
        db.InventoryActivities.AddRange(Enumerable.Range(0, volume).Select(index => new InventoryActivity
        {
            BatchId = Guid.NewGuid(), ProductId = productId, ProductName = recordedProduct, OccurredAt = start.AddSeconds(index / 2),
            Kind = InventoryActivityKind.Adjustment, Before = index, After = index + 1,
            Reason = "ページ検証", ActorId = actor.EmId, ActorName = actor.EmName, ActorOfficeId = actor.SoId
        }));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        HistoryManagementFilter Filter(int page) => new()
        {
            Module = HistoryManagementService.StockModule, OperationGroup = "在庫更新", TargetNumber = $"P-{productId:0000}",
            TargetName = recordedProduct, Actor = actor.EmName, From = start.Date, To = start.Date,
            NewestFirst = false, PageIndex = page, PageSize = 100
        };
        var first = await HistoryManagementService.ReadAsync(db, Filter(0));
        var second = await HistoryManagementService.ReadAsync(db, Filter(1));
        Check(first.Total == volume && first.Rows.Count == 100 && first.Rows[0].RecordedAt == start
            && first.Rows[^1].RecordedAt <= second.Rows[0].RecordedAt
            && !first.Rows.Select(row => row.EventId).Intersect(second.Rows.Select(row => row.EventId)).Any(),
            "2,105 matching audit entries are sorted and paged without overlapping IDs");
        Console.WriteLine($"Audit count and two pages over {volume:N0} entries: {timer.ElapsedMilliseconds:N0} ms.");
        using var csv = new StringWriter();
        var count = await HistoryManagementService.ExportAsync(db, Filter(1), csv, CancellationToken.None);
        var lines = csv.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Check(count == volume && lines.Length == volume + 1 && lines[1].Contains(first.Rows[0].Timestamp)
            && lines[1].Contains("\"'=検証\"\"式\""), "CSV emits every filtered page in the selected order and escapes formula-like text and quotes");
    }
}
