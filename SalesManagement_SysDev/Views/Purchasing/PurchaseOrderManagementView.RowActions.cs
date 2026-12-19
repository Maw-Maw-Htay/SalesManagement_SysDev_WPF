using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SalesManagement_SysDev;

public partial class PurchaseOrderManagementView
{
    private ContextMenu? openRowMenu;

    private void RowActionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button) OpenRowMenu(button);
        e.Handled = true;
    }

    private void RowActionsOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is Button button) OpenRowMenu(button);
        e.Handled = true;
    }

    private bool CanActOnRow(object? item)
    {
        if (isOpeningDetail) return false;
        return item switch
        {
            PurchaseOrderRow row => !DraftTab.IsChecked && !viewModel.IsLoading && !viewModel.IsBusy
                && PurchaseOrderService.CanView && viewModel.Rows.Contains(row),
            PurchaseDraftSnapshot draft => DraftTab.IsChecked && PurchaseOrderService.CanRegister
                && DraftsGrid.Items.Contains(draft),
            _ => false
        };
    }

    private void OpenRowMenu(Button button)
    {
        if (!button.IsLoaded || !button.IsVisible || button.ContextMenu is not { } menu
            || !CanActOnRow(button.DataContext) || Window.GetWindow(button)?.Content is not FrameworkElement client) return;

        CloseRowMenu();
        menu.PlacementTarget = button;
        menu.DataContext = button.DataContext;
        OrderRowMenuPlacement.Configure(menu, button, client);
        openRowMenu = menu;
        menu.IsOpen = true;
    }

    private void CloseRowMenu()
    {
        if (openRowMenu is not { } menu) return;
        openRowMenu = null;
        menu.IsOpen = false;
        menu.PlacementTarget = null;
        menu.CustomPopupPlacementCallback = null;
    }

    private void RowMenuClosed(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu { IsOpen: false } menu && ReferenceEquals(menu, openRowMenu))
            CloseRowMenu();
    }

    private void RowMenuAnchorUnloaded(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(openRowMenu?.PlacementTarget, sender)) CloseRowMenu();
    }

    private void RowMenuAnchorChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (ReferenceEquals(openRowMenu?.PlacementTarget, sender)) CloseRowMenu();
    }

    private void RowGridScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.HorizontalChange != 0 || e.VerticalChange != 0) CloseRowMenu();
    }

    private void RowMenuQueryCursor(object sender, QueryCursorEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var hit = VisualTreeHelper.HitTest(menu, e.GetPosition(menu))?.VisualHit;
        if (hit == null || ItemsControl.ContainerFromElement(menu, hit) is not MenuItem { IsEnabled: false }) return;
        e.Cursor = Cursors.No;
        e.Handled = true;
    }

    private T? TakeRowAction<T>(object sender) where T : class
    {
        if (sender is not MenuItem { Visibility: Visibility.Visible, IsEnabled: true, DataContext: T item }
            || !CanActOnRow(item)) return null;
        CloseRowMenu();
        return item;
    }

    private async void RowDetailsClick(object sender, RoutedEventArgs e)
    {
        if (TakeRowAction<PurchaseOrderRow>(sender) is { } row) await OpenDetailAsync(row.Data.Id);
    }

    private async void RowPrintClick(object sender, RoutedEventArgs e)
    {
        if (TakeRowAction<PurchaseOrderRow>(sender) is { CanPrint: true } row)
            await PrintOrderAsync(row.Data.Id, confirmedOnly: true);
    }

    private async void RowConfirmClick(object sender, RoutedEventArgs e)
    {
        if (TakeRowAction<PurchaseOrderRow>(sender) is { CanUpdateOrConfirm: true } row)
            await ConfirmOrdersAsync([row.Data]);
    }

    private async void RowEditClick(object sender, RoutedEventArgs e)
    {
        if (TakeRowAction<PurchaseOrderRow>(sender) is not { CanUpdateOrConfirm: true } row) return;
        isOpeningDetail = true;
        var owner = Window.GetWindow(this);
        try
        {
            var detail = await Task.Run(() => PurchaseOrderService.LoadDetail(row.Data.Id));
            if (detail == null)
                F_OrderNotice.Show(owner, "発注内容を更新できませんでした", "発注が見つからないか、表示する権限がありません。", OrderNoticeKind.Warning);
            else if (await F_HattyuDetail.EditOrderAsync(owner, detail))
                await viewModel.LoadAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            F_OrderNotice.Show(owner, "発注内容を更新できませんでした", "発注情報を読み込めませんでした。再読込してからお試しください。", OrderNoticeKind.Error);
        }
        finally { isOpeningDetail = false; }
    }

    private async void RowHideClick(object sender, RoutedEventArgs e)
    {
        if (TakeRowAction<PurchaseOrderRow>(sender) is not { IsSelectable: true } row) return;
        isOpeningDetail = true;
        try
        {
            if (await F_HattyuDetail.HideOrderAsync(Window.GetWindow(this), row.Data))
                await viewModel.LoadAsync();
        }
        finally { isOpeningDetail = false; }
    }
}
