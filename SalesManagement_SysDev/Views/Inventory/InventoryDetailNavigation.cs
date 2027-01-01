using System.Windows;

namespace SalesManagement_SysDev;

internal static class InventoryDetailNavigation
{
    internal static void OpenHistory(Window detail, int productId)
    {
        if (!InventoryService.CanView) return;
        if (detail.Owner is F_Main shell)
        {
            detail.Close();
            shell.Dispatcher.BeginInvoke(new Action(() => shell.ShowInventoryMovementHistory(productId)));
        }
        else new BusinessHistoryWindow(detail, "在庫管理", lockModule: true, inventoryProductId: productId).ShowDialog();
    }
}
