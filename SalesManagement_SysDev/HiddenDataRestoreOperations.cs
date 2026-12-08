using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

// Each module stages its own changes. HiddenDataService takes the transaction through SaveChanges and commit.
internal static class HiddenRestore
{
    internal const string Changed = "表示状態が変更されたか、対象データが見つかりません。一覧を更新します。";
    internal const string Denied = "復元する権限がありません。";

    internal static bool Matches(HiddenDataRow expected, int flag, string? reason, int? state = null) =>
        expected.Flag == flag && expected.StoredReason == reason && expected.State == state;
}

public sealed partial class BusinessService
{
    internal static async Task<string?> StageOrderRestoreAsync(SalesManagementContext db, HiddenDataRow expected,
        MEmployee actor, string reason, CancellationToken token)
    {
        if (!AppSession.IsAdmin || AppSession.Employee?.EmId != actor.EmId || actor.Po.PoName != "管理者") return HiddenRestore.Denied;
        var order = await LockOrderForVisibilityChange(db, expected.Id).SingleOrDefaultAsync(token);
        if (order == null || order.OrFlag != 2 || order.SoId != expected.OfficeId
            || !HiddenRestore.Matches(expected, order.OrFlag, order.OrHidden, order.OrStateFlag)) return HiddenRestore.Changed;
        var before = expected.CanRecordRestore ? OrderHistoryService.Capture(db, order) : null;
        order.OrFlag = 0;
        if (before != null)
        {
            var detail = reason.Length == 0 ? "表示復帰。" : $"表示復帰理由：{reason}";
            OrderHistoryService.Record(db, order, OrderHistoryOperations.Restored, before, detail);
        }
        return null;
    }

    internal static async Task<string?> StageChumonRestoreAsync(SalesManagementContext db, HiddenDataRow expected, CancellationToken token)
    {
        if (!AppSession.IsAdmin) return HiddenRestore.Denied;
        var order = await db.TChumons.FromSqlInterpolated($"SELECT * FROM dbo.T_Chumon WITH (UPDLOCK, HOLDLOCK) WHERE ChID = {expected.Id}")
            .SingleOrDefaultAsync(token);
        if (order == null || order.ChFlag != 2 || order.OrId != expected.RelatedId
            || !HiddenRestore.Matches(expected, order.ChFlag, order.ChHidden, order.ChStateFlag)) return HiddenRestore.Changed;
        order.ChFlag = 0;
        return null;
    }
}

public static partial class InventoryService
{
    internal static async Task<string?> StageHiddenRestoreAsync(SalesManagementContext db, HiddenDataRow expected, MEmployee actor,
        string reason, DateTimeOffset time, Guid batch, CancellationToken token)
    {
        if (!AppSession.IsAdmin || actor.Po.PoName != "管理者" || AppSession.Employee?.EmId != actor.EmId) return HiddenRestore.Denied;
        var product = await db.MProducts.SingleOrDefaultAsync(row => row.PrId == expected.Id, token);
        if (product == null || product.PrFlag != ProductService.ActiveFlag) return "商品マスタで表示中の商品だけ再表示できます。";
        var setting = await db.InventorySettings.SingleOrDefaultAsync(row => row.ProductId == expected.Id, token);
        if (setting is not { VisibilityFlag: HiddenFlag } || expected.RowVersion == null || !setting.Version.SequenceEqual(expected.RowVersion))
            return HiddenRestore.Changed;
        setting.VisibilityFlag = 0;
        if (expected.CanRecordRestore)
            Record(db, new Writer(actor.EmId, actor.SoId, actor.EmName, true), batch, product.PrId, product.PrName, time,
                InventoryActivityKind.Restored, reason);
        return null;
    }
}

