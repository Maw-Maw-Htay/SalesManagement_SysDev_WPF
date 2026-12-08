using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace SalesManagement_SysDev;

public enum InventoryReorderMode { FixedQuantity = 1, Periodic = 2 }
public enum InventoryActivityKind { Adjustment, Hidden, Restored, Receipt, OrderConfirmation }
internal enum StockUpdateDirection { All, Increase, Decrease }
internal sealed record StockUpdateHistoryFilter(string ProductCode, string ProductName, string Actor,
    DateTime? From, DateTime? To, StockUpdateDirection Direction, int Page, int PageSize);

public sealed record InventoryAdjustment(int ProductId, int StockId, int ExpectedQuantity, int Delta, DateTimeOffset? ExpectedUpdate);
public sealed record InventoryReorderPolicy(InventoryReorderMode Mode, int? ReorderPoint, int? OrderQuantity,
    int? IntervalDays, int? TargetQuantity, DateTime? NextOrderDate);
public sealed record InventoryReorderSnapshot(InventoryReorderPolicy? Policy, byte[]? Version, int OutstandingQuantity);
public sealed record InventoryWriteResult(bool Succeeded, string Message);
public sealed record InventoryHistoryEntry(DateTimeOffset OccurredAt, int ProductId, string ProductName,
    InventoryActivityKind Kind, int? Before, int? After, string Reason, int ActorId, string ActorName)
{
    public string DateText => OccurredAt.ToOffset(OrderHistoryService.JapanOffset).ToString("yyyy/MM/dd HH:mm");
    public string ProductCode => $"P-{ProductId:0000}";
    public int? Delta => After - Before;
    public string DeltaText => Delta?.ToString("+#,0;-#,0;0") ?? "未記録";
    public bool IsIncrease => Delta > 0;
    public bool IsDecrease => Delta < 0;
    public string ActionText => Kind switch
    {
        InventoryActivityKind.Hidden => "非表示",
        InventoryActivityKind.Restored => "再表示",
        InventoryActivityKind.Receipt => "入庫確定",
        InventoryActivityKind.OrderConfirmation => "注文確定",
        _ => "在庫更新"
    };
}

public static partial class InventoryService
{
    internal const int HiddenFlag = 2;
    public static IReadOnlyList<string> HideReasons { get; } = ["廃番商品", "取扱終了", "登録ミス", "その他"];
    public static bool CanManage => CanView && AppSession.IsAdmin;
    private const string StorageNotReady = "更新を有効にするには在庫管理用のデータベース更新が必要です。";
    internal const string HistoryStorageNotReady = "在庫更新履歴を表示するには、在庫管理用のデータベース更新が必要です。";

