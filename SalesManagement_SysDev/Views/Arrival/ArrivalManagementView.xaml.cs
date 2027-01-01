using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace SalesManagement_SysDev;

public partial class ArrivalManagementView : UserControl
{
    private readonly ManagementSelectionPresenter<ArrivalRow> selection;

    private void BusinessHistory_Click(object sender, RoutedEventArgs e) => BusinessHistoryWindow.OpenFor(this, "入荷管理");

    private readonly ArrivalManagementViewModel viewModel;
    private bool isOpeningDetail;

    public ArrivalManagementView() : this(new ArrivalManagementViewModel()) { }

    internal ArrivalManagementView(ArrivalManagementViewModel model)
    {
        InitializeComponent();
        viewModel = model;
        viewModel.IsFiltersExpanded = false;
        DataContext = viewModel;
        selection = new(ArrivalsGrid, viewModel, () => viewModel.Rows, row => row.Data.Id, _ => true,
            row => OpenDetailAsync(row.Data.Id), hasSelectionColumn: false, canInteract: () => viewModel.CanReload, noun: "入荷");
        SelectionToolbar.ObserveSelection(selection, () => selection.SelectedRows.Count > 0 && selection.SelectedRows.All(CanHideRow), () => ArrivalService.CanHide && viewModel.CanReload, eligibleConfirm: () => selection.SelectedRows.Count == 1 && CanConfirmRow(selection.SelectedRows[0]), canConfirm: () => ArrivalService.CanConfirm && viewModel.CanReload && !isOpeningDetail, grid: ArrivalsGrid, context: viewModel);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ArrivalManagementViewModel.SelectedState)) UpdateStateTabs();
        };
        UpdateStateTabs();
        Unloaded += (_, _) => viewModel.Dispose();
    }



    private static bool CanConfirmRow(ArrivalRow row) => ArrivalService.CanConfirm && row.Data.IsUnconfirmed;

    private async void ConfirmSelected_Click(object sender, RoutedEventArgs e)
    {
        if (isOpeningDetail || !viewModel.CanReload || !ArrivalService.CanConfirm) return;
        var selected = selection.SelectedRows;
        if (!SelectionToolbar.ValidateConfirm("入荷", selected.Count, selected.Count(CanConfirmRow), singleRecord: true)) return;
        var targetId = selected[0].Data.Id;
        isOpeningDetail = true;
        SelectionToolbar.IsEnabled = false;
        try
        {
            var detail = await Task.Run(() => ArrivalService.LoadDetail(targetId));
            if (!IsLoaded || selection.SelectedRows is not [var current] || current.Data.Id != targetId) return;
            if (detail == null || !(new ArrivalDetailViewModel(detail).CanConfirm))
            {
                SelectionToolbar.ValidationText = "対象の入荷の状態または操作権限が変更されました。再読込してください。";
                return;
            }
            var confirmation = new F_ArrivalConfirm(detail.Arrival);
            confirmation.Owner = Window.GetWindow(this);
            if (confirmation.ShowDialog() == true) await viewModel.LoadAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            F_OrderNotice.Show(Window.GetWindow(this), "入荷を確定できません", "確認情報を読み込めませんでした。接続状態を確認し、再読込してください。", OrderNoticeKind.Error);
        }
        finally { isOpeningDetail = false; SelectionToolbar.RefreshActions(); SelectionToolbar.IsEnabled = true; }
    }
    private static bool CanHideRow(ArrivalRow row) => ArrivalService.CanHide && ArrivalOperationRules.ValidateHideState(row.Data.ManagementFlag, row.Data.ArrivalState) == null;

    private async void HideSelected_Click(object sender, RoutedEventArgs e)
    {
        if (isOpeningDetail || !viewModel.CanReload || !ArrivalService.CanHide) return;
        var selected = selection.SelectedRows;
        if (!SelectionToolbar.ValidateHide("入荷", selected.Count, selected.Count(CanHideRow))) return;
        isOpeningDetail = true;
        try
        {
            var attempted = ManagementVisibilityFlow.Show(Window.GetWindow(this), "入荷",
                selected.ToDictionary(row => row.Data.Id, row => row.Code), async (id, actor, reason) =>
                {
                    var result = await Task.Run(() => ArrivalService.Hide(actor, id, reason));
                    return new VisibilityChangeResult(id, result.Succeeded, result.Message);
                }, "入荷・出荷・注文・在庫数量や確定状態を変更しません。履歴管理の「非表示データ」から確認できます。復元操作はありません。", ArrivalService.MaximumHideReasonLength);
            if (attempted) await viewModel.LoadAsync();
        }
        finally { isOpeningDetail = false; SelectionToolbar.RefreshActions(); }
    }
    private async void Reload_Click(object sender, RoutedEventArgs e) => await viewModel.LoadAsync();
    private void ToggleFilters_Click(object sender, RoutedEventArgs e) => viewModel.ToggleFilters();
    private void ClearConditions_Click(object sender, RoutedEventArgs e) => viewModel.ClearConditions();
    private void ClearQuickSearch_Click(object sender, RoutedEventArgs e) { viewModel.Keyword = ""; QuickSearch.Focus(); }
    private void StatePending_Click(object sender, RoutedEventArgs e) { viewModel.SelectedState = ArrivalStateFilter.Unconfirmed; UpdateStateTabs(); }
    private void StateConfirmed_Click(object sender, RoutedEventArgs e) { viewModel.SelectedState = ArrivalStateFilter.Confirmed; UpdateStateTabs(); }
    private void StateAll_Click(object sender, RoutedEventArgs e) { viewModel.SelectedState = ArrivalStateFilter.All; UpdateStateTabs(); }
    private void UpdateStateTabs()
    {
        StatePendingTab.IsChecked = viewModel.SelectedState == ArrivalStateFilter.Unconfirmed;
        StateConfirmedTab.IsChecked = viewModel.SelectedState == ArrivalStateFilter.Confirmed;
        StateAllTab.IsChecked = viewModel.SelectedState == ArrivalStateFilter.All;
    }
    private async void Detail_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (isOpeningDetail || sender is not Button { Tag: ArrivalRow row }) return;
        await OpenDetailAsync(row.Data.Id);
    }

    private async void ArrivalsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        if (FindAncestor<ButtonBase>(source) != null) { e.Handled = true; return; }
        var row = ItemsControl.ContainerFromElement(ArrivalsGrid, source) as DataGridRow;
        if (row?.Item is not ArrivalRow arrival) return;
        e.Handled = true;
        await OpenDetailAsync(arrival.Data.Id);
    }

    private async Task OpenDetailAsync(int arrivalId)
    {
        if (isOpeningDetail) return;
        isOpeningDetail = true;
        try
        {
            var detail = await Task.Run(() => ArrivalService.LoadDetail(arrivalId));
            if (detail == null)
            {
                F_OrderNotice.Show(Window.GetWindow(this), "入荷詳細を表示できません",
                    "入荷が見つからないか、表示する権限がありません。", OrderNoticeKind.Warning);
                return;
            }
            var dialog = new F_ArrivalDetail(detail) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() == true) await viewModel.LoadAsync();
        }
        catch (UnauthorizedAccessException ex)
        {
            F_OrderNotice.Show(Window.GetWindow(this), "入荷詳細を表示できません", ex.Message, OrderNoticeKind.Warning);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Arrival detail load failed: {ex}");
            F_OrderNotice.Show(Window.GetWindow(this), "入荷詳細を表示できません",
                "入荷詳細を読み込めませんでした。データベースの接続状態を確認してください。", OrderNoticeKind.Error);
        }
        finally { isOpeningDetail = false; SelectionToolbar.RefreshActions(); }
    }

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element != null)
        {
            if (element is T match) return match;
            element = element is Visual or Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }
        return null;
    }
}