public static partial class CustomerService
{
    internal static async Task<string?> StageHiddenRestoreAsync(SalesManagementContext db, HiddenDataRow expected, MEmployee actor, CancellationToken token)
    {
        if (!CanMaintain(actor.EmId)) return HiddenRestore.Denied;
        var query = db.MClients.FromSqlInterpolated($"SELECT * FROM dbo.M_Client WITH (UPDLOCK, HOLDLOCK) WHERE ClID = {expected.Id}");
        if (actor.Po.PoName != "管理者") query = query.Where(row => row.SoId == actor.SoId);
        var customer = await query.SingleOrDefaultAsync(token);
        if (customer == null || customer.SoId != expected.OfficeId || !IsRestorable(customer.ClFlag, customer.ClHidden)
            || !HiddenRestore.Matches(expected, customer.ClFlag, customer.ClHidden)) return HiddenRestore.Changed;
        customer.ClFlag = ActiveFlag;
        return null;
    }
}

public static partial class ProductService
{
    internal static async Task<string?> StageHiddenRestoreAsync(SalesManagementContext db, HiddenDataRow expected, MEmployee actor, CancellationToken token)
    {
        if (!CanMaintain(actor.EmId)) return HiddenRestore.Denied;
        var product = await db.MProducts.FromSqlInterpolated($"SELECT * FROM dbo.M_Product WITH (UPDLOCK, HOLDLOCK) WHERE PrID = {expected.Id}")
            .SingleOrDefaultAsync(token);
        if (product == null || !IsRestorable(product.PrFlag, product.PrHidden) || product.PrJcode != expected.VersionText
            || !HiddenRestore.Matches(expected, product.PrFlag, product.PrHidden)) return HiddenRestore.Changed;
        var jan = NormalizeJan(product.PrJcode);
        if (jan != null && (db.MProducts.Local.Any(row => row.PrId != product.PrId && row.PrFlag == ActiveFlag && NormalizeJan(row.PrJcode) == jan)
            || await db.MProducts.AnyAsync(row => row.PrId != product.PrId && row.PrFlag == ActiveFlag && row.PrJcode == jan, token)))
            return "同じJANコードの商品が表示中のため、再表示できません。";
        product.PrFlag = ActiveFlag;
        return null;
    }
}

public static partial class EmployeeService
{
    internal static async Task<string?> StageHiddenRestoreAsync(SalesManagementContext db, HiddenDataRow expected, CancellationToken token)
    {
        if (!CanManage) return HiddenRestore.Denied;
        var employee = await db.MEmployees.FromSqlInterpolated($"SELECT * FROM dbo.M_Employee WITH (UPDLOCK, HOLDLOCK) WHERE EmID = {expected.Id}")
            .Include(row => row.So).Include(row => row.Po).SingleOrDefaultAsync(token);
        if (employee == null || employee.EmFlag != HiddenFlag || employee.PoId != expected.RelatedId || employee.SoId != expected.OfficeId
            || string.IsNullOrWhiteSpace(employee.EmHidden) || !HiddenRestore.Matches(expected, employee.EmFlag, employee.EmHidden))
            return HiddenRestore.Changed;
        if (employee.So.SoFlag != 0 || employee.Po.PoFlag != 0 || !ApprovedRoleNames.Contains(employee.Po.PoName))
            return "有効な営業所と権限が登録されている社員だけ再表示できます。";
        employee.EmFlag = ActiveFlag;
        return null;
    }
}

public static partial class SalesService
{
    internal static async Task<string?> StageHiddenRestoreAsync(SalesManagementContext db, HiddenDataRow expected, CancellationToken token)
    {
        if (!CanHide) return HiddenRestore.Denied;
        var sale = await db.TSales.FromSqlInterpolated($"SELECT * FROM dbo.T_Sale WITH (UPDLOCK, HOLDLOCK) WHERE SaID = {expected.Id}")
            .SingleOrDefaultAsync(token);
        if (sale == null || sale.SaFlag != HiddenFlag || !HiddenRestore.Matches(expected, sale.SaFlag, sale.SaHidden)) return HiddenRestore.Changed;
        sale.SaFlag = ActiveFlag;
        return null;
    }
}

