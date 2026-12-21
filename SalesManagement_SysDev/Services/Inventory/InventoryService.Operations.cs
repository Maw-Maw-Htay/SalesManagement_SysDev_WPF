using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public sealed record InventoryReorderPolicy(InventoryReorderMode Mode, int? ReorderPoint, int? OrderQuantity,
    int? IntervalDays, int? TargetQuantity, DateTime? NextOrderDate);
public sealed record InventoryReorderSnapshot(InventoryReorderPolicy? Policy, byte[]? Version, int OutstandingQuantity);

public static partial class InventoryService
{
    private const int ActiveStockFlag = 0;
    private const int HiddenStockFlag = 2;

    internal static void RecordStockMovement(SalesManagementContext db, int actorId, int transactionOfficeId,
        IReadOnlyDictionary<int, (int Before, int After)> movements, InventoryActivityKind kind, int referenceId)
    {
        var employee = db.MEmployees.AsNoTracking().Where(x => x.EmId == actorId).Select(x => new { x.EmName, x.SoId }).Single();
        var products = db.MProducts.AsNoTracking().Where(x => movements.Keys.Contains(x.PrId))
            .Select(x => new { x.PrId, x.PrName }).ToDictionary(x => x.PrId);
        if (products.Count != movements.Count) throw new InvalidOperationException("履歴対象の商品を確認できません。");
        var batch = Guid.NewGuid();
        var occurred = DateTimeOffset.UtcNow;
        foreach (var (productId, movement) in movements)
            db.InventoryActivities.Add(new InventoryActivity
            {
                BatchId = batch, ProductId = productId, ProductName = products[productId].PrName,
                OccurredAt = occurred, Kind = kind, Before = movement.Before, After = movement.After,
                Reason = "", ActorId = actorId, ActorOfficeId = employee.SoId,
                TransactionOfficeId = transactionOfficeId, ActorName = employee.EmName,
                OrderId = kind == InventoryActivityKind.OrderConfirmation ? referenceId : null,
                ReceiptId = kind == InventoryActivityKind.Receipt ? referenceId : null
            });
    }

    public static bool CanRestore => CanView && AppSession.IsAdmin;

    public static async Task<InventoryReorderSnapshot> LoadReorderAsync(int productId)
    {
        if (!CanView || AppSession.Employee is not { } session)
            throw new UnauthorizedAccessException("発注方式を表示する権限がありません。");
        using var db = new SalesManagementContext();
        if (WarehouseActorResolver.Resolve(db, session.EmId) is null)
            throw new UnauthorizedAccessException("在庫管理の権限を確認できません。再ログインしてください。");
        if (!await db.MProducts.AnyAsync(row => row.PrId == productId && row.PrFlag == ProductService.ActiveFlag))
            throw new InvalidOperationException("対象の商品は表示中ではありません。");
        var setting = await db.InventorySettings.AsNoTracking().SingleOrDefaultAsync(row => row.ProductId == productId);
        var outstanding = await PurchaseOrderService.ReadOutstandingPurchaseQuantitiesAsync(db, [productId]);
        return new(setting?.Mode is { } mode
            ? new InventoryReorderPolicy(mode, setting.ReorderPoint, setting.OrderQuantity, setting.IntervalDays,
                setting.TargetQuantity, setting.NextOrderDate)
            : null, setting?.Version, outstanding.GetValueOrDefault(productId));
    }

    public static bool IsValidReorderPolicy(InventoryReorderPolicy policy) => policy.Mode switch
    {
        InventoryReorderMode.FixedQuantity => policy.ReorderPoint is >= 0 && policy.OrderQuantity is > 0
            && policy.IntervalDays == null && policy.TargetQuantity == null && policy.NextOrderDate == null,
        InventoryReorderMode.Periodic => policy.IntervalDays is > 0 && policy.TargetQuantity is > 0
            && policy.NextOrderDate is { } date && date != default && policy.ReorderPoint == null && policy.OrderQuantity == null,
        _ => false
    };

