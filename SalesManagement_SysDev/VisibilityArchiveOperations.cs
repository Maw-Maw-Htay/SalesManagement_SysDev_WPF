using System.Data;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

internal sealed record HideBatchResult(bool Succeeded, int Count, string Message, int? FailedId = null);

internal static class VisibilityArchiveOperations
{
    internal const string Denied = "非表示にする権限がありません。";

    internal static async Task<HideBatchResult> HideAsync(IReadOnlyCollection<int> ids, int employeeId, string? reason,
        Func<SalesManagementContext, int, MEmployee, string, Task<string?>> stage)
    {
        if (ids.Count == 0 || ids.Any(id => id <= 0)) return new(false, 0, "非表示にするデータを選択してください。");
        if (string.IsNullOrWhiteSpace(reason)) return new(false, 0, "非表示理由を入力してください。");
        if (AppSession.Employee?.EmId != employeeId || !AppSession.CanManageOrders) return new(false, 0, Denied);
        var targets = ids.Distinct().Order().ToArray();
        using var db = new SalesManagementContext();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var actor = await HistoryManagementService.GetAuthorizedViewerAsync(db, CancellationToken.None);
            if (actor.EmId != employeeId) return new(false, 0, Denied);
            foreach (var id in targets)
                if (await stage(db, id, actor, reason.Trim()) is { } error) return new(false, 0, error, id);
            if (AppSession.Employee is not { } session || session.EmId != actor.EmId || session.SoId != actor.SoId
                || session.Po.PoName != actor.Po.PoName) return new(false, 0, Denied);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return new(true, targets.Length, $"{targets.Length:N0}件を非表示にしました。");
        }
        catch (UnauthorizedAccessException ex) { return new(false, 0, ex.Message); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return new(false, 0, "非表示にできませんでした。一覧を再読込してください。");
        }
    }
}

public sealed partial class BusinessService
{
    internal static Task<HideBatchResult> HideOrdersAsync(IReadOnlyCollection<int> ids, int employeeId, string reason) =>
        VisibilityArchiveOperations.HideAsync(ids, employeeId, reason, async (db, id, actor, text) =>
        {
            var query = LockOrderForVisibilityChange(db, id);
            if (actor.Po.PoName != "管理者") query = query.Where(order => order.SoId == actor.SoId);
            var order = await query.SingleOrDefaultAsync();
            if (order == null || order.OrFlag != 0) return "対象の受注が表示中でないか、営業所の参照範囲外です。";
            var before = OrderHistoryService.Capture(db, order);
            order.OrFlag = 2;
            order.OrHidden = text;
            OrderHistoryService.Record(db, order, OrderHistoryOperations.Hidden, before,
                $"非表示理由：{text}。在庫数量の変更はありません。");
            return null;
        });

    internal static Task<HideBatchResult> HideChumonsAsync(IReadOnlyCollection<int> ids, int employeeId, string? reason) =>
        VisibilityArchiveOperations.HideAsync(ids, employeeId, reason, async (db, id, actor, text) =>
        {
            var query = db.TChumons.FromSqlInterpolated($"SELECT * FROM dbo.T_Chumon WITH (UPDLOCK, HOLDLOCK) WHERE ChID = {id}");
            if (actor.Po.PoName != "管理者") query = query.Where(order => order.SoId == actor.SoId);
            var order = await query.SingleOrDefaultAsync();
            if (order == null || order.ChFlag != 0) return "対象の注文が表示中でないか、営業所の参照範囲外です。";
            order.ChFlag = 2;
            order.ChHidden = text;
            return null;
        });
}

public static partial class ProductService
{
    internal static Task<HideBatchResult> HideProductsAsync(IReadOnlyCollection<int> ids, int employeeId, string? reason) =>
        VisibilityArchiveOperations.HideAsync(ids, employeeId, reason, async (db, id, actor, text) =>
        {
            if (!CanMaintain(actor.EmId)) return VisibilityArchiveOperations.Denied;
            var product = await db.MProducts.FromSqlInterpolated($"SELECT * FROM dbo.M_Product WITH (UPDLOCK, HOLDLOCK) WHERE PrID = {id}")
                .SingleOrDefaultAsync();
            if (product is not { PrFlag: ActiveFlag }) return "商品が表示中ではありません。";
            if (await db.TOrderDetails.AnyAsync(line => line.PrId == id && (line.OrQuantity != 0 || line.OrTotalPrice != 0m)
                && line.Or.OrFlag == 0 && (line.Or.OrStateFlag ?? 0) == 0))
                return "未確定の受注で使用中の商品は非表示にできません。";
            product.PrFlag = HiddenFlag;
            product.PrHidden = text;
            return null;
        });
}

public static partial class CustomerService
{
    internal static Task<HideBatchResult> HideCustomersAsync(IReadOnlyCollection<int> ids, int employeeId, string? reason) =>
        VisibilityArchiveOperations.HideAsync(ids, employeeId, reason, async (db, id, actor, text) =>
        {
            if (!CanMaintain(actor.EmId)) return VisibilityArchiveOperations.Denied;
            var query = db.MClients.FromSqlInterpolated($"SELECT * FROM dbo.M_Client WITH (UPDLOCK, HOLDLOCK) WHERE ClID = {id}");
            if (actor.Po.PoName != "管理者") query = query.Where(customer => customer.SoId == actor.SoId);
            var customer = await query.SingleOrDefaultAsync();
            if (customer is not { ClFlag: ActiveFlag }) return "顧客が表示中でないか、営業所の参照範囲外です。";
            customer.ClFlag = HiddenFlag;
            customer.ClHidden = text;
            return null;
        });
}
