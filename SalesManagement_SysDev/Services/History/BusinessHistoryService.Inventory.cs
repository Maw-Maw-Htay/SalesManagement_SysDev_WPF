using System.Globalization;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public sealed record InventoryMovementHistoryRow(long Id, int ProductId, string ProductName, DateTimeOffset RecordedAt,
    string Kind, long? Change, int? After, string DocumentNumber, string Office)
{
    public bool CanOpenDocument { get; init; }
    internal string DocumentModule { get; init; } = "";
    internal int? DocumentId { get; init; }
    public string DateText => RecordedAt.ToOffset(OrderHistoryService.JapanOffset).ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
    public string ChangeText => Change?.ToString("+#,##0;-#,##0;0", CultureInfo.CurrentCulture) ?? "未記録";
    public string AfterText => After is int quantity ? $"{quantity:N0}個" : "未記録";
    public Brush ChangeForeground => Change > 0 ? AppTheme.Success : Change < 0 ? AppTheme.Danger : AppTheme.SecondaryText;
}

public static partial class BusinessHistoryService
{
    // Identical scope to the existing inventory movement history: no inferred branch or actor-office fallback.
    private static IQueryable<InventoryActivity> AuthorizedInventoryQuery(SalesManagementContext db, MEmployee viewer) =>
        db.InventoryActivities.AsNoTracking().Where(x => viewer.Po.PoName == "管理者" || x.TransactionOfficeId == viewer.SoId);

    public static Task<IReadOnlyList<InventoryMovementHistoryRow>> ReadInventoryMovementsAsync(int productId, int? take = 5,
        CancellationToken token = default) => ReadInventoryMovementsCoreAsync(productId, take, null, token);

    internal static async Task<InventoryMovementHistoryRow?> ReadInventoryMovementAsync(int productId, long movementId, CancellationToken token)
        => (await ReadInventoryMovementsCoreAsync(productId, 1, movementId, token)).FirstOrDefault();

    private static async Task<IReadOnlyList<InventoryMovementHistoryRow>> ReadInventoryMovementsCoreAsync(int productId, int? take,
        long? movementId, CancellationToken token)
    {
        if (productId <= 0) throw new ArgumentOutOfRangeException(nameof(productId));
        using var db = new SalesManagementContext();
        var viewer = await AuthorizeAsync(db, "在庫管理", token);
        var query = AuthorizedInventoryQuery(db, viewer).Where(x => x.ProductId == productId
            && (x.Kind == InventoryActivityKind.Adjustment || x.Kind == InventoryActivityKind.Receipt || x.Kind == InventoryActivityKind.OrderConfirmation));
        if (movementId is long id) query = query.Where(x => x.Id == id);
        var records = await query.OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id)
            .Take(take.HasValue ? Math.Max(0, take.Value) : int.MaxValue).ToListAsync(token);
        var isAdmin = viewer.Po.PoName == "管理者";
        // InventoryActivity.OrderId was historically named this way, but stores T_Chumon.ChId.
        var orderIds = records.Where(x => x.Kind == InventoryActivityKind.OrderConfirmation && x.OrderId.HasValue).Select(x => x.OrderId!.Value).Distinct().ToArray();
        var receiptIds = records.Where(x => x.Kind == InventoryActivityKind.Receipt && x.ReceiptId.HasValue).Select(x => x.ReceiptId!.Value).Distinct().ToArray();
        var orders = isAdmin && orderIds.Length > 0
            ? (await db.TChumons.AsNoTracking().Where(x => orderIds.Contains(x.ChId) && x.TChumonDetails.Any(line => line.PrId == productId)).Select(x => x.ChId).ToListAsync(token)).ToHashSet() : [];
        var receipts = receiptIds.Length > 0
            ? (await db.TWarehousings.AsNoTracking().Where(x => receiptIds.Contains(x.WaId) && x.TWarehousingDetails.Any(line => line.PrId == productId)
                && (isAdmin || x.WaFlag == 0 && x.Ha.RegisteredOfficeId == viewer.SoId)).Select(x => x.WaId).ToListAsync(token)).ToHashSet() : [];
        return records.Select(x =>
        {
            var order = x.Kind == InventoryActivityKind.OrderConfirmation && x.OrderId is int orderId && orders.Contains(orderId);
            var receipt = x.Kind == InventoryActivityKind.Receipt && x.ReceiptId is int receiptId && receipts.Contains(receiptId);
            return new InventoryMovementHistoryRow(x.Id, x.ProductId, x.ProductName, x.OccurredAt,
                x.Kind switch { InventoryActivityKind.Adjustment => "在庫調整", InventoryActivityKind.Receipt => "入庫", _ => "注文確定" },
                x.Before is int before && x.After is int after ? (long)after - before : null, x.After,
                order ? $"CH-{x.OrderId:000000}" : receipt ? $"IN-{x.ReceiptId:000000}"
                    : x.Kind == InventoryActivityKind.Adjustment ? "在庫調整" : "未記録・参照不可",
                x.TransactionOfficeId is int office ? $"取引拠点ID: {office}" : "取引拠点未確認")
            { CanOpenDocument = order || receipt, DocumentModule = order ? "注文管理" : receipt ? "入庫管理" : "",
                DocumentId = order ? x.OrderId : receipt ? x.ReceiptId : null };
        }).ToArray();
    }
}
