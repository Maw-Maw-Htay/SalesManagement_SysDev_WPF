using System.Data;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public sealed partial class BusinessService
{
    internal static bool UpdateOrderCore(SalesManagementContext db, int orderId, int employeeId, int customerId,
        int officeId, int assignedEmployeeId, DateTime orderDate, DateTime? deliveryDate, int stateFlag,
        int managementFlag, string? hiddenReason, string? customerContact, IReadOnlyCollection<OrderDetailUpdate> updates,
        OrderDetailSnapshot expected, out string message)
    {
        if (!AppSession.CanManageOrders || AppSession.Employee?.EmId != employeeId)
        { message = "受注を更新する権限がありません。"; return false; }
        if (expected.OrderId != orderId || expected.StateFlag != 0 || expected.ManagementFlag != 0
            || stateFlag != 0 || managementFlag != 0 || officeId != expected.OfficeId
            || assignedEmployeeId != expected.EmployeeId || hiddenReason != expected.HiddenReason)
        { message = "未確定・通常表示の受注だけ更新できます。受付営業所・担当者・状態は変更できません。"; return false; }
        if (customerContact?.Trim().Length > OrderUpdateRules.RemarksMaxLength || updates.Count == 0
            || updates.Any(line => !OrderUpdateRules.TrySubtotal(line.Quantity, line.UnitPrice, out _))
            || updates.Where(line => line.DetailId.HasValue).GroupBy(line => line.DetailId).Any(group => group.Count() > 1))
        { message = "備考は50文字以内、明細は1件以上とし、商品の数量・単価を確認してください。"; return false; }

        using var transaction = OperationAuditService.Begin(db, IsolationLevel.Serializable, "orders", "update");
        try
        {
            if (ResolveOrderActor(db, employeeId) is not { } actor)
            { message = "受注の更新権限を確認できません。再ログインしてください。"; return false; }
            var order = LockOrderForVisibilityChange(db, orderId).Include(order => order.TOrderDetails).SingleOrDefault();
            if (order == null || actor.Role != "管理者" && order.SoId != actor.SoId)
            { message = "対象の受注が存在しないか、所属営業所の範囲外です。"; return false; }
            if ((order.OrStateFlag ?? 0) != 0 || order.OrFlag != 0 || db.TChumons.Any(next => next.OrId == orderId))
            { message = "確定済み・非表示または注文作成済みの受注は更新できません。"; return false; }
            if (!OrderUpdateRules.Matches(expected, order))
            { message = "受注は別の操作で変更されています。画面を開き直してから再度編集してください。"; return false; }
            if (!db.MClients.Any(client => client.ClId == customerId && client.ClFlag == 0 && client.SoId == officeId)
                || !db.MSalesOffices.Any(office => office.SoId == officeId && office.SoFlag == 0))
            { message = "顧客と受付営業所が有効か確認してください。"; return false; }
            var ids = updates.Select(line => line.ProductId).Distinct().ToArray();
            var prices = db.MProducts.Where(product => ids.Contains(product.PrId) && product.PrFlag == 0)
                .ToDictionary(product => product.PrId, product => product.Price);
            if (prices.Count != ids.Length)
            { message = "現在利用できない商品があります。明細を確認してください。"; return false; }
            foreach (var update in updates)
            {
                if (update.DetailId is int detailId)
                {
                    var original = expected.Lines.SingleOrDefault(line => line.DetailId == detailId);
                    if (original == null || original.ProductId != update.ProductId || original.UnitPrice != update.UnitPrice
                        || original.Quantity <= 0 || update.UnitPrice != decimal.Round(original.Subtotal / original.Quantity, 0))
                    { message = "既存明細の商品・単価は変更できません。商品を追加し直してください。"; return false; }
                }
                else if (prices[update.ProductId] != update.UnitPrice)
                { message = "単価が変更された商品があります。商品を追加し直してください。"; return false; }
            }
            var before = OrderHistoryService.Capture(db, order);
            var note = string.IsNullOrWhiteSpace(customerContact) ? null : customerContact.Trim();
            var changed = order.ClId != customerId || order.OrDate.Date != orderDate.Date
                || order.OrDeliveryDate?.Date != deliveryDate?.Date || order.ClCharge != note
                || expected.Lines.Count != updates.Count || updates.Any(update => !update.DetailId.HasValue
                    || expected.Lines.All(line => line.DetailId != update.DetailId || line.Quantity != update.Quantity));
            if (!changed) { message = "変更はありません。"; return false; }
            var retained = updates.Where(line => line.DetailId.HasValue).Select(line => line.DetailId!.Value).ToHashSet();
            foreach (var removed in order.TOrderDetails.Where(line => !retained.Contains(line.OrDetailId)))
            { removed.OrQuantity = 0; removed.OrTotalPrice = 0; }
            foreach (var update in updates)
            {
                var detail = update.DetailId is int id ? order.TOrderDetails.Single(line => line.OrDetailId == id)
                    : new TOrderDetail { PrId = update.ProductId };
                if (!update.DetailId.HasValue) order.TOrderDetails.Add(detail);
                detail.OrQuantity = update.Quantity;
                var original = expected.Lines.FirstOrDefault(line => line.DetailId == update.DetailId);
                // Keep stored historical amounts verbatim for unchanged rows, including rounding differences.
                detail.OrTotalPrice = original?.Quantity == update.Quantity ? original.Subtotal
                    : decimal.Round(update.Quantity * update.UnitPrice, 0, MidpointRounding.AwayFromZero);
            }
            order.ClId = customerId;
            order.OrDate = orderDate.Date;
            order.OrDeliveryDate = deliveryDate?.Date;
            order.ClCharge = note;
            if (ResolveOrderActor(db, employeeId) == null)
            { message = "ログイン情報が変更されました。画面を開き直してください。"; return false; }
            db.SaveChanges();
            OrderHistoryService.Record(db, order, OrderHistoryOperations.Updated, before,
                "受注内容を更新しました。在庫数量・受付営業所・受付担当者・受注番号の変更はありません。");
            db.SaveChanges();
            transaction.Commit();
            message = $"受注 ORD-{orderId:000000} の変更を保存しました。";
            return true;
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError("受注更新に失敗しました: {0}", exception);
            message = "受注を更新できませんでした。一覧・履歴を確認してから再試行してください。";
            return false;
        }
    }
}
