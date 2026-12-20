using System.Windows;

namespace SalesManagement_SysDev;

internal static class PurchaseConfirmationFlow
{
    public static async Task<int?> RunAsync(Window? owner, int actorId, IReadOnlyList<PurchaseOrderRecord> orders)
    {
        var summary = orders.Count == 1
            ? $"{orders[0].Code}　{orders[0].MakerName}\n発注日：{orders[0].OrderDate:yyyy/MM/dd}"
            : $"選択した発注：{orders.Count:N0}件\n" + string.Join("、", orders.Take(5).Select(order => order.Code))
                + (orders.Count > 5 ? " ほか" : "");
        if (!F_OrderNotice.Confirm(owner, "発注の確定確認",
            $"以下の発注を確定します。よろしいですか？\n\n{summary}\n合計品目数：{orders.Sum(x => (long)x.ProductLineCount):N0}\n合計数量：{orders.Sum(x => (long)x.OrderedQuantity):N0}\n\n発注を確定すると、入庫データが自動生成されます。確定後は発注内容を編集できません。",
            "発注を確定する")) return null;

        var results = await Task.Run(() => orders.Select(order => (order.Code, Result: PurchaseOrderService.Confirm(order.Id, actorId))).ToArray());
        var succeeded = results.Count(x => x.Result.Succeeded);
        var failures = results.Where(x => !x.Result.Succeeded).ToArray();
        var message = $"成功：{succeeded:N0}件\n失敗：{failures.Length:N0}件";
        if (succeeded > 0) message += "\n\n入庫データが作成されました。入庫管理の「未確定」から確認できます。";
        foreach (var group in failures.GroupBy(x => x.Result.Message))
            message += $"\n\n{string.Join("、", group.Select(x => x.Code))}：{group.Key}";
        F_OrderNotice.Show(owner, "発注確定の結果", message,
            failures.Length == 0 ? OrderNoticeKind.Success : succeeded == 0 ? OrderNoticeKind.Error : OrderNoticeKind.Warning);
        return succeeded;
    }
}