    public static async Task<(bool Succeeded, string Message)> SaveReorderAsync(int productId, byte[]? expectedVersion,
        InventoryReorderPolicy policy)
    {
        if (!CanManage) return (false, "発注方式を設定できるのは管理者です。");
        if (productId <= 0 || !IsValidReorderPolicy(policy))
            return (false, "発注方式と数量、日付を確認してください。");
        try
        {
            using var db = new SalesManagementContext();
            if (AppSession.Employee is not { } session
                || WarehouseActorResolver.Resolve(db, session.EmId) is not { IsAdministrator: true })
                return (false, "発注方式を設定できるのは有効な管理者です。");
            await using var transaction = await OperationAuditService.BeginAsync(db, IsolationLevel.Serializable, "inventory", "update_reorder");
            var productExists = await db.MProducts.AnyAsync(row => row.PrId == productId && row.PrFlag == ProductService.ActiveFlag);
            if (!productExists) return (false, "対象の商品は表示中ではありません。");
            var setting = await db.InventorySettings.SingleOrDefaultAsync(row => row.ProductId == productId);
            if (setting == null ? expectedVersion != null
                : expectedVersion == null || !setting.Version.SequenceEqual(expectedVersion))
                return (false, "発注方式が変更されました。設定を開き直してください。");
            setting ??= db.InventorySettings.Add(new InventorySetting { ProductId = productId }).Entity;
            setting.Mode = policy.Mode;
            setting.ReorderPoint = policy.ReorderPoint;
            setting.OrderQuantity = policy.OrderQuantity;
            setting.IntervalDays = policy.IntervalDays;
            setting.TargetQuantity = policy.TargetQuantity;
            setting.NextOrderDate = policy.NextOrderDate?.Date;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return (true, "発注方式を保存しました。");
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("発注方式の保存に失敗しました: {0}", error);
            return (false, "発注方式を保存できませんでした。DBの準備状態と接続を確認してください。");
        }
    }

    public sealed record HiddenStock(int Id, int ProductId, string ProductName, int Quantity)
    {
        public string Label => $"P-{ProductId:0000}  {ProductName}  在庫 {Quantity:N0}";
    }

    public static IReadOnlyList<HiddenStock> LoadHiddenStocks()
    {
        using var db = new SalesManagementContext();
        EnsureCanRestore(db);
        return db.TStocks.AsNoTracking().Where(x => x.StFlag == HiddenStockFlag)
            .OrderBy(x => x.PrId).ThenBy(x => x.StId)
            .Select(x => new HiddenStock(x.StId, x.PrId, x.Pr.PrName, x.StQuantity)).ToList();
    }

    public static (bool Succeeded, string Message) Restore(HiddenStock expected)
    {
        if (!CanRestore) return (false, "在庫の復元は管理者のみ実行できます。");
        try
        {
            using var db = new SalesManagementContext();
            using var transaction = OperationAuditService.Begin(db, IsolationLevel.Serializable, "inventory", "restore");
            EnsureCanRestore(db);

            var rows = db.TStocks.FromSqlInterpolated(
                $"SELECT * FROM dbo.T_Stock WITH (UPDLOCK, HOLDLOCK) WHERE PrID = {expected.ProductId}").ToList();
            var stock = rows.SingleOrDefault(x => x.StId == expected.Id && x.StFlag == HiddenStockFlag);
            if (stock == null || stock.StQuantity != expected.Quantity)
                return (false, "在庫の状態が変わりました。非表示在庫を開き直してください。");
            if (stock.StQuantity < 0 || rows.Any(x => x.StFlag == ActiveStockFlag)
                || !db.MProducts.Any(x => x.PrId == stock.PrId && x.PrFlag == ProductService.ActiveFlag))
                return (false, "有効な在庫の重複、商品状態、または在庫数量を確認してください。");

            stock.StFlag = ActiveStockFlag;
            db.SaveChanges();
            transaction.Commit();
            return (true, "在庫を表示に戻しました。");
        }
        catch (UnauthorizedAccessException error)
        {
            return (false, error.Message);
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("在庫の復元に失敗しました: {0}", error);
            return (false, "在庫を復元できませんでした。");
        }
    }

