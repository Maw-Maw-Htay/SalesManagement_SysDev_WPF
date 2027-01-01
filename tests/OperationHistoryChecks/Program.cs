using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SalesManagement_SysDev;

const string prefix = "SalesManagement_OperationHistoryChecks_";
var catalog = prefix + Guid.NewGuid().ToString("N");
var server = args.Length == 0 ? @"(localdb)\MSSQLLocalDB" : args.Single();
if (!server.StartsWith(@"(localdb)\", StringComparison.OrdinalIgnoreCase))
    throw new ArgumentException("These checks require LocalDB.");
var connection = new SqlConnectionStringBuilder
{
    DataSource = server, InitialCatalog = catalog, IntegratedSecurity = true, TrustServerCertificate = true
};
Environment.SetEnvironmentVariable("SALESMANAGEMENT_CONNECTION_STRING", connection.ConnectionString);
var created = false;
try
{
    using var db = new SalesManagementContext();
    Check(db.Database.GetDbConnection().Database == catalog, "generated catalog is the configured target");
    created = db.Database.EnsureCreated();
    Check(created, "created the isolated catalog");
    db.Database.OpenConnection();
    Check(db.Database.GetDbConnection().Database == catalog, "connected to the isolated catalog");
    DatabaseInitializer.EnsureReady();
    RunScript(db, "PrepareStockMovementHistory.sql");
    RunScript(db, "PrepareStockHideHistory.sql");


    foreach (var module in HistoryManagementService.GetModules("管理者").Where(x => x.Key.Length > 0))
    {
        Check(HistoryPresentation.Operation(module.Key, "register").EndsWith("登録"),
            $"Japanese operation label for {module.Key}");
    }
    var comparison = HistoryPresentation.Compare("入庫管理",
        "{\"WaShelfFlag\":0,\"EmId\":null,\"WaDate\":null,\"Password\":\"secret\"}",
        "{\"WaShelfFlag\":1,\"EmId\":3,\"WaDate\":\"2026-12-21T00:00:00\",\"Password\":\"changed\"}");
    Check(comparison.Count == 3 && comparison.Any(x => x.Before == "未確定" && x.After == "確定済み")
        && comparison.Any(x => x.After == "2026/12/21") && comparison.All(x => !x.Field.Contains("Password")),
        "receipt comparison translates recorded fields and omits sensitive unlisted properties");
    Check(HistoryPresentation.Compare("商品管理", "{invalid", null).Count == 0,
        "invalid and missing snapshots are safe");
    var employeesBefore = db.MEmployees.Count();
    var readiness = new LoginViewModel(() => throw new InvalidOperationException("This test must not authenticate."), () => { });
    Check(!await readiness.PrepareDatabaseAsync() && !readiness.DatabaseReady
        && readiness.Message == OperationHistorySchemaException.UpdateMessage,
        "login blocks missing audit schema with the Japanese update message");
    Check(db.Database.SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID(N'dbo.T_OperationHistory', N'U') IS NULL THEN 1 ELSE 0 END AS [Value]").Single() == 1,
        "login compatibility check does not create the missing table");
    AppSession.Employee = db.MEmployees.AsNoTracking().Include(x => x.Po).Include(x => x.So)
        .Single(x => x.Po.PoName == "管理者");
    var existingProduct = db.MProducts.AsNoTracking().First();
    var existingCustomer = db.MClients.AsNoTracking().First(x => x.SoId == AppSession.Employee.SoId);
    Check(!BusinessService.CreateOrder(AppSession.Employee.EmId, existingCustomer.ClId, existingCustomer.SoId, DateTime.Today,
        null, [new OrderDetailUpdate(null, existingProduct.PrId, 1, existingProduct.Price)], out var missingOrderId,
        out var missingSchemaMessage) && missingOrderId == 0 && missingSchemaMessage == OperationHistorySchemaException.UpdateMessage
        && !db.TOrders.Any() && !db.TOrderDetails.Any(),
        "order registration with missing audit schema fails before it writes any records");
    var legacyOffice = db.MEmployees.Where(x => x.Po.PoName == "管理者").Select(x => x.SoId).Single();
    db.OrderOperationHistories.Add(new OrderOperationHistory
    {
        RecordedAt = DateTimeOffset.UtcNow.AddDays(-1), Operation = OrderHistoryOperations.Baseline,
        OrderId = 990001, OfficeId = legacyOffice, CustomerId = 1, CustomerName = "Legacy fixture customer",
        Details = "Legacy fixture snapshot", ActorName = "", ActorOfficeName = ""
    });
    db.SaveChanges();
    try
    {
        RunScript(db, "PrepareOperationHistory.sql");
        throw new InvalidOperationException("The migration ran without a target confirmation.");
    }
    catch (SqlException error) when (error.Number == 51000) { }

    db.Database.ExecuteSqlInterpolated($"EXEC sys.sp_set_session_context N'OperationHistoryExpectedCatalog', {catalog}");
    RunScript(db, "PrepareOperationHistory.sql");
    RunScript(db, "PrepareOperationHistory.sql");
    Check(await readiness.PrepareDatabaseAsync() && readiness.DatabaseReady,
        "login can retry and accepts the migrated schema");
    db.Database.ExecuteSqlRaw("ALTER TABLE dbo.T_OperationHistory NOCHECK CONSTRAINT CK_OperationHistory_Payload;");
    try
    {
        Check(!await readiness.PrepareDatabaseAsync() && readiness.Message == OperationHistorySchemaException.UpdateMessage,
            "login rejects a disabled required constraint");
    }
    finally
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE dbo.T_OperationHistory WITH CHECK CHECK CONSTRAINT CK_OperationHistory_Payload;");
    }
    db.Database.ExecuteSqlRaw("""
        CREATE USER OperationHistoryFixtureWriter WITHOUT LOGIN;
        GRANT SELECT ON dbo.T_OperationHistory TO OperationHistoryFixtureWriter;
        EXECUTE AS USER = 'OperationHistoryFixtureWriter';
        """);
    try
    {
        try
        {
            await OperationHistorySchema.EnsureCompatibleAsync(db, default);
            throw new InvalidOperationException("A read-only audit user was accepted.");
        }
        catch (OperationHistorySchemaException) { Console.WriteLine("PASS missing insert permission is detected"); }
    }
    finally { db.Database.ExecuteSqlRaw("REVERT;"); }
    db.Database.ExecuteSqlRaw("""
        GRANT INSERT ON dbo.T_OperationHistory TO OperationHistoryFixtureWriter;
        EXECUTE AS USER = 'OperationHistoryFixtureWriter';
        """);
    try
    {
        await OperationHistorySchema.EnsureCompatibleAsync(db, default);
        Console.WriteLine("PASS SELECT and INSERT are sufficient without owner permissions");
    }
    finally { db.Database.ExecuteSqlRaw("REVERT;"); }
    Check(db.MEmployees.Count() == employeesBefore && !db.OperationHistories.Any()
        && db.OrderOperationHistories.Any(x => x.OrderId == 990001 && x.ActorEmployeeId == null),
        "migration rerun preserves baseline rows and missing actor metadata");

    var admin = db.MEmployees.AsNoTracking().Include(x => x.Po).Include(x => x.So).Single(x => x.Po.PoName == "管理者");
    var sales = db.MEmployees.AsNoTracking().Include(x => x.Po).Include(x => x.So).Single(x => x.Po.PoName == "営業");
    var logistics = db.MEmployees.AsNoTracking().Include(x => x.Po).Include(x => x.So).Single(x => x.Po.PoName == "物流");
    AppSession.Employee = admin;
    var employee = EmployeeService.Create(admin.EmId, 550001, "Audit fixture", "06-5555-0101",
        logistics.SoId, sales.PoId, "test1234");
    Check(employee.Succeeded, employee.Message);
    var otherSales = db.MEmployees.AsNoTracking().Include(x => x.Po).Include(x => x.So).Single(x => x.EmId == 550001);
    var customer = CustomerService.Create(admin.EmId, "Audit customer", "06-5555-0102", "5300001",
        "Test location", "06-5555-0103", admin.SoId);
    Check(customer.Succeeded, customer.Message);
    var product = db.MProducts.AsNoTracking().First();
    var newProduct = ProductService.Create(admin.EmId, new ProductInput(null, "Audit product", product.MaId, product.ScId,
        "TEST-1", "白", DateTime.Today, 100, 1));
    Check(newProduct.Succeeded, newProduct.Message);
    var purchase = PurchaseOrderService.Register(admin.EmId, product.MaId, DateTime.Today, [new PurchaseLineInput(product.PrId, 2)]);
    Check(purchase.Succeeded, purchase.Message);
    var purchaseConfirmation = PurchaseOrderService.Confirm(purchase.OrderId!.Value, admin.EmId);
    Check(purchaseConfirmation.Succeeded, purchaseConfirmation.Message);
    var receiptId = db.TWarehousings.Where(x => x.HaId == purchase.OrderId).Select(x => x.WaId).Single();
    var receipt = WarehousingService.ConfirmShelf(admin.EmId, receiptId, [new WarehouseMovementLineInput(product.PrId, 2)]);
    Check(receipt.Succeeded, receipt.Message);

    var registrationId = Guid.NewGuid();
    Check(BusinessService.CreateOrder(admin.EmId, customer.CustomerId!.Value, admin.SoId, DateTime.Today,
        null, [new OrderDetailUpdate(null, product.PrId, 1, product.Price)], out var orderId, out var registrationMessage,
        commandId: registrationId), registrationMessage);
    Check(!BusinessService.CreateOrder(admin.EmId, customer.CustomerId.Value, admin.SoId, DateTime.Today,
        null, [new OrderDetailUpdate(null, product.PrId, 1, product.Price)], out _, out _, commandId: registrationId)
        && db.TOrders.Count() == 1 && db.OperationHistories.Count(row => row.CommandId == registrationId) == 1,
        "resending the same registration does not create a second document or audit event");
    using (IOrderRegistrationDataSource source = new OrderRegistrationDataSource())
    {
        var saved = source.LoadRegisteredOrder(orderId)!;
        Check(source.Update(saved, admin.EmId, customer.CustomerId.Value, saved.OrderDate, saved.DeliveryDate, "isolated order update",
            saved.Lines.Select(line => new OrderDetailUpdate(line.DetailId, line.ProductId, line.Quantity, line.UnitPrice)).ToArray(),
            out var updateMessage), updateMessage);
        Check(db.OperationHistories.Any(row => row.ModuleCode == "orders" && row.OperationCode == "update"
                && row.TargetKey == orderId.ToString() && row.LegacyEventId.HasValue),
            "updating only the order note still writes a linked shared event");
    }
    var auditCount = db.OperationHistories.Count();
    Check(BusinessService.SetOrderVisibility(orderId, admin.EmId, true, "review check", out var hideMessage), hideMessage);
    Check(!BusinessService.SetOrderVisibility(orderId, admin.EmId, true, "review check", out _), "repeat hide rejected");
    Check(db.OperationHistories.Count() == auditCount + 1, "repeat hide does not duplicate the event");
    Check(BusinessService.SetOrderVisibility(orderId, admin.EmId, false, "restore check", out var restoreMessage), restoreMessage);
    Check(BusinessService.ConfirmOrder(orderId, admin.EmId, out var orderMessage), orderMessage);
    var chumon = db.TChumons.Single(x => x.OrId == orderId);
    Check(BusinessService.ConfirmChumon(chumon.ChId, admin.EmId, out var chumonMessage, out var outboundId), chumonMessage);
    Check(BusinessService.ConfirmSyukko(outboundId!.Value, admin.EmId, out var outboundMessage), outboundMessage);
    var arrivalId = db.TArrivals.Where(x => x.OrId == orderId).Select(x => x.ArId).Single();
    Check(BusinessService.ConfirmArrival(arrivalId, admin.EmId, out var arrivalMessage), arrivalMessage);
    var shipmentId = db.TShipments.Where(x => x.OrId == orderId).Select(x => x.ShId).Single();
    Check(BusinessService.ConfirmShipment(shipmentId, admin.EmId, out var shipmentMessage), shipmentMessage);

    var expectedOrderNumber = $"ORD-{orderId:000000}";
    var businessArrival = (await BusinessHistoryService.ReadAsync("入荷管理")).Single(x => x.Id == arrivalId);
    var businessShipment = (await BusinessHistoryService.ReadAsync("出荷管理")).Single(x => x.Id == shipmentId);
    var businessSale = (await BusinessHistoryService.ReadAsync("売上管理"))
        .Single(x => x.Id == db.TSales.Where(sale => sale.OrId == orderId).Select(sale => sale.SaId).Single());
    Check(new[] { businessArrival, businessShipment, businessSale }.All(x =>
        x.RelatedNumber == expectedOrderNumber && x.DocumentEmployee == admin.EmName),
        "business history reports the stored sales-order foreign key and document employee for arrival, shipment and sales");
    var sale = db.TSales.AsNoTracking().Single(x => x.OrId == orderId);

    var adminPage = await HistoryManagementService.ReadAsync(db, new() { PageSize = 100 });
    Check(adminPage.Rows.Select(x => x.Module).Distinct().Count() == 12, "central history shows all 12 modules");
    Check(adminPage.Rows.Count == db.OperationHistories.Count() + 1
        && adminPage.Rows.Any(row => row.OrderId == 990001 && row.ActorName == "未記録"),
        "unlinked legacy history remains accessible and linked entries are displayed once");
    Check(db.OrderOperationHistories.Count(x => x.OrderId == orderId) == 5 && db.EmployeeAssignmentHistories.Any(),
        "order and employee legacy consumers still have their entries");
    Check(!db.OperationHistories.Any(x => x.AfterJson != null && x.AfterJson.Contains("test1234")), "snapshots exclude credentials");
    var sorted = await HistoryManagementService.ReadAsync(db, new() { PageSize = 2, SortColumn = nameof(HistoryEventRow.TargetName) });
    Check(sorted.Rows.Count == 2 && sorted.Total == adminPage.Total, "shared sorts and pages retain total");
    Check((await HistoryManagementService.ReadAsync(db, new() { Module = "受注管理", Operation = "受注確定" })).Total == 1,
        "existing operation filter reaches the linked confirmation");
    Check((await HistoryManagementService.ReadAsync(db, new() { Module = "受注管理", TargetNumber = $"ORD-{orderId}" }))
        .Rows.Count(row => row.OrderId == orderId) == 5,
        "short order number search includes shared events");
    Check((await HistoryManagementService.ReadAsync(db, new() { Module = "受注管理", Keyword = "表示復帰理由" })).Total == 1,
        "keyword search includes linked legacy details");
    var orderRow = adminPage.Rows.Single(x => x.OrderId == orderId && x.Operation == "受注確定");
    Check((await HistoryManagementService.ReadTimelineAsync(db, orderRow)).Count == 5, "order timeline has no duplicates");
    var alteredTarget = orderRow with { OrderId = 999999, Module = "商品管理" };
    Check((await HistoryManagementService.ReadTimelineAsync(db, alteredTarget)).Count == 5,
        "timeline derives management type and internal ID from the authorized persisted event");
    foreach (var moduleRow in adminPage.Rows.GroupBy(row => row.Module).Select(group => group.First()))
    {
        var moduleTimeline = await HistoryManagementService.ReadTimelineAsync(db, moduleRow);
        Check(moduleTimeline.Count > 0 && moduleTimeline.All(row => row.Module == moduleRow.Module
            && row.TargetNumber == moduleRow.TargetNumber),
            $"timeline isolates the selected record in {moduleRow.Module}");
    }


    AppSession.Employee = sales;
    var salesPage = await HistoryManagementService.ReadAsync(db, new() { PageSize = 100 });
    Check(salesPage.Rows.Any(x => x.Module == "売上管理") && salesPage.Rows.All(x => x.Module != "社員管理"),
        "own-office sales can read sales and cannot read employee events");
    AppSession.Employee = otherSales;
    Check((await HistoryManagementService.ReadAsync(db, new())).Total == 0, "other office cannot see events or counts");
    await CheckDeniedAsync(() => HistoryManagementService.ReadTimelineAsync(db, orderRow));
    AppSession.Employee = logistics;
    var logisticsPage = await HistoryManagementService.ReadAsync(db, new() { PageSize = 100 });
    var logisticsProduct = logisticsPage.Rows.First(row => row.Module == "商品管理");
    Check(!logisticsPage.Counts.ContainsKey("受注管理") && !logisticsPage.Counts.ContainsKey("社員管理"),
        "logistics can read product history without seeing order or employee counts");
    Check(await HistoryManagementService.ReadSharedDetailsAsync(db, logisticsProduct.SharedEventId!.Value, default) != null
        && (await HistoryManagementService.ReadTimelineAsync(db, logisticsProduct)).All(row => row.Module == "商品管理"),
        "logistics can open details and timeline for a permitted event");
    Check(await HistoryManagementService.ReadSharedDetailsAsync(db, orderRow.SharedEventId!.Value, default) == null,
        "logistics cannot open an order audit event by ID");
    await CheckDeniedAsync(() => HistoryManagementService.ReadAsync(db, new() { Module = "受注管理" }));
    await CheckDeniedAsync(() => HistoryManagementService.ReadTimelineAsync(db, orderRow));
    AppSession.Employee = admin;
    var newSale = SalesService.Hide(admin.EmId, sale.SaId, "sale test");
    Check(newSale.Succeeded, newSale.Message);
    Check(db.OperationHistories.Any(x => x.ModuleCode == "sales" && x.OperationCode == "hide"), "sales hide is recorded");
    var hiddenSale = (await HiddenHistoryService.ReadAsync("売上管理", "sale test")).Single(row => row.Id == sale.SaId);
    Check(hiddenSale.ActorId == admin.EmId && hiddenSale.ActorName == admin.EmName && hiddenSale.OfficeName == admin.So.SoName
        && hiddenSale.HiddenAt.HasValue && hiddenSale.Reason == "sale test", "hidden sales display the shared hide event actor, office, date and reason");
    AppSession.Employee = otherSales;
    Check(!(await HiddenHistoryService.ReadAsync("売上管理")).Any(row => row.Id == sale.SaId),
        "hidden sales do not cross sales-office scope");
    AppSession.Employee = admin;

    // Take failures through the actual service transaction after legacy and business rows were staged.
    var ordersBefore = db.TOrders.Count();
    var legacyBefore = db.OrderOperationHistories.Count();
    var eventsBefore = db.OperationHistories.Count();
    db.Database.ExecuteSqlRaw("CREATE TRIGGER dbo.OperationHistoryReject ON dbo.T_OperationHistory AFTER INSERT AS THROW 51022, N'Isolated rollback test', 1;");
    Check(!BusinessService.CreateOrder(admin.EmId, customer.CustomerId.Value, admin.SoId, DateTime.Today,
        null, [new OrderDetailUpdate(null, product.PrId, 1, product.Price)], out _, out _), "audit insert failure reaches business caller");
    db.Database.ExecuteSqlRaw("DROP TRIGGER dbo.OperationHistoryReject;");
    Check(db.TOrders.Count() == ordersBefore && db.OrderOperationHistories.Count() == legacyBefore
        && db.OperationHistories.Count() == eventsBefore, "audit insert failure rolls back all writes");

    var commandId = Guid.NewGuid();
    var activeCustomer = db.MClients.Single(x => x.ClId == customer.CustomerId);
    using (var tx = OperationAuditService.Begin(db, IsolationLevel.Serializable, "customer", "update", commandId: commandId))
    {
        activeCustomer.ClName = "Audit customer updated";
        db.SaveChanges();
        tx.Commit();
    }
    try
    {
        using var duplicate = OperationAuditService.Begin(db, IsolationLevel.Serializable, "customer", "update", commandId: commandId);
        throw new Exception("The completed command was accepted twice.");
    }
    catch (InvalidOperationException error) when (error.Message.Contains("記録済み")) { }
    Check(db.OperationHistories.Count(x => x.CommandId == commandId) == 1, "stable command replay is rejected");

    var approver = EmployeeService.Create(admin.EmId, 550002, "Audit approval fixture", "06-5555-0104",
        admin.SoId, admin.PoId, "test5678");
    Check(approver.Succeeded, approver.Message);
    var stock = db.TStocks.AsNoTracking().Single(x => x.PrId == product.PrId);
    var inventoryRow = new InventoryRowData(stock.StId, product.PrId, "", product.PrName, "", "", "", "",
        product.PrReleaseDate, stock.StQuantity, product.PrSafetyStock, stock.StFlag);
    var adjustment = InventoryService.UpdateQuantity(inventoryRow, stock.StQuantity + 1, "audit approval check", 550002, "test5678");
    Check(adjustment.Succeeded, adjustment.Message);
    var adjustmentEvent = db.OperationHistories.AsNoTracking().Single(x => x.OperationCode == "adjust_stock");
    Check(adjustmentEvent.ActorEmployeeId == admin.EmId && adjustmentEvent.ActorOfficeId == admin.SoId
        && adjustmentEvent.ScopeOfficeId == admin.SoId && adjustmentEvent.ApproverEmployeeId == 550002
        && adjustmentEvent.ApprovedAt.HasValue && adjustmentEvent.Reason == "audit approval check"
        && adjustmentEvent.BeforeJson!.Contains($"\"StQuantity\":{stock.StQuantity}")
        && adjustmentEvent.AfterJson!.Contains($"\"StQuantity\":{stock.StQuantity + 1}"),
        "manual stock adjustment retains actor, scope, approver, reason and quantity snapshots");
    var settingsSnapshot = InventoryService.LoadReorderAsync(product.PrId).GetAwaiter().GetResult();
    var fixedPolicy = new InventoryReorderPolicy(InventoryReorderMode.FixedQuantity, 0, 23, null, null, null);
    var fixedSave = InventoryService.SaveReorderAsync(product.PrId, settingsSnapshot.Version, fixedPolicy).GetAwaiter().GetResult();
    Check(fixedSave.Succeeded, "fixed reorder policy uses the existing persistence service");
    var fixedReload = InventoryService.LoadReorderAsync(product.PrId).GetAwaiter().GetResult();
    Check(fixedReload.Policy == fixedPolicy && fixedReload.Version != null,
        "fixed reorder point and quantity survive a database reload");
    var periodicPolicy = new InventoryReorderPolicy(InventoryReorderMode.Periodic, null, null, 14, 80, DateTime.Today.AddDays(14));
    var periodicSave = InventoryService.SaveReorderAsync(product.PrId, fixedReload.Version, periodicPolicy).GetAwaiter().GetResult();
    Check(periodicSave.Succeeded, "periodic reorder policy uses the existing concurrency version");
    var periodicReload = InventoryService.LoadReorderAsync(product.PrId).GetAwaiter().GetResult();
    Check(periodicReload.Policy == periodicPolicy, "periodic days, target quantity and next order date survive a database reload");
    var afterSettings = db.TStocks.AsNoTracking().Single(x => x.StId == stock.StId);
    Check(afterSettings.StQuantity == stock.StQuantity + 1 && afterSettings.StFlag == stock.StFlag,
        "reorder settings do not change inventory quantities or visibility");
    await InventoryUxQueryChecks.RunAsync(db, admin, product);
    await InventoryDetailHistoryChecks.RunAsync(db, admin, logistics, sales, product, chumon.ChId, receiptId);
    await InventoryReportQueryChecks.RunAsync(db, admin, logistics, sales, product);
    AppSession.Employee = admin;
    foreach (var module in HiddenHistoryService.GetModules("管理者"))
    {
        var hiddenRows = await HiddenHistoryService.ReadAsync(module);
        Check(hiddenRows.All(row => row.Module == module), $"hidden-data query maps records for {module}");
    }
    var recordedModules = await db.OperationHistories
        .Where(x => x.ActorEmployeeId == admin.EmId && x.ActorOfficeId == admin.SoId
            && x.ActorName == admin.EmName && x.ActorOfficeName == admin.So.SoName)
        .Select(x => x.ModuleCode).Distinct().ToArrayAsync();
    Check(recordedModules.Length == 12, "all 12 modules retain the actual actor and actor office in shared audit snapshots");
    var populatedEventIds = await db.OperationHistories.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
    RunScript(db, "PrepareOperationHistory.sql");
    Check(populatedEventIds.SequenceEqual(await db.OperationHistories.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync()),
        "rerunning the migration preserves all populated shared audit event IDs");
    Console.WriteLine("Operation history integration checks passed.");
}
finally
{
    AppSession.Employee = null;
    SqlConnection.ClearAllPools();
    if (created && catalog == prefix + catalog[prefix.Length..]
        && Guid.TryParseExact(catalog[prefix.Length..], "N", out _))
    {
        var adminConnection = new SqlConnectionStringBuilder(connection.ConnectionString) { InitialCatalog = "master" };
        using var sql = new SqlConnection(adminConnection.ConnectionString);
        sql.Open();
        using var drop = sql.CreateCommand();
        drop.CommandText = $"DROP DATABASE [{catalog}]";
        drop.ExecuteNonQuery();
    }
}

static void RunScript(SalesManagementContext db, string filename) =>
    db.Database.ExecuteSqlRaw(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, filename)));

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    Console.WriteLine("PASS " + message);
}

static async Task CheckDeniedAsync(Func<Task> action)
{
    try
    {
        await action();
        throw new InvalidOperationException("The unauthorized history request was accepted.");
    }
    catch (UnauthorizedAccessException) { Console.WriteLine("PASS unauthorized history request denied"); }
}
