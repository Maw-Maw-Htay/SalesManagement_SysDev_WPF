using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SalesManagement_SysDev;

public partial class InventoryManagementView : UserControl
{
    private bool reorderDialogOpen;
    private readonly ManagementGridSelection<InventoryRowData> selection;
    private readonly ManagementMenuController menus = new();
    private InventoryManagementViewModel ViewModel => (InventoryManagementViewModel)DataContext;
    public InventoryManagementView() : this(new InventoryManagementViewModel()) { }

    internal InventoryManagementView(InventoryManagementViewModel viewModel)
    {
        InitializeComponent();
        ExportStatus.CancelRequested += () => reportCancellation?.Cancel();
        ExportStatus.DismissRequested += () => ViewModel.SetExportNotice();
        ExportStatus.OpenFileRequested += () => OpenReportPath(ViewModel.ExportedPath);
        ExportStatus.OpenFolderRequested += () => OpenReportPath(Path.GetDirectoryName(ViewModel.ExportedPath));

        DataContext = viewModel;
        selection = new(InventoryGrid, () => viewModel.Rows, row => row.ProductId, () => viewModel.SelectedRows, viewModel.ApplyPageSelection,
            _ => InventoryService.CanView, row => row.IsMarked, (row, value) => row.IsMarked = value,
            () => viewModel.IsSelectionEnabled, row => { OpenDetails(row); return Task.CompletedTask; });
        SelectionToolbar.ObserveSelection(viewModel, () => viewModel.CanHideSelected, () => InventoryService.CanView && viewModel.IsSelectionEnabled, grid: InventoryGrid, context: viewModel);
        UpdateTabs(null);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.Rows)) { CloseMenu(); selection.EndDrag(); }
            if (e.PropertyName is nameof(viewModel.SelectedCount) or nameof(viewModel.Rows)) selection.Synchronize();
            if (e.PropertyName is nameof(viewModel.SortColumn) or nameof(viewModel.SortDirection)) UpdateSortHeaders();
        };
        InventoryGrid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        { if (e.HorizontalChange != 0 || e.VerticalChange != 0) CloseMenu(); }));
    }

    private async void InventoryView_Loaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAsync();
    }

    private void InventoryView_Unloaded(object sender, RoutedEventArgs e) { CloseMenu(); ViewModel.StopRequests(); CloseReportSettings(); reportCancellation?.Cancel(); }
    private async void AllTab_Click(object sender, RoutedEventArgs e) => await SetTabAsync(null);
    private async void NormalTab_Click(object sender, RoutedEventArgs e) => await SetTabAsync(InventoryCondition.Normal);
    private async void LowTab_Click(object sender, RoutedEventArgs e) => await SetTabAsync(InventoryCondition.Low);
    private async void EmptyTab_Click(object sender, RoutedEventArgs e) => await SetTabAsync(InventoryCondition.Empty);
    private async Task SetTabAsync(InventoryCondition? condition)
    {
        UpdateTabs(condition);
        await ViewModel.SelectConditionAsync(condition);
    }
    private void UpdateTabs(InventoryCondition? selected)
    {
        AllTab.IsChecked = selected == null;
        NormalTab.IsChecked = selected == InventoryCondition.Normal;
        LowTab.IsChecked = selected == InventoryCondition.Low;
        EmptyTab.IsChecked = selected == InventoryCondition.Empty;
    }
    private void ToggleFilters_Click(object sender, RoutedEventArgs e) => ViewModel.ToggleFilters();
    private void MovementHistory_Click(object sender, RoutedEventArgs e) => BusinessHistoryWindow.OpenFor(this, "在庫管理");
    private async void ClearConditions_Click(object sender, RoutedEventArgs e) => await ViewModel.ClearConditionsAsync();
    private async void Reload_Click(object sender, RoutedEventArgs e) => await ViewModel.LoadAsync();
    private async void Previous_Click(object sender, RoutedEventArgs e) => await ViewModel.GoToPageAsync(ViewModel.CurrentPage - 1);
    private async void Next_Click(object sender, RoutedEventArgs e) => await ViewModel.GoToPageAsync(ViewModel.CurrentPage + 1);

    private async void InventoryGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (!Enum.TryParse<InventorySort>(e.Column.SortMemberPath, out var sort)) return;
        await ViewModel.SortAsync(sort, e.Column.SortDirection == ListSortDirection.Ascending);
    }

    private void UpdateSortHeaders()
    {
        foreach (var column in InventoryGrid.Columns)
            column.SortDirection = column.SortMemberPath == ViewModel.SortColumn.ToString() ? ViewModel.SortDirection : null;
    }

    private void InventoryView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        CloseMenu();
        ManagementPagination.Arrange(InventoryPageControls, InventoryPageRange, e.NewSize.Width < 710);
    }
    private void Details_Click(object sender, RoutedEventArgs e)
    {
        if (TakeRow(sender) is { } row) OpenDetails(row);
    }

    private async void Reorder_Click(object sender, RoutedEventArgs e)
    {
        if (!InventoryService.CanManage || reorderDialogOpen || TakeRow(sender) is not { } row) return;
        reorderDialogOpen = true;
        try
        {
            var snapshot = await InventoryService.LoadReorderAsync(row.ProductId);
            if (!IsLoaded || !ViewModel.Rows.Contains(row)) return;
            var dialog = new InventoryReorderDialog(row, snapshot, Window.GetWindow(this));
            if (dialog.ShowDialog() == true && IsLoaded) await ViewModel.LoadAsync();
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("発注方式の読み込みに失敗しました: {0}", error);
            if (IsLoaded) F_OrderNotice.Show(Window.GetWindow(this), "発注方式設定", "設定を読み込めませんでした。DBの準備状態と接続を確認してください。", OrderNoticeKind.Error);
        }
        finally { reorderDialogOpen = false; }
    }

    private void OpenDetails(InventoryRowData row)
    {
        if (!InventoryService.CanView) return;
        var dialog = new InventoryDetailDialog(row, Window.GetWindow(this))
        {
            RefreshListAsync = async hidden =>
            {
                if (hidden) ViewModel.RemoveSelection([row.ProductId]);
                await ViewModel.LoadAsync();
            }
        };
        dialog.ShowDialog();
    }

    private void FileMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } anchor) OpenMenu(anchor, menu);
    }

    private void RowActions_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } anchor && InventoryService.CanView)
            OpenMenu(anchor, menu);
        e.Handled = true;
    }

    private void RowActions_Opening(object sender, ContextMenuEventArgs e)
    {
        RowActions_Click(sender, e); e.Handled = true;
    }

    private void OpenMenu(Button anchor, ContextMenu menu)
    {
        if (!anchor.IsLoaded || !anchor.IsVisible || Window.GetWindow(this)?.Content is not FrameworkElement client) return;
        menus.Open(menu, anchor, client);
    }

    private void CloseMenu() => menus.Close();
    private void RowAnchor_Unloaded(object sender, RoutedEventArgs e) => menus.InvalidateAnchor(sender);
    private void RowAnchor_Changed(object sender, DependencyPropertyChangedEventArgs e) => menus.InvalidateAnchor(sender);
    private InventoryRowData? TakeRow(object sender)
    {
        if (!InventoryService.CanView || sender is not MenuItem { IsEnabled: true, DataContext: InventoryRowData row }
            || !ViewModel.Rows.Contains(row)) return null;
        CloseMenu(); return row;
    }

    private async void Adjust_Click(object sender, RoutedEventArgs e)
    {
        if (TakeRow(sender) is not { } row || !InventoryService.CanMaintain(row)) return;
        if (new InventoryAdjustmentDialog(row, Window.GetWindow(this)).ShowDialog() == true)
            await ViewModel.LoadAsync();
    }
    private void SelectPage_Click(object sender, RoutedEventArgs e) => ViewModel.TogglePageSelection();
    private void InventoryView_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5 && ViewModel.CanReload) { _ = ViewModel.LoadAsync(); e.Handled = true; return; }
    }
    private async void HideRow_Click(object sender, RoutedEventArgs e)
    { if (TakeRow(sender) is { } row) await HideAsync([row]); }
    private async void HideSelected_Click(object sender, RoutedEventArgs e)
    {
        if (!InventoryService.CanView || !ViewModel.IsSelectionEnabled) return;
        if (!SelectionToolbar.ValidateHide("在庫", ViewModel.SelectedCount, ViewModel.SelectedRows.Count(InventoryService.CanMaintain))) return;
        if (ViewModel.CanHideSelected) await HideAsync(ViewModel.SelectedRows);
    }

    private async Task HideAsync(IReadOnlyList<InventoryRowData> rows)
    {
        if (rows.Count == 0 || !rows.All(InventoryService.CanMaintain)) return;
        var result = InventoryVisibilityFlow.Show(Window.GetWindow(this), rows);
        if (result.HasAttempted)
        {
            ViewModel.RemoveSelection(result.SuccessfulIds);
            await ViewModel.LoadAsync();
        }
    }
}
