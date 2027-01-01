using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

public sealed partial class F_OrderManagement
{
    private readonly ManagementMenuController rowMenus = new();

    private void RowActionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button) OpenRowMenu(button);
        e.Handled = true;
    }

    private void RowActionsOpening(object sender, ContextMenuEventArgs e)
    {
        // The context-menu key and right-click use the same anchor as the three-dot click.
        if (sender is Button button) OpenRowMenu(button);
        e.Handled = true;
    }

    private void OpenRowMenu(Button button)
    {
        if (!viewModel.CanUseOrderList || !button.IsVisible || !button.IsLoaded
            || button is not { ContextMenu: { } menu, DataContext: OrderListRow row }
            || !viewModel.Rows.Contains(row) || GetWindow(button)?.Content is not FrameworkElement client) return;

        rowMenus.Open(menu, button, client);
    }

    private void CloseRowMenu() => rowMenus.Close();
    private void RowMenuAnchorUnloaded(object sender, RoutedEventArgs e) => rowMenus.InvalidateAnchor(sender);
    private void RowMenuAnchorChanged(object sender, DependencyPropertyChangedEventArgs e) => rowMenus.InvalidateAnchor(sender);

    private OrderListRow? TakeRowAction(object? sender)
    {
        if (!viewModel.CanUseOrderList || sender is not MenuItem { Visibility: Visibility.Visible, IsEnabled: true, DataContext: OrderListRow row }
            || !viewModel.Rows.Contains(row)) return null;
        CloseRowMenu();
        return row;
    }
}
