using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public sealed record BusinessHistoryRow(string Module, int Id, string Number, DateTime? Date, string Target,
    string RelatedNumber, string State, string Management, string Office, string DocumentEmployee = "未記録")
{
    public string DateText => Date?.ToString(Module == "在庫管理" ? "yyyy/MM/dd HH:mm" : "yyyy/MM/dd") ?? "未記録";
}

/// <summary>Current completed business records, kept separate from recorded audit events.</summary>
public static partial class BusinessHistoryService
{
    public static IReadOnlyList<string> GetModules(string role) => role switch
    {
        "管理者" => ["受注管理", "注文管理", "発注管理", "入庫管理", "出庫管理", "入荷管理", "出荷管理", "売上管理", "在庫管理"],
        "営業" => ["受注管理", "注文管理", "入荷管理", "出荷管理", "売上管理"],
        "物流" => ["発注管理", "入庫管理", "出庫管理", "在庫管理"],
        _ => []
    };

    public static async Task<IReadOnlyList<BusinessHistoryRow>> ReadAsync(string module, CancellationToken token = default, int? inventoryProductId = null)
    {
        if (module == "在庫管理" && inventoryProductId is int productId)
        {
            var movements = await ReadInventoryMovementsAsync(productId, null, token);
            return movements.Select(x => new BusinessHistoryRow(module, (int)Math.Min(x.Id, int.MaxValue), $"STK-{x.Id:000000}",
                x.RecordedAt.ToOffset(OrderHistoryService.JapanOffset).DateTime, $"P-{x.ProductId:0000} {x.ProductName}",
                x.DocumentNumber, x.Kind, $"変動 {x.ChangeText} / 変更後 {x.AfterText}", x.Office)).ToArray();
        }
        using var db = new SalesManagementContext();
        var viewer = await AuthorizeAsync(db, module, token);
        var isAdmin = viewer.Po.PoName == "管理者";
        var office = viewer.SoId;
        if (module == "受注管理")
        {
            var records = await db.TOrders.AsNoTracking().Where(x => x.OrStateFlag == 1 && (isAdmin || x.SoId == office && x.OrFlag == 0))
                .Select(x => new { x.OrId, x.OrDate, x.Cl.ClName, x.OrFlag, x.So.SoName, x.Em.EmName }).ToListAsync(token);
            return records.Select(x => new BusinessHistoryRow(module, x.OrId, $"ORD-{x.OrId:000000}", x.OrDate,
                x.ClName, "—", "確定済み", Management(x.OrFlag), x.SoName, x.EmName)).ToArray();
        }
        if (module == "注文管理")
        {
            var records = await db.TChumons.AsNoTracking().Where(x => x.ChStateFlag == 1 && (isAdmin || x.SoId == office && x.ChFlag == 0))
                .Select(x => new { x.ChId, x.ChDate, x.Cl.ClName, x.OrId, x.ChFlag, x.So.SoName,
                    EmployeeName = x.Em == null ? "未記録" : x.Em.EmName }).ToListAsync(token);
            return records.Select(x => new BusinessHistoryRow(module, x.ChId, $"CH-{x.ChId:000000}", x.ChDate,
                x.ClName, $"ORD-{x.OrId:000000}", "確定済み", Management(x.ChFlag), x.SoName, x.EmployeeName)).ToArray();
        }
        if (module == "在庫管理")
        {
            var activities = await AuthorizedInventoryQuery(db, viewer)
                .OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id).ToListAsync(token);
            return activities.Select(x => new BusinessHistoryRow(module, (int)Math.Min(x.Id, int.MaxValue),
                $"STK-{x.Id:000000}", x.OccurredAt.ToOffset(OrderHistoryService.JapanOffset).DateTime, x.ProductName,
                $"{x.Before:N0} → {x.After:N0}", x.Reason,
                x.ApproverId is { } approver ? $"実行者: {x.ActorName} / 承認者ID: {approver}" : $"実行者: {x.ActorName}",
                x.TransactionOfficeId is { } transactionOffice ? $"取引拠点ID: {transactionOffice}" : "取引拠点未確認")).ToArray();
        }

        return await Task.Run<IReadOnlyList<BusinessHistoryRow>>(() => module switch
        {
            "発注管理" => PurchaseOrderService.Load().Orders.Where(x => x.IsFullyReceived).Select(x =>
                new BusinessHistoryRow(module, x.Id, x.Code, x.OrderDate, x.MakerName, "—", x.ProgressLabel, x.ManagementLabel, "未記録", x.EmployeeName)).ToArray(),
            "入庫管理" => WarehousingService.Load().Records.Where(x => x.IsConfirmed).Select(WarehouseRow).ToArray(),
            "出庫管理" => OutboundService.Load().Records.Where(x => x.IsConfirmed).Select(WarehouseRow).ToArray(),
            "入荷管理" => ArrivalService.Load().Arrivals.Where(x => x.IsConfirmed).Select(x =>
                new BusinessHistoryRow(module, x.Id, x.Code, x.ArrivalDate, x.CustomerName, SalesOrderNumber(x.OrderId), x.ArrivalStateLabel, x.ManagementLabel, x.OfficeName, x.EmployeeName)).ToArray(),
            "出荷管理" => ShipmentService.Load().Shipments.Where(x => x.IsConfirmed).Select(x =>
                new BusinessHistoryRow(module, x.Id, x.Code, x.ConfirmedDate, x.CustomerName, SalesOrderNumber(x.OrderId), x.StateLabel, x.ManagementLabel, x.OfficeName, x.EmployeeName)).ToArray(),
            "売上管理" => SalesService.Load().Sales.Select(x =>
                new BusinessHistoryRow(module, x.Id, x.Code, x.SaleDate, x.CustomerName, SalesOrderNumber(x.OrderId), "売上記録", x.ManagementLabel, x.OfficeName, x.EmployeeName)).ToArray(),
            _ => []
        }, token);
    }

    internal static async Task<MEmployee> AuthorizeAsync(SalesManagementContext db, string module, CancellationToken token = default)
    {
        var viewer = await HistoryManagementService.GetAuthorizedViewerAsync(db, token, allowLogistics: true);
        if (!GetModules(viewer.Po.PoName).Contains(module)) throw new UnauthorizedAccessException("この業務履歴を参照する権限がありません。");
        return viewer;
    }

    private static string Management(int flag) => flag switch { 0 => "表示中", 2 => "非表示", _ => "要確認" };

    // The legacy shipment, arrival and sales OrID columns reference T_Order.OrID.
    private static string SalesOrderNumber(int id) => $"ORD-{id:000000}";

    private static BusinessHistoryRow WarehouseRow(WarehouseMovementRecord x) =>
        new(x.Kind == WarehouseMovementKind.Inbound ? "入庫管理" : "出庫管理", x.Id, x.Code, x.MovementDate,
            x.PartnerDisplay, x.ReferenceCode, x.BusinessStatusLabel, x.ManagementLabel,
            string.IsNullOrWhiteSpace(x.OfficeName) ? "未記録" : x.OfficeName, x.EmployeeId.HasValue ? x.EmployeeName : "未記録");

}
