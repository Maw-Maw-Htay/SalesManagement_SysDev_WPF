using Microsoft.EntityFrameworkCore;
using SalesManagement_SysDev;

internal static class InventoryReportQueryChecks
{
    internal static async Task RunAsync(SalesManagementContext db, MEmployee admin, MEmployee logistics, MEmployee sales, MProduct source)
    {
        AppSession.Employee = admin;
        var filters = new InventoryFilters("在庫UX検証", "", "", "", "", null, null, null, InventorySort.Quantity, true);
        var expected = await InventoryService.ReadPageAsync(db, filters, 1, int.MaxValue, false, default);
        var selected = new[] { expected.Rows[^1].ProductId, expected.Rows[0].ProductId, int.MaxValue };
        var fixedId = expected.Rows[0].ProductId;
        var configured = await InventoryService.SaveReorderAsync(fixedId, null,
            new InventoryReorderPolicy(InventoryReorderMode.FixedQuantity, 10, 12, null, null, null));
        Assert(configured.Succeeded, "inventory export fixture uses existing persisted reorder settings");
        var before = await db.TStocks.AsNoTracking().OrderBy(x => x.StId).Select(x => new { x.StId, x.PrId, x.StQuantity, x.StFlag }).ToArrayAsync();
        var historyBefore = (await db.InventoryActivities.CountAsync(), await db.OperationHistories.CountAsync());
        var actor = InventoryReportActor.Capture();
        var data = await InventoryReports.ReadAsync(filters, selected, actor, default);
        Assert(data.Search.Select(x => x.Stock.ProductId).SequenceEqual(expected.Rows.Select(x => x.ProductId)),
            "inventory report current results include all pages in the applied global sort order");
        Assert(data.Selected.Select(x => x.Stock.ProductId).SequenceEqual(expected.Rows.Where(x => selected.Contains(x.ProductId)).Select(x => x.ProductId)),
            "selected report rows are revalidated, sorted and exclude missing selected IDs");
        Assert(data.All.Count > data.Search.Count && data.All.All(x => x.Stock.StockState == InventoryStockState.Available
            && x.Stock.Quantity >= 0 && x.Stock.SafetyStock >= 0 && x.Stock.ManagementFlag == 0),
            "all inventory removes search filters but excludes unregistered, hidden, duplicate and invalid balances");
        var hiddenIds = await db.TStocks.Where(x => x.StFlag == 2).Select(x => x.PrId).ToArrayAsync();
        Assert(data.All.All(x => !hiddenIds.Contains(x.Stock.ProductId)), "hidden inventory is excluded from every export scope");
        foreach (var scope in Enum.GetValues<OrderExportScope>())
        {
            var normal = data.Rows(scope, InventoryReportKind.List);
            var shortages = data.Rows(scope, InventoryReportKind.Shortage);
            Assert(shortages.Select(x => x.Stock.ProductId).SequenceEqual(normal.Where(x => x.Stock.Condition is InventoryCondition.Low or InventoryCondition.Empty).Select(x => x.Stock.ProductId)),
                $"inventory {scope} extracts shortage records only after applying scope");
        }
        Assert(data.All.Single(x => x.Stock.ProductId == fixedId).Replenishment == 12 && data.SettingsAvailable,
            "fixed replenishment uses the actual saved OrderQuantity");
        Assert(data.All.Single(x => x.Stock.ProductId == source.PrId) is { Mode: InventoryReorderMode.Periodic, Replenishment: null },
            "periodic target inventory is not invented as a fixed replenishment quantity");
        var empty = await InventoryReports.ReadAsync(filters with { QuickSearch = "存在しない検索条件" }, [], actor, default);
        Assert(empty.Search.Count == 0 && empty.All.Count == data.All.Count,
            "empty search scopes still offer all authorized inventory without changing the sort");
        AppSession.Employee = logistics;
        var logisticsData = await InventoryReports.ReadAsync(filters, [], InventoryReportActor.Capture(), default);
        var pending = await PurchaseOrderService.ReadOutstandingPurchaseQuantitiesAsync(db, logisticsData.All.Select(x => x.Stock.ProductId).ToArray());
        Assert(logisticsData.All.All(x => x.Stock.OutstandingPurchaseQuantity == pending.GetValueOrDefault(x.Stock.ProductId)),
            "logistics report quantities retain the existing office-scoped outstanding-purchase service");
        AppSession.Employee = sales;
        try { _ = InventoryReportActor.Capture(); throw new Exception("sales export was allowed"); }
        catch (UnauthorizedAccessException) { Assert(true, "sales cannot capture an inventory export actor"); }
        AppSession.Employee = admin;
        var stale = actor with { Office = actor.Office + 1 };
        try { await InventoryReports.ReadAsync(filters, [], stale, default); throw new Exception("stale actor was accepted"); }
        catch (UnauthorizedAccessException) { Assert(true, "inventory report rechecks current actor identity and office"); }
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        try { await InventoryReports.ReadAsync(filters, [], actor, cancellation.Token); throw new Exception("cancelled report was accepted"); }
        catch (OperationCanceledException) { Assert(true, "inventory report data acquisition supports cancellation"); }
        var after = await db.TStocks.AsNoTracking().OrderBy(x => x.StId).Select(x => new { x.StId, x.PrId, x.StQuantity, x.StFlag }).ToArrayAsync();
        Assert(before.SequenceEqual(after) && historyBefore == (await db.InventoryActivities.CountAsync(), await db.OperationHistories.CountAsync()),
            "inventory report queries do not write balances, visibility, movement history or routine audit entries");
    }
    private static void Assert(bool value, string message)
    { if (!value) throw new InvalidOperationException("FAIL: " + message); Console.WriteLine("PASS " + message); }
}