public static partial class PurchaseOrderService
{
    internal static async Task<string?> StageHiddenRestoreAsync(SalesManagementContext db, HiddenDataRow expected, CancellationToken token)
    {
        if (!CanHide) return HiddenRestore.Denied;
        var purchase = await db.THattyus.FromSqlInterpolated($"SELECT * FROM dbo.T_Hattyu WITH (UPDLOCK, HOLDLOCK) WHERE HaID = {expected.Id}")
            .SingleOrDefaultAsync(token);
        if (purchase == null || purchase.HaFlag != HiddenFlag || purchase.MaId != expected.RelatedId
            || !HiddenRestore.Matches(expected, purchase.HaFlag, purchase.HaHidden, purchase.WaWarehouseFlag)) return HiddenRestore.Changed;
        purchase.HaFlag = ActiveFlag;
        return null;
    }
}

public static partial class WarehousingService
{
    internal static async Task<string?> StageHiddenRestoreAsync(SalesManagementContext db, HiddenDataRow expected, CancellationToken token)
    {
        if (!CanRestore) return HiddenRestore.Denied;
        var receipt = await db.TWarehousings.FromSqlInterpolated($"SELECT * FROM dbo.T_Warehousing WITH (UPDLOCK, HOLDLOCK) WHERE WaID = {expected.Id}")
            .SingleOrDefaultAsync(token);
        if (receipt == null || receipt.WaFlag != HiddenFlag || receipt.WaShelfFlag != ConfirmedState || receipt.HaId != expected.RelatedId
            || string.IsNullOrWhiteSpace(receipt.WaHidden) || !HiddenRestore.Matches(expected, receipt.WaFlag, receipt.WaHidden, receipt.WaShelfFlag))
            return HiddenRestore.Changed;
        receipt.WaFlag = ActiveFlag;
        return null;
    }
}

public static partial class OutboundService
{
    internal static async Task<string?> StageHiddenRestoreAsync(SalesManagementContext db, HiddenDataRow expected, CancellationToken token)
    {
        if (!CanHide) return HiddenRestore.Denied;
        var outbound = await db.TSyukkos.FromSqlInterpolated($"SELECT * FROM dbo.T_Syukko WITH (UPDLOCK, HOLDLOCK) WHERE SyID = {expected.Id}")
            .SingleOrDefaultAsync(token);
        if (outbound == null || outbound.SyFlag != HiddenFlag || outbound.SyStateFlag != ConfirmedState
            || !HiddenRestore.Matches(expected, outbound.SyFlag, outbound.SyHidden, outbound.SyStateFlag)) return HiddenRestore.Changed;
        outbound.SyFlag = ActiveFlag;
        return null;
    }
}

public static partial class ArrivalService
{
    internal static async Task<string?> StageHiddenRestoreAsync(SalesManagementContext db, HiddenDataRow expected, CancellationToken token)
    {
        if (!CanHide) return HiddenRestore.Denied;
        var arrival = await db.TArrivals.FromSqlInterpolated($"SELECT * FROM dbo.T_Arrival WITH (UPDLOCK, HOLDLOCK) WHERE ArID = {expected.Id}")
            .SingleOrDefaultAsync(token);
        if (arrival == null || arrival.ArFlag != HiddenFlag || arrival.ArStateFlag != ConfirmedState
            || !HiddenRestore.Matches(expected, arrival.ArFlag, arrival.ArHidden, arrival.ArStateFlag)) return HiddenRestore.Changed;
        arrival.ArFlag = ActiveFlag;
        return null;
    }
}

public static partial class ShipmentService
{
    internal static async Task<string?> StageHiddenRestoreAsync(SalesManagementContext db, HiddenDataRow expected, CancellationToken token)
    {
        if (!CanHide) return HiddenRestore.Denied;
        var shipment = await db.TShipments.FromSqlInterpolated($"SELECT * FROM dbo.T_Shipment WITH (UPDLOCK, HOLDLOCK) WHERE ShID = {expected.Id}")
            .SingleOrDefaultAsync(token);
        if (shipment == null || shipment.ShFlag != HiddenFlag || shipment.ShStateFlag != ConfirmedState
            || !HiddenRestore.Matches(expected, shipment.ShFlag, shipment.ShHidden, shipment.ShStateFlag)) return HiddenRestore.Changed;
        shipment.ShFlag = ActiveFlag;
        return null;
    }
}