    private static void EnsureCanRestore(SalesManagementContext db)
    {
        if (!CanRestore || AppSession.Employee is not { } session
            || WarehouseActorResolver.Resolve(db, session.EmId) is not { IsAdministrator: true })
            throw new UnauthorizedAccessException("在庫の復元は管理者のみ実行できます。");
    }

    public static bool CanMaintain(InventoryRowData row) =>
        CanView && row.StockId.HasValue && row.Quantity is >= 0;

    public const int MaximumAdjustmentReasonLength = 200;

    public static (bool Succeeded, string Message) UpdateQuantity(InventoryRowData expected, int quantity,
        string? reason, int approverId, string approverPassword)
    {
        if (quantity < 0) return (false, "在庫数は0以上の整数で入力してください。");
        if (string.IsNullOrWhiteSpace(reason)) return (false, "在庫調整理由を入力してください。");
        var trimmed = reason.Trim();
        if (trimmed.Length > MaximumAdjustmentReasonLength)
            return (false, $"在庫調整理由は{MaximumAdjustmentReasonLength}文字以内で入力してください。");
        if (expected.Quantity is not long before || before == quantity)
            return (false, "変更前後で異なる在庫数を入力してください。");
        if (approverId <= 0 || approverId == AppSession.Employee?.EmId || string.IsNullOrEmpty(approverPassword))
            return (false, "実行者とは別の管理者による承認が必要です。");
        return SaveAdjustment(expected, quantity, trimmed, approverId, approverPassword);
    }

    public const int MaximumHideReasonLength = 500;

    public static (bool Succeeded, string Message) Hide(InventoryRowData expected, string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return (false, "在庫の非表示理由を入力してください。");
        var trimmed = reason.Trim();
        return trimmed.Length > MaximumHideReasonLength
            ? (false, $"非表示理由は{MaximumHideReasonLength}文字以内で入力してください。")
            : SaveStock(expected, trimmed);
    }

    private static (bool Succeeded, string Message) SaveStock(InventoryRowData expected, string hideReason)
    {
        if (!CanMaintain(expected) || AppSession.Employee is not { } session)
            return (false, "変更できる在庫を選択してください。");

        try
        {
            using var db = new SalesManagementContext();
            using var transaction = OperationAuditService.Begin(db, IsolationLevel.Serializable, "inventory", "hide", hideReason);
            if (WarehouseActorResolver.Resolve(db, session.EmId) is null)
                return (false, "在庫を変更する権限がありません。");

            var active = db.TStocks.FromSqlInterpolated(
                    $"SELECT * FROM dbo.T_Stock WITH (UPDLOCK, HOLDLOCK) WHERE PrID = {expected.ProductId}")
                .Where(x => x.StFlag == ActiveStockFlag && x.Pr.PrFlag == ProductService.ActiveFlag)
                .Take(2).ToList();
            if (active.Count != 1 || active[0].StId != expected.StockId || active[0].StQuantity != expected.Quantity)
                return (false, "在庫が変更されました。一覧を再読込してからお試しください。");

            var stock = active[0];
            try
            {
                db.Database.ExecuteSqlInterpolated($"""
                    INSERT dbo.T_StockHideHistory (StID, PrID, EmID, Reason)
                    VALUES ({stock.StId}, {stock.PrId}, {session.EmId}, {hideReason})
                    """);
            }
            catch (SqlException error) when (error.Number is 208 or 229)
            {
                System.Diagnostics.Trace.TraceError("在庫の非表示履歴を保存できませんでした: {0}", error);
                return (false, "在庫の非表示履歴を保存できません。DB管理者に履歴テーブルの準備と書き込み権限の確認を依頼してください。");
            }
            stock.StFlag = HiddenStockFlag;

            db.SaveChanges();
            transaction.Commit();
            return (true, "在庫を非表示にしました。");
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("在庫の変更に失敗しました: {0}", error);
            return (false, "在庫を変更できませんでした。一覧を再読込してからお試しください。");
        }
    }