    internal static async Task<bool> HasManagementStorageAsync(SalesManagementContext db, CancellationToken token = default)
    {
        await db.Database.OpenConnectionAsync(token);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = """
                SELECT CASE WHEN OBJECT_ID(N'dbo.T_InventorySetting', N'U') IS NOT NULL
                             AND OBJECT_ID(N'dbo.T_InventoryActivity', N'U') IS NOT NULL THEN 1 ELSE 0 END;
                """;
            return await command.ExecuteScalarAsync(token) is 1;
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    public static async Task<InventoryWriteResult> AdjustAsync(Guid batchId, IReadOnlyList<InventoryAdjustment> input,
        string reason, int approverId, string approverPassword)
    {
        reason = reason.Trim();
        if (batchId == Guid.Empty || input.Count == 0 || input.Any(row => row.ProductId <= 0 || row.StockId <= 0
            || row.ExpectedQuantity < 0 || (long)row.ExpectedQuantity + row.Delta is < 0 or > int.MaxValue)
            || input.Select(row => row.ProductId).Distinct().Count() != input.Count)
            return Failed("対象商品と更新数を確認してください。");
        var changes = input.Where(row => row.Delta != 0).OrderBy(row => row.ProductId).ToArray();
        if (changes.Length == 0 || reason.Length is 0 or > 200)
            return Failed("増減数と変更理由（200文字以内）を入力してください。");
        if (!CanView || AppSession.Employee?.EmId == approverId || approverId <= 0 || string.IsNullOrEmpty(approverPassword))
            return Failed("実行者とは別の有効な管理者の承認が必要です。");

        return await WriteAsync(async (db, actor) =>
        {
            var approver = await db.MEmployees.AsNoTracking()
                .Where(row => row.EmId == approverId && row.EmId != actor.EmployeeId && row.EmFlag == 0
                    && row.Po.PoFlag == 0 && row.Po.PoName == "管理者")
                .Select(row => new { row.EmPasswordHash, row.EmPassword }).SingleOrDefaultAsync();
            if (approver == null || !await Task.Run(() => string.IsNullOrWhiteSpace(approver.EmPasswordHash)
                ? EmployeePasswordHasher.VerifyLegacy(approverPassword, approver.EmPassword)
                : EmployeePasswordHasher.Verify(approverPassword, approver.EmPasswordHash)))
                return Failed("管理者の承認を確認できませんでした。");

            var ids = changes.Select(row => row.ProductId).ToArray();
            var products = await LoadActiveNamesAsync(db, ids);
            if (products.Count != ids.Length || await db.InventorySettings.AnyAsync(row => ids.Contains(row.ProductId)
                && row.VisibilityFlag == HiddenFlag))
                return Failed("表示中の商品だけ更新できます。一覧を再読込してください。");
            if (await db.InventoryActivities.AnyAsync(row => row.BatchId == batchId))
                return Failed("この更新はすでに記録されています。一覧を再読込してください。");

            var lastUpdates = await db.InventoryActivities.Where(row => ids.Contains(row.ProductId)
                && row.Kind == InventoryActivityKind.Adjustment)
                .GroupBy(row => row.ProductId)
                .Select(group => new { ProductId = group.Key, Last = group.Max(row => row.OccurredAt) })
                .ToDictionaryAsync(row => row.ProductId, row => (DateTimeOffset?)row.Last);
            var now = DateTimeOffset.UtcNow;
            foreach (var change in changes)
            {
                var balances = await db.TStocks.FromSqlInterpolated(
                    $"SELECT * FROM dbo.T_Stock WITH (UPDLOCK, HOLDLOCK) WHERE PrID = {change.ProductId}")
                    .Where(row => row.StFlag == 0).ToListAsync();
                if (balances.Count != 1 || balances[0].StId != change.StockId || balances[0].StQuantity != change.ExpectedQuantity
                    || lastUpdates.GetValueOrDefault(change.ProductId) != change.ExpectedUpdate)
                    return Failed($"P-{change.ProductId:0000} の在庫が変更されたか、在庫行を確認できません。一覧を再読込してください。");

                var after = checked(change.ExpectedQuantity + change.Delta);
                balances[0].StQuantity = after;
                Record(db, actor, batchId, change.ProductId, products[change.ProductId], now,
                    InventoryActivityKind.Adjustment, reason, change.ExpectedQuantity, after, approverId);
            }
            return new(true, $"{changes.Length:N0}件の商品の在庫を更新しました。");
        });
    }

    public static async Task<InventoryWriteResult> SetVisibilityAsync(IReadOnlyList<int> productIds, bool hidden,
        string reason, string comment)
    {
        var ids = productIds.Distinct().Order().ToArray();
        comment = comment.Trim();
        if (ids.Length == 0 || ids.Any(id => id <= 0) || comment.Length > 200 || hidden && !HideReasons.Contains(reason))
            return Failed("対象商品と非表示理由を確認してください。");

        return await WriteAsync(async (db, actor) =>
        {
            if (!actor.IsAdministrator) return Failed("在庫の表示状態を変更できるのは管理者です。");
            var products = await LoadActiveNamesAsync(db, ids);
            var settings = await db.InventorySettings.Where(row => ids.Contains(row.ProductId)).ToDictionaryAsync(row => row.ProductId);
            var from = hidden ? 0 : HiddenFlag;
            var to = hidden ? HiddenFlag : 0;
            if (products.Count != ids.Length || ids.Any(id => (settings.GetValueOrDefault(id)?.VisibilityFlag ?? 0) != from))
                return Failed("商品の表示状態が変更されました。一覧を再読込してください。");
            var detail = hidden ? reason : "在庫一覧へ再表示";
            if (comment.Length > 0) detail += $"：{comment}";
            var batchId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            foreach (var id in ids)
            {
                var setting = settings.GetValueOrDefault(id) ?? db.InventorySettings.Add(new() { ProductId = id }).Entity;
                setting.VisibilityFlag = to;
                Record(db, actor, batchId, id, products[id], now,
                    hidden ? InventoryActivityKind.Hidden : InventoryActivityKind.Restored, detail);
            }
            return new(true, $"{ids.Length:N0}件の商品を{(hidden ? "非表示" : "再表示")}にしました。");
        });
    }

    public static async Task<InventoryReorderSnapshot> LoadReorderAsync(int productId)
    {
        using var db = new SalesManagementContext();
        await RequireActorAsync(db);
        if (!await HasManagementStorageAsync(db)) throw new InvalidOperationException(StorageNotReady);
        if (!await db.MProducts.AnyAsync(product => product.PrId == productId && product.PrFlag == ProductService.ActiveFlag))
            throw new InvalidOperationException("対象の商品は表示中ではありません。");
        var row = await db.InventorySettings.AsNoTracking().SingleOrDefaultAsync(setting => setting.ProductId == productId);
        return new(row?.Mode is { } mode
            ? new(mode, row.ReorderPoint, row.OrderQuantity, row.IntervalDays, row.TargetQuantity, row.NextOrderDate) : null,
            row?.Version, await PurchaseOrderService.ReadOutstandingPurchaseQuantityAsync(db, productId));
    }

    public static bool IsValidReorderPolicy(InventoryReorderPolicy policy) => policy.Mode switch
    {
        InventoryReorderMode.FixedQuantity => policy.ReorderPoint is >= 0 && policy.OrderQuantity is > 0
            && policy.IntervalDays == null && policy.TargetQuantity == null && policy.NextOrderDate == null,
        InventoryReorderMode.Periodic => policy.IntervalDays is > 0 && policy.TargetQuantity is > 0
            && policy.NextOrderDate is { } date && date != default && policy.ReorderPoint == null && policy.OrderQuantity == null,
        _ => false
    };

    public static Task<InventoryWriteResult> SaveReorderAsync(int productId, byte[]? expectedVersion, InventoryReorderPolicy policy)
    {
        if (productId <= 0 || !IsValidReorderPolicy(policy))
            return Task.FromResult(Failed("選択した発注方式の入力項目を確認してください。"));

        return WriteAsync(async (db, actor) =>
        {
            if (!actor.IsAdministrator) return Failed("発注方式を設定できるのは管理者です。");
            if (!await db.MProducts.AnyAsync(row => row.PrId == productId && row.PrFlag == ProductService.ActiveFlag))
                return Failed("対象の商品は表示中ではありません。");
            var row = await db.InventorySettings.SingleOrDefaultAsync(setting => setting.ProductId == productId);
            if (row == null ? expectedVersion != null
                : expectedVersion == null || !row.Version.SequenceEqual(expectedVersion) || row.VisibilityFlag == HiddenFlag)
                return Failed("設定または表示状態が変更されました。設定を開き直してください。");
            row ??= db.InventorySettings.Add(new() { ProductId = productId }).Entity;
            row.Mode = policy.Mode;
            row.ReorderPoint = policy.ReorderPoint;
            row.OrderQuantity = policy.OrderQuantity;
            row.IntervalDays = policy.IntervalDays;
            row.TargetQuantity = policy.TargetQuantity;
            row.NextOrderDate = policy.NextOrderDate?.Date;
            return new(true, "発注方式を保存しました。");
        });
    }

    public static Task<InventoryHistoryPage> LoadHistoryAsync(int productId, DateTime? from, DateTime? to,
        int? actorId, int page = 1) => ReadHistoryAsync(productId, "", from, to, actorId, page);

    internal static Task<InventoryHistoryPage> SearchHistoryAsync(string productSearch, DateTime? from, DateTime? to,
        int? actorId, int page = 1) => ReadHistoryAsync(null, productSearch.Trim(), from, to, actorId, page);

    internal static Task<InventoryHistoryPage> ReadStockUpdatesAsync(StockUpdateHistoryFilter filter, CancellationToken token) =>
        ReadHistoryAsync(null, "", filter.From, filter.To, null, filter.Page, filter, token);

    private static async Task<InventoryHistoryPage> ReadHistoryAsync(int? productId, string productSearch, DateTime? from,
        DateTime? to, int? actorId, int page, StockUpdateHistoryFilter? updates = null, CancellationToken token = default)
    {
        if (from?.Date > to?.Date) throw new ArgumentException("開始日は終了日以前を指定してください。");
        using var db = new SalesManagementContext();
        var actor = await RequireActorAsync(db, token);
        if (!await HasManagementStorageAsync(db, token)) throw new InvalidOperationException(HistoryStorageNotReady);
        var source = db.InventoryActivities.AsNoTracking();
        if (!actor.IsAdministrator) source = source.Where(row => row.ActorOfficeId == actor.OfficeId);
        if (productId is int selectedProductId) source = source.Where(row => row.ProductId == selectedProductId);
        IReadOnlyList<InventoryHistoryActor> actors = [];
        if (updates == null)
            actors = await source.Select(row => new { row.ActorId, row.ActorName }).Distinct().OrderBy(row => row.ActorName)
                .Select(row => new InventoryHistoryActor(row.ActorId, row.ActorName)).ToListAsync(token);
        else
        {
            source = source.Where(row => row.Kind == InventoryActivityKind.Adjustment || row.Kind == InventoryActivityKind.Receipt
                || row.Kind == InventoryActivityKind.OrderConfirmation);
            var code = updates.ProductCode.Trim();
            if (code.Length > 0)
            {
                if (code.StartsWith("P-", StringComparison.OrdinalIgnoreCase)) code = code[2..];
                source = int.TryParse(code, out var codeId) && codeId > 0 ? source.Where(row => row.ProductId == codeId) : source.Where(_ => false);
            }
            var name = updates.ProductName.Trim();
            if (name.Length > 0) source = source.Where(row => row.ProductName.Contains(name));
            var operatorName = updates.Actor.Trim();
            if (operatorName.Length > 0) source = source.Where(row => row.ActorName.Contains(operatorName));
            source = updates.Direction switch
            {
                StockUpdateDirection.Increase => source.Where(row => row.After > row.Before),
                StockUpdateDirection.Decrease => source.Where(row => row.After < row.Before),
                _ => source
            };
        }
        if (productSearch.Length > 0)
        {
            var productNumber = productSearch.StartsWith("P-", StringComparison.OrdinalIgnoreCase) ? productSearch[2..] : productSearch;
            var hasProductNumber = int.TryParse(productNumber, out var searchedProductId);
            source = source.Where(row => row.ProductName.Contains(productSearch) || hasProductNumber && row.ProductId == searchedProductId);
        }
        if (from is { } start)
        {
            var bound = new DateTimeOffset(DateTime.SpecifyKind(start.Date, DateTimeKind.Unspecified), OrderHistoryService.JapanOffset);
            source = source.Where(row => row.OccurredAt >= bound);
        }
        if (to is { } end && end.Date < DateTime.MaxValue.Date)
        {
            var bound = new DateTimeOffset(DateTime.SpecifyKind(end.Date.AddDays(1), DateTimeKind.Unspecified), OrderHistoryService.JapanOffset);
            source = source.Where(row => row.OccurredAt < bound);
        }
        if (actorId is int id) source = source.Where(row => row.ActorId == id);
        var pageSize = updates == null ? 50 : updates.PageSize is 10 or 20 or 50 or 100 ? updates.PageSize : 20;
        var count = await source.CountAsync(token);
        page = Math.Clamp(page, 1, Math.Max(1, (count - 1) / pageSize + 1));
        var entries = await source.OrderByDescending(row => row.OccurredAt).ThenByDescending(row => row.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(row => new InventoryHistoryEntry(row.OccurredAt, row.ProductId, row.ProductName,
                row.Kind, row.Before, row.After, row.Reason, row.ActorId, row.ActorName)).ToListAsync(token);
        return new(entries, actors.DistinctBy(row => row.Id).ToArray(), page, count, pageSize);
    }

    private static async Task<WarehouseActor> RequireActorAsync(SalesManagementContext db, CancellationToken token = default)
    {
        EnsureCanView();
        var employeeId = AppSession.Employee!.EmId;
        var actor = await Task.Run(() => WarehouseActorResolver.Resolve(db, employeeId), token);
        token.ThrowIfCancellationRequested();
        return actor ?? throw new UnauthorizedAccessException("在庫管理の権限を確認できません。再ログインしてください。");
    }

    private static async Task<InventoryWriteResult> WriteAsync(
        Func<SalesManagementContext, Writer, Task<InventoryWriteResult>> action)
    {
        try
        {
            using var db = new SalesManagementContext();
            var actor = await RequireActorAsync(db);
            if (!await HasManagementStorageAsync(db)) return Failed(StorageNotReady);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var current = await RequireActorAsync(db);
            if (current != actor) return Failed("ログイン情報が変更されました。再ログインしてください。");
            var name = await db.MEmployees.Where(row => row.EmId == actor.EmployeeId).Select(row => row.EmName).SingleAsync();
            var result = await action(db, new(actor.EmployeeId, actor.OfficeId, name, actor.IsAdministrator));
            if (!result.Succeeded) return result;
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return result;
        }
        catch (UnauthorizedAccessException ex) { return Failed(ex.Message); }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("Inventory write failed: {0}", ex);
            return Failed("変更を保存できませんでした。再読込してからお試しください。");
        }
    }

    private static Task<Dictionary<int, string>> LoadActiveNamesAsync(SalesManagementContext db, int[] ids) =>
        db.MProducts.Where(row => ids.Contains(row.PrId) && row.PrFlag == ProductService.ActiveFlag)
            .ToDictionaryAsync(row => row.PrId, row => row.PrName);

    // Called before the first SaveChanges of an existing confirmation transaction.
    internal static void RecordStockMovement(SalesManagementContext db, int employeeId, IReadOnlyCollection<int> productIds,
        InventoryActivityKind kind, string reference)
    {
        var changes = db.ChangeTracker.Entries<TStock>()
            .Where(entry => productIds.Contains(entry.Entity.PrId) && entry.Entity.StFlag == 0
                && (entry.State == EntityState.Added || entry.Property(row => row.StQuantity).IsModified))
            .Select(entry => new
            {
                entry.Entity.PrId,
                Before = entry.State == EntityState.Added ? 0 : entry.OriginalValues.GetValue<int>(nameof(TStock.StQuantity)),
                After = entry.Entity.StQuantity
            })
            .Where(row => row.Before != row.After).ToArray();
        if (changes.Length == 0) return;

        var transaction = db.Database.CurrentTransaction ?? throw new InvalidOperationException("在庫更新履歴には確定処理のトランザクションが必要です。");
        using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = """
                SELECT CASE WHEN OBJECT_ID(N'dbo.T_InventoryActivity', N'U') IS NOT NULL
                             AND OBJECT_ID(N'dbo.CK_InventoryActivityMovement', N'C') IS NOT NULL THEN 1 ELSE 0 END;
                """;
            if (command.ExecuteScalar() is not 1) return;
        }

        var actor = db.MEmployees.AsNoTracking().Where(row => row.EmId == employeeId)
            .Select(row => new Writer(row.EmId, row.SoId, row.EmName, false)).Single();
        var ids = changes.Select(row => row.PrId).ToArray();
        var names = db.MProducts.AsNoTracking().Where(row => ids.Contains(row.PrId)).ToDictionary(row => row.PrId, row => row.PrName);
        var batch = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        foreach (var change in changes)
            Record(db, actor, batch, change.PrId, names[change.PrId], now, kind, reference, change.Before, change.After);
    }

    private static void Record(SalesManagementContext db, Writer actor, Guid batchId, int productId, string productName,
        DateTimeOffset now, InventoryActivityKind kind, string reason, int? before = null, int? after = null, int? approverId = null)
    {
        db.InventoryActivities.Add(new()
        {
            BatchId = batchId, ProductId = productId, ProductName = productName, OccurredAt = now, Kind = kind,
            Before = before, After = after, Reason = reason, ActorId = actor.EmployeeId,
            ActorOfficeId = actor.OfficeId, ActorName = actor.Name, ApproverId = approverId
        });
    }

    private static InventoryWriteResult Failed(string message) => new(false, message);
    private sealed record Writer(int EmployeeId, int OfficeId, string Name, bool IsAdministrator);
}

public sealed record InventoryHistoryActor(int Id, string Name);
public sealed record InventoryHistoryPage(IReadOnlyList<InventoryHistoryEntry> Entries,
    IReadOnlyList<InventoryHistoryActor> Actors, int Page, int Count, int PageSize);

