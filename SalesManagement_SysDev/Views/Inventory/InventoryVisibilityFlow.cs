using System.Windows;

namespace SalesManagement_SysDev;

internal sealed record InventoryVisibilityResult(bool HasAttempted, IReadOnlyCollection<int> SuccessfulIds);

internal static class InventoryVisibilityFlow
{
    internal static InventoryVisibilityResult Show(Window? owner, IReadOnlyList<InventoryRowData> rows)
    {
        if (rows.Count == 0 || !rows.All(InventoryService.CanMaintain)) return new(false, []);
        var targets = rows.ToDictionary(row => row.ProductId);
        var dialog = new F_OrderHide(close => new VisibilityChangeViewModel(targets.Keys.ToArray(), close, false,
            "在庫", id => targets[id].DisplayCode, async (id, _, reason) =>
            {
                var result = await Task.Run(() => InventoryService.Hide(targets[id], reason));
                return new VisibilityChangeResult(id, result.Succeeded, result.Message);
            }, "復元まで、この商品の注文確定と棚入れ確定は停止します。履歴管理の「非表示データ」から確認・復元できます。",
            InventoryService.MaximumHideReasonLength)) { Owner = owner };
        dialog.ShowDialog();
        if (dialog.HasAttempted) ManagementVisibilityFlow.NotifyResult(owner, "在庫", dialog);
        return new(dialog.HasAttempted, dialog.SuccessfulIds);
    }
}
