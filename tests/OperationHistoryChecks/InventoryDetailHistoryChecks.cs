using Microsoft.EntityFrameworkCore;
using SalesManagement_SysDev;

internal static class InventoryDetailHistoryChecks
{
    internal static async Task RunAsync(SalesManagementContext db, MEmployee admin, MEmployee logistics, MEmployee sales,
        MProduct product, int orderId, int receiptId)
    {
        var otherOffice = await db.MSalesOffices.Where(x => x.SoId != logistics.SoId).Select(x => x.SoId).FirstAsync();
        var start = DateTimeOffset.UtcNow.AddDays(1);
        var records = Enumerable.Range(0, 8).Select(index => new InventoryActivity
        {
            BatchId = Guid.NewGuid(), ProductId = product.PrId, ProductName = product.PrName,
            OccurredAt = start.AddMinutes(index / 2), Kind = InventoryActivityKind.Adjustment,
            Before = 100, After = index % 3 == 0 ? 110 : 97, Reason = "detail fixture", ActorId = admin.EmId,
            ActorOfficeId = admin.SoId, TransactionOfficeId = index % 2 == 0 ? otherOffice : logistics.SoId,
            ActorName = admin.EmName, ApproverId = 550002,
            OrderId = null, ReceiptId = null
        }).ToArray();
        var hidden = new InventoryActivity { BatchId = Guid.NewGuid(), ProductId = product.PrId, ProductName = product.PrName,
            OccurredAt = start.AddHours(1), Kind = InventoryActivityKind.Hidden, Before = 100, After = 100,
            Reason = "not a quantity movement", ActorId = admin.EmId, ActorOfficeId = admin.SoId,
            TransactionOfficeId = admin.SoId, ActorName = admin.EmName };
        var foreign = await db.MProducts.FirstAsync(x => x.PrId != product.PrId && !x.TChumonDetails.Any(line => line.ChId == orderId)
            && !x.TWarehousingDetails.Any(line => line.WaId == receiptId));
        var wrongReference = new InventoryActivity { BatchId = Guid.NewGuid(), ProductId = foreign.PrId, ProductName = foreign.PrName,
            OccurredAt = start.AddHours(2), Kind = InventoryActivityKind.OrderConfirmation, Before = 10, After = 9,
            Reason = "mismatched reference", ActorId = admin.EmId, ActorOfficeId = admin.SoId,
            TransactionOfficeId = admin.SoId, ActorName = admin.EmName, OrderId = orderId };
        db.InventoryActivities.AddRange(records); db.InventoryActivities.AddRange(hidden, wrongReference); await db.SaveChangesAsync();
        AppSession.Employee = admin;
        var recent = await BusinessHistoryService.ReadInventoryMovementsAsync(product.PrId);
        var expected = records.OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id).Take(5).Select(x => x.Id);
        Assert(recent.Count == 5 && recent.Select(x => x.Id).SequenceEqual(expected), "recent stock movements take five newest timestamps with stable history-ID ties");
        Assert(recent.All(x => x.ProductId == product.PrId && x.Id != hidden.Id), "quantity movements exclude foreign products and hide/restore metadata");
        var documents = await BusinessHistoryService.ReadInventoryMovementsAsync(product.PrId, null);
        Assert(documents.Any(x => x.Kind == "入庫" && x.Change > 0 && x.DocumentNumber == $"IN-{receiptId:000000}" && x.CanOpenDocument),
            "receipt history uses actual receipt numbers and recorded positive deltas");
        Assert(documents.Any(x => x.Kind == "注文確定" && x.DocumentNumber == $"CH-{orderId:000000}" && x.Change < 0 && x.CanOpenDocument),
            "order confirmation history uses T_Chumon references, not fabricated ORD numbers");
        Assert(documents.Where(x => x.CanOpenDocument).All(x => x.DocumentId == orderId || x.DocumentId == receiptId),
            "only existing supported document identifiers become links");
        var wrong = await BusinessHistoryService.ReadInventoryMovementsAsync(foreign.PrId);
        Assert(wrong.Single(x => x.Id == wrongReference.Id).CanOpenDocument == false, "documents belonging to another product cannot become links");
        var all = await BusinessHistoryService.ReadInventoryMovementsAsync(product.PrId, null);
        var linked = await BusinessHistoryService.ReadAsync("在庫管理", inventoryProductId: product.PrId);
        Assert(linked.Count == all.Count && linked.All(x => x.Target.StartsWith($"P-{product.PrId:0000} ")),
            "existing history window receives an exact product filter and product-code search target");
        var original = await BusinessHistoryService.ReadAsync("在庫管理");
        Assert(original.Any(x => x.Id == hidden.Id), "unfiltered existing business history retains its original inclusion rules");
        AppSession.Employee = logistics;
        var scoped = await BusinessHistoryService.ReadInventoryMovementsAsync(product.PrId, null);
        var allowed = await db.InventoryActivities.AsNoTracking().Where(x => x.ProductId == product.PrId && x.TransactionOfficeId == logistics.SoId
            && (x.Kind == InventoryActivityKind.Adjustment || x.Kind == InventoryActivityKind.Receipt || x.Kind == InventoryActivityKind.OrderConfirmation))
            .Select(x => x.Id).ToListAsync();
        Assert(scoped.Select(x => x.Id).ToHashSet().SetEquals(allowed), "recent and full movement history preserve logistics transaction-office scope");
        Assert(scoped.Where(x => x.Kind == "注文確定").All(x => !x.CanOpenDocument), "logistics history does not grant order-document access");
        AppSession.Employee = sales;
        try { await BusinessHistoryService.ReadInventoryMovementsAsync(product.PrId); throw new Exception("unauthorized history was accepted"); }
        catch (UnauthorizedAccessException) { Assert(true, "inventory detail history denies the sales role"); }
        AppSession.Employee = admin;
        var fresh = await InventoryService.LoadProductAsync(product.PrId);
        Assert(fresh != null && fresh.Quantity == (await db.TStocks.AsNoTracking().SingleAsync(x => x.PrId == product.PrId && x.StFlag == 0)).StQuantity,
            "detail reload uses the same current stock lookup as the inventory list");
    }
    private static void Assert(bool value, string message)
    { if (!value) throw new InvalidOperationException("FAIL: " + message); Console.WriteLine("PASS " + message); }
}
