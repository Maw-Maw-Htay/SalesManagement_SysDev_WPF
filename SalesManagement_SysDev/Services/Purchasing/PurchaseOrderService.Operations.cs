using System.Data;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public static partial class PurchaseOrderService
{
    public static PurchaseOperationResult UpdatePending(int actorId, int orderId, int makerId, DateTime? orderDate,
        IReadOnlyList<PurchaseLineInput> lines, DateTime? requestedReceiptDate = null)
    {
        if (!CanView || AppSession.Employee?.EmId != actorId)
            return Denied("発注を編集する権限がありません。");
        if (ValidateRegistration(makerId, orderDate, lines) is { } validation) return Denied(validation);

        try
        {
            using var db = new SalesManagementContext();
            using var transaction = OperationAuditService.Begin(db, IsolationLevel.Serializable, "purchasing", "update");
            var actor = ResolveActor(db, actorId);
            EnsureCanView(actor);
            var order = db.THattyus.FromSqlInterpolated(
                $"SELECT * FROM dbo.T_Hattyu WITH (UPDLOCK, HOLDLOCK) WHERE HaID = {orderId}")
                .Include(x => x.THattyuDetails).SingleOrDefault();
            if (order == null || order.HaFlag != ActiveFlag || order.WaWarehouseFlag != 0
                || (!actor!.IsAdministrator && order.RegisteredOfficeId != actor.OfficeId)
                || db.TWarehousings.Any(x => x.HaId == orderId))
                return Denied("表示中で未確定の発注だけ編集できます。");

            var maker = db.MMakers.FirstOrDefault(x => x.MaId == makerId && x.MaFlag == ActiveFlag);
            if (maker == null) return Denied("選択した仕入先は存在しないか、現在利用できません。");
            var productIds = lines.Select(x => x.ProductId).Distinct().ToArray();
            var eligible = db.MProducts.AsNoTracking().Where(x => productIds.Contains(x.PrId)
                && x.PrFlag == ActiveFlag && x.MaId == makerId && x.Ma.MaFlag == ActiveFlag)
                .Select(x => x.PrId).ToHashSet();
            if (eligible.Count != productIds.Length)
                return Denied("選択した商品と仕入先の組み合わせが無効です。");
            if (requestedReceiptDate.HasValue && !HasRequestedReceiptDateColumn(db))
                return Denied("入庫希望日を保存するにはデータベースの更新が必要です。");

            order.MaId = makerId;
            order.HaDate = orderDate!.Value.Date;
            db.THattyuDetails.RemoveRange(order.THattyuDetails);
            order.THattyuDetails = lines.Select(x => new THattyuDetail
                { PrId = x.ProductId, HaQuantity = x.Quantity }).ToList();
            var hasReceiptDate = HasRequestedReceiptDateColumn(db);
            if (hasReceiptDate)
                transaction.RecordRequestedReceiptDate(order, ReadRequestedReceiptDate(db, orderId), requestedReceiptDate);
            db.SaveChanges();
            if (hasReceiptDate)
            {
                db.Database.ExecuteSqlInterpolated($"UPDATE dbo.T_Hattyu SET HaRequestedReceiptDate = {requestedReceiptDate} WHERE HaID = {orderId};");
            }
            transaction.Commit();
            return new(true, orderId, $"発注 {FormatCode(orderId)} の内容を更新しました。");
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("発注の更新に失敗しました: {0}", error);
            return Denied("発注を更新できませんでした。入力とデータベースの状態を確認してください。");
        }
    }

    public static bool CanAssignOffice => CanView && AppSession.IsAdmin;
    public static bool CanRestore => CanViewHidden;

    public sealed record OfficeOption(int Id, string Name);

    public static IReadOnlyList<OfficeOption> LoadAssignableOffices(int actorId)
    {
        if (!CanAssignOffice || AppSession.Employee?.EmId != actorId)
            throw new UnauthorizedAccessException("営業所の割り当ては管理者のみ実行できます。");
        using var db = new SalesManagementContext();
        if (ResolveActor(db, actorId) is not { IsAdministrator: true })
            throw new UnauthorizedAccessException("営業所の割り当ては管理者のみ実行できます。");
        return db.MSalesOffices.AsNoTracking().Where(x => x.SoFlag == 0)
            .OrderBy(x => x.SoId).Select(x => new OfficeOption(x.SoId, x.SoName)).ToList();
    }

    public static PurchaseOperationResult AssignOffice(int actorId, int orderId, int officeId)
    {
        if (!CanAssignOffice || AppSession.Employee?.EmId != actorId)
            return Denied("営業所の割り当ては管理者のみ実行できます。");
        try
        {
            using var db = new SalesManagementContext();
            using var transaction = OperationAuditService.Begin(db, IsolationLevel.Serializable, "purchasing", "assign_office");
            if (ResolveActor(db, actorId) is not { IsAdministrator: true })
                return Denied("営業所の割り当ては管理者のみ実行できます。");
            var order = db.THattyus.FromSqlInterpolated(
                $"SELECT * FROM dbo.T_Hattyu WITH (UPDLOCK, HOLDLOCK) WHERE HaID = {orderId}").SingleOrDefault();
            if (order == null || order.RegisteredOfficeId.HasValue)
                return Denied("営業所が未設定の発注を選択してください。");
            if (!db.MSalesOffices.Any(x => x.SoId == officeId && x.SoFlag == 0))
                return Denied("有効な営業所を選択してください。");
            order.RegisteredOfficeId = officeId;
            db.SaveChanges();
            transaction.Commit();
            return new(true, orderId, "発注と関連入庫の営業所を設定しました。");
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("発注の営業所設定に失敗しました: {0}", error);
            return Denied("営業所を設定できませんでした。一覧を再読込してください。");
        }
    }

    public static PurchaseOperationResult Confirm(int orderId, int actorId)
    {
        using var db = new SalesManagementContext();
        return ConfirmInContext(db, orderId, actorId);
    }

    internal static PurchaseOperationResult ConfirmInContext(SalesManagementContext db, int orderId, int actorId)
    {
        if (!CanView || AppSession.Employee?.EmId != actorId)
            return Denied("発注を確定する権限がありません。");
        try
        {
            using var transaction = OperationAuditService.Begin(db, IsolationLevel.Serializable, "purchasing", "confirm");
            var actor = ResolveActor(db, actorId);
            EnsureCanView(actor);
            var order = db.THattyus.FromSqlInterpolated(
                    $"SELECT * FROM dbo.T_Hattyu WITH (UPDLOCK, HOLDLOCK) WHERE HaID = {orderId}")
                .Include(x => x.THattyuDetails).SingleOrDefault();
            if (order == null || order.HaFlag != ActiveFlag
                || (!actor!.IsAdministrator && order.RegisteredOfficeId != actor.OfficeId))
                return Denied("操作できる表示中の発注が見つかりません。");
            if (order.WaWarehouseFlag != 0 || db.TWarehousings.Any(x => x.HaId == orderId))
                return Denied("この発注は確定済みか、関連する入庫がすでにあります。");
            if (order.THattyuDetails.Count == 0 || order.THattyuDetails.Any(x => x.HaQuantity <= 0))
                return Denied("発注明細の商品と数量を確認してください。");

            if (!PurchaseSchemaInitializer.CanCreatePendingReceipt(db))
                return Denied("入庫テーブルの準備が必要です。DB管理者に発注・入庫の準備SQLの実行を依頼してください。");

            var receipt = new TWarehousing { HaId = order.HaId, WaFlag = ActiveFlag, WaShelfFlag = 0 };
            foreach (var line in order.THattyuDetails)
                receipt.TWarehousingDetails.Add(new TWarehousingDetail { PrId = line.PrId, WaQuantity = line.HaQuantity });
            db.TWarehousings.Add(receipt);
            order.WaWarehouseFlag = 1;
            db.SaveChanges();
            transaction.Commit();
            return new(true, orderId, "発注を確定し、入庫情報を作成しました。");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return Denied("発注を確定できませんでした。発注明細と入庫テーブルの状態を確認してください。");
        }
    }

    public static string? ValidateHideReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return "非表示理由を入力してください。";
        return reason.Trim().Length > MaximumHideReasonLength
            ? $"非表示理由は{MaximumHideReasonLength}文字以内で入力してください。" : null;
    }

    public static PurchaseOperationResult Hide(int actorId, int orderId, string? reason)
    {
        if (!CanHide || AppSession.Employee?.EmId != actorId) return Denied("発注を非表示にする権限がありません。管理者または物流担当としてログインしてください。");
        if (ValidateHideReason(reason) is { } validation) return Denied(validation);

        using var db = new SalesManagementContext();
        using var transaction = OperationAuditService.Begin(db, IsolationLevel.Serializable, "purchasing", "hide", reason);
        var actor = ResolveActor(db, actorId);
        if (actor is not { IsAllowedPurchaser: true }) return Denied("発注を非表示にする権限がありません。");
        var order = db.THattyus.FirstOrDefault(x => x.HaId == orderId && x.HaFlag == ActiveFlag
            && (actor.IsAdministrator || x.RegisteredOfficeId == actor.OfficeId));
        if (order == null) return Denied("対象の発注は見つからないか、すでに非表示です。");

        order.HaFlag = HiddenFlag;
        order.HaHidden = reason!.Trim();
        db.SaveChanges();
        transaction.Commit();
        return new(true, order.HaId, "発注を非表示にしました。入庫記録と在庫情報は変更していません。");
    }

    internal static bool IsRestorablePendingPurchase(int managementFlag, int? warehouseFlag, bool hasLinkedReceipt) =>
        managementFlag == HiddenFlag && warehouseFlag == 0 && !hasLinkedReceipt;

    public static PurchaseOperationResult Restore(int actorId, PurchaseOrderRecord expected)
    {
        const string permissionError = "発注の復元は管理者のみ実行できます。";
        if (!CanRestore || AppSession.Employee?.EmId != actorId) return Denied(permissionError);
        if (!IsRestorablePendingPurchase(expected.ManagementFlag, expected.WarehouseFlag, expected.HasLinkedReceipt))
            return Denied("倉庫到着前で、入庫が紐づいていない非表示の発注だけ復元できます。");

        try
        {
            using var db = new SalesManagementContext();
            using var transaction = OperationAuditService.Begin(db, IsolationLevel.Serializable, "purchasing", "restore");
            if (ResolveActor(db, actorId) is not { IsAdministrator: true }) return Denied(permissionError);
            var order = db.THattyus.FromSqlInterpolated(
                $"SELECT * FROM dbo.T_Hattyu WITH (UPDLOCK, HOLDLOCK) WHERE HaID = {expected.Id}").SingleOrDefault();
            if (order == null || order.HaHidden != expected.HiddenReason
                || !IsRestorablePendingPurchase(order.HaFlag, order.WaWarehouseFlag,
                    db.TWarehousings.Any(x => x.HaId == expected.Id)))
                return Denied("発注の状態が変更されました。一覧を再読込して確認してください。");

            order.HaFlag = ActiveFlag;
            db.SaveChanges();
            transaction.Commit();
            return new(true, order.HaId, "発注を表示中に戻しました。倉庫に到着したら発注を確定できます。");
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("発注の復元に失敗しました: {0}", error);
            return Denied("発注を復元できませんでした。一覧を再読込してからお試しください。");
        }
    }

    public static string? ValidateRegistration(int makerId, DateTime? orderDate, IReadOnlyList<PurchaseLineInput> lines)
    {
        if (makerId <= 0) return "メーカーを選択してください。";
        if (orderDate is null || orderDate.Value == default) return "発注日を入力してください。";
        if (lines.Count == 0) return "発注明細を1件以上追加してください。";
        if (lines.Any(x => x.ProductId <= 0 || x.Quantity <= 0)) return "商品と1以上の発注数量を確認してください。";
        if (lines.Select(x => x.ProductId).Distinct().Count() != lines.Count)
            return "同じ商品を重複して明細に追加できません。数量を1行にまとめてください。";
        return null;
    }

    public static PurchaseOperationResult Register(int actorId, int makerId, DateTime? orderDate,
        IReadOnlyList<PurchaseLineInput> lines, DateTime? requestedReceiptDate = null, Guid? commandId = null)
    {
        if (!CanRegister) return Denied("発注を登録する権限がありません。");
        if (ValidateRegistration(makerId, orderDate, lines) is { } validation) return Denied(validation);
        if (Interlocked.CompareExchange(ref registrationInProgress, 1, 0) != 0)
            return Denied("別の発注を登録しています。完了してから再度お試しください。");

        try
        {
            using var db = new SalesManagementContext();
            using var transaction = OperationAuditService.Begin(db, IsolationLevel.Serializable, "purchasing", "register", commandId: commandId);
            var actor = ResolveActor(db, actorId);
            if (actor is not { IsAllowedPurchaser: true })
                return Denied("発注を登録する権限がありません。管理者または物流担当としてログインしてください。");

            var maker = db.MMakers.FirstOrDefault(x => x.MaId == makerId && x.MaFlag == ActiveFlag);
            if (maker == null) return Denied("選択したメーカーは存在しないか、現在利用できません。");
            var productIds = lines.Select(x => x.ProductId).ToArray();
            var eligibleProductIds = db.MProducts.AsNoTracking()
                .Where(x => productIds.Contains(x.PrId) && x.PrFlag == ActiveFlag && x.MaId == makerId && x.Ma.MaFlag == ActiveFlag)
                .Select(x => x.PrId).ToHashSet();
            if (eligibleProductIds.Count != productIds.Length)
                return Denied("選択した商品とメーカーの組み合わせが無効です。商品を再選択してください。");
            if (requestedReceiptDate.HasValue && !HasRequestedReceiptDateColumn(db))
                return Denied("入庫希望日を保存するにはデータベースの更新が必要です。管理者に希望日列の準備SQLの実行を依頼してください。");

            var order = new THattyu
            {
                MaId = makerId,
                EmId = actor.EmployeeId,
                RegisteredOfficeId = actor.OfficeId,
                HaDate = orderDate!.Value.Date,
                WaWarehouseFlag = 0,
                HaFlag = ActiveFlag,
                HaHidden = null,
                THattyuDetails = lines.Select(x => new THattyuDetail
                {
                    PrId = x.ProductId,
                    HaQuantity = x.Quantity
                }).ToList()
            };
            db.THattyus.Add(order);
            db.SaveChanges();
            if (requestedReceiptDate is { } desiredDate)
            {
                transaction.RecordRequestedReceiptDate(order, null, desiredDate.Date);
                db.Database.ExecuteSqlInterpolated($"""
                    UPDATE dbo.T_Hattyu SET HaRequestedReceiptDate = {desiredDate.Date} WHERE HaID = {order.HaId};
                    IF @@ROWCOUNT <> 1 THROW 51000, N'入庫希望日を保存できませんでした。', 1;
                    """);
            }
            transaction.Commit();
            return new(true, order.HaId, $"発注 {FormatCode(order.HaId)} を登録しました。入庫・在庫数は変更していません。");
        }
        finally { Volatile.Write(ref registrationInProgress, 0); }
    }
}
