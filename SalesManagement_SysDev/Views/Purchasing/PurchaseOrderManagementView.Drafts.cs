using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace SalesManagement_SysDev;

public partial class PurchaseOrderManagementView
{
    internal event Action<PurchaseDraftSnapshot>? DraftRequested;

    internal void ShowDrafts()
    {
        UpdateTabs(DraftTab);
        RefreshDrafts();
    }

    private void DraftTab_Click(object sender, RoutedEventArgs e) => ShowDrafts();

    private void RefreshDrafts()
    {
        DraftTab.Visibility = PurchaseOrderService.CanRegister ? Visibility.Visible : Visibility.Collapsed;
        if (!PurchaseOrderService.CanRegister) return;

        try
        {
            var drafts = PurchaseDraftStore.ForCurrentEmployee().List();
            DraftsGrid.ItemsSource = drafts;
            DraftCountText.Text = $"{drafts.Count:N0}";
            DraftListMessage.Text = drafts.Count == 0 ? "下書きがありません。" : "";
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            DraftsGrid.ItemsSource = null;
            DraftCountText.Text = "—";
            DraftListMessage.Text = "下書きを読み込めませんでした。「再読込」をお試しください。";
        }
    }

    private void OpenDraft_Click(object sender, RoutedEventArgs e)
    {
        if (TakeRowAction<PurchaseDraftSnapshot>(sender) is { } draft) OpenDraft(draft);
    }

    private void DraftsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || FindAncestor<ButtonBase>(source) != null) return;
        if (ItemsControl.ContainerFromElement(DraftsGrid, source) is DataGridRow { Item: PurchaseDraftSnapshot draft })
        {
            e.Handled = true;
            OpenDraft(draft);
        }
    }

    private void OpenDraft(PurchaseDraftSnapshot draft)
    {
        if (!CanActOnRow(draft)) return;
        isOpeningDetail = true;
        try { DraftRequested?.Invoke(PurchaseDraftStore.ForCurrentEmployee().Open(draft.Id)); }
        catch (Exception ex) { ShowDraftError("下書きを開けませんでした", ex); }
        finally { isOpeningDetail = false; }
    }

    private void DeleteDraft_Click(object sender, RoutedEventArgs e)
    {
        if (TakeRowAction<PurchaseDraftSnapshot>(sender) is not { RegistrationPending: false } draft
            || Window.GetWindow(this) is not { } owner) return;
        isOpeningDetail = true;
        try
        {
            if (!F_OrderNotice.ConfirmDraftDeletion(owner,
                $"仕入先：{draft.Supplier}\n発注日：{draft.DateDisplay}\n明細：{draft.ItemCount:N0} 品目\n\nこの発注下書きを削除しますか？")) return;
            PurchaseDraftStore.ForCurrentEmployee().Delete(draft);
            RefreshDrafts();
        }
        catch (Exception ex) { ShowDraftError("下書きを削除できませんでした", ex); }
        finally { isOpeningDetail = false; }
    }

    private void ShowDraftError(string title, Exception ex)
    {
        System.Diagnostics.Debug.WriteLine(ex);
        RefreshDrafts();
        F_OrderNotice.Show(Window.GetWindow(this), title,
            ex is PurchaseDraftException ? ex.Message : "端末の保存先を確認してから、もう一度お試しください。", OrderNoticeKind.Error);
    }
}