    private static (bool Succeeded, string Message) SaveAdjustment(InventoryRowData expected, int quantity,
        string reason, int approverId, string approverPassword)
    {
        if (!CanMaintain(expected) || AppSession.Employee is not { } session)
            return (false, "変更できる在庫を選択してください。");
        try
        {
            using var db = new SalesManagementContext();
            using var transaction = OperationAuditService.Begin(db, IsolationLevel.Serializable, "inventory", "adjust_stock", reason);
            var actor = WarehouseActorResolver.Resolve(db, session.EmId);
            if (actor is null) return (false, "在庫を変更する権限がありません。");
            var approver = db.MEmployees.AsNoTracking()
                .Where(row => row.EmId == approverId && row.EmId != actor.EmployeeId && row.EmFlag == 0
                    && row.Po.PoFlag == 0 && row.Po.PoName == "管理者")
                .Select(row => new { row.EmPasswordHash, row.EmPassword }).SingleOrDefault();
            if (approver == null || !(string.IsNullOrWhiteSpace(approver.EmPasswordHash)
                ? EmployeePasswordHasher.VerifyLegacy(approverPassword, approver.EmPassword)
                : EmployeePasswordHasher.Verify(approverPassword, approver.EmPasswordHash)))
                return (false, "管理者の承認を確認できませんでした。");

            var active = db.TStocks.FromSqlInterpolated(
                    $"SELECT * FROM dbo.T_Stock WITH (UPDLOCK, HOLDLOCK) WHERE PrID = {expected.ProductId}")
                .Where(x => x.StFlag == ActiveStockFlag && x.Pr.PrFlag == ProductService.ActiveFlag)
                .Take(2).ToList();
            if (active.Count != 1 || active[0].StId != expected.StockId || active[0].StQuantity != expected.Quantity)
                return (false, "在庫が変更されました。一覧を再読込してからお試しください。");

            var stock = active[0];
            var productName = db.MProducts.AsNoTracking().Where(x => x.PrId == stock.PrId)
                .Select(x => x.PrName).Single();
            var employee = db.MEmployees.AsNoTracking().Single(x => x.EmId == actor.EmployeeId);
            var before = stock.StQuantity;
            stock.StQuantity = quantity;
            db.InventoryActivities.Add(new InventoryActivity
            {
                BatchId = Guid.NewGuid(), ProductId = stock.PrId, ProductName = productName,
                OccurredAt = DateTimeOffset.UtcNow, Kind = InventoryActivityKind.Adjustment,
                Before = before, After = quantity, Reason = reason, ActorId = actor.EmployeeId,
                ActorOfficeId = actor.OfficeId, TransactionOfficeId = actor.OfficeId, ActorName = employee.EmName, ApproverId = approverId
            });
            db.SaveChanges();
            transaction.Commit();
            return (true, "在庫数を更新し、在庫調整履歴を記録しました。");
        }
        catch (Exception error) when (error is SqlException { Number: 208 or 229 }
            || error.InnerException is SqlException { Number: 208 or 229 })
        {
            System.Diagnostics.Trace.TraceError("在庫調整履歴を保存できませんでした: {0}", error);
            return (false, "在庫調整履歴を保存できません。DB管理者に PrepareStockMovementHistory.sql の実行と権限の確認を依頼してください。");
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("在庫調整に失敗しました: {0}", error);
            return (false, "在庫調整を完了できませんでした。一覧を再読込してからお試しください。");
        }
    }
}
