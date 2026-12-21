using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public sealed class HiddenSelectionRow(HiddenHistoryRow record, bool canSelect) : INotifyPropertyChanged
{
    private bool selected;
    public HiddenHistoryRow Record { get; } = record;
    public bool CanSelect { get; } = canSelect;
    public string SelectionHint => CanSelect ? "復元対象に選択" : "この管理種別または状態は既存機能で復元できません";
    public bool IsSelected
    {
        get => selected;
        set { value &= CanSelect; if (selected == value) return; selected = value; PropertyChanged?.Invoke(this, new(nameof(IsSelected))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class HiddenDataPanel : UserControl
{
    private ManagementSearchState? searchConditions;
    public RelayCommand SortAscendingCommand { get; }
    public RelayCommand SortDescendingCommand { get; }

    private readonly DispatcherTimer searchTimer = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private IReadOnlyList<HiddenSelectionRow> allRows = [];
    private IReadOnlyList<HiddenSelectionRow> rows = [];
    private int page;
    private int version;
    private bool busy;
    private bool initialized;
    private bool synchronizing;
    private bool controlClick;
    private bool applyingDates;
    private bool openingDetail;
    private readonly HashSet<DatePicker> invalidDates = [];
    private string sortColumn = "Record.Timestamp";
    private ListSortDirection sortDirection = ListSortDirection.Descending;
    internal Action<int>? OpenOrder { get; set; }

    public HiddenDataPanel()
    {
        SortAscendingCommand = new RelayCommand(value => SetHistorySort(value as string, ListSortDirection.Ascending));
        SortDescendingCommand = new RelayCommand(value => SetHistorySort(value as string, ListSortDirection.Descending));
        InitializeComponent();
        ModuleBox.ItemsSource = new[] { "すべて" }.Concat(HiddenHistoryService.GetModules(AppSession.Role)).ToArray();
        ModuleBox.SelectedIndex = 0;
        OperationTabButton.Visibility = HistoryManagementService.GetModules(AppSession.Role).Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
        HiddenGrid.Columns[0].Visibility = HiddenHistoryService.CanRestoreAny ? Visibility.Visible : Visibility.Collapsed;
        SelectionToolbar.Visibility = Visibility.Collapsed;
        PageSizeBox.ItemsSource = new[] { 20, 50, 100 };
        PageSizeBox.SelectedIndex = 0;
        EligibilityBox.SelectedIndex = 0;

        searchConditions = HistorySearchConditions.Create(SearchBox, ModuleBox, EligibilityBox, ActorFilter,
            FromDate, ToDate, "復元可否", "非表示期間",
            () =>
            {
                FromDate.SelectedDate = ToDate.SelectedDate = null;
                FromDate.Text = ToDate.Text = "";
                invalidDates.Clear();
                HistoryListUi.MarkShortcut(DateShortcuts, null);
            },
            change =>
            {
                initialized = false;
                try { change(); }
                finally { initialized = true; }
                page = 0; _ = ReloadAsync();
            });
        ActiveFilterChips.ItemsSource = searchConditions.Chips;
        initialized = true;
        UpdateSortIndicators();
        searchTimer.Tick += async (_, _) => { searchTimer.Stop(); await ReloadAsync(); };
        Loaded += async (_, _) => { if (IsVisible) await ReloadAsync(); };
        Unloaded += (_, _) => { version++; searchTimer.Stop(); };
    }

    internal void ShowOrders(int? orderId)
    {
        initialized = false;
        ModuleBox.SelectedItem = "受注管理";
        SearchBox.Text = orderId is int id ? $"ORD-{id:000000}" : "";
        page = 0;
        initialized = true;
        if (IsLoaded) _ = ReloadAsync();
    }

    private int PageSize => PageSizeBox.SelectedItem is int count ? count : 20;
    private void ShowOperationTabClick(object sender, RoutedEventArgs e)
    {
        for (DependencyObject? current = this; current != null; current = VisualTreeHelper.GetParent(current))
            if (current is HistoryManagementView view) { view.ShowOperationTab(); return; }
    }
    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!initialized) return;
        searchConditions?.Refresh();
        page = 0;
        ClearSelection();
        searchTimer.Stop(); searchTimer.Start();
    }
    private void ClearSearchClick(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }
    private void ModuleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized) return;
        page = 0;
        _ = ReloadAsync();
    }
    private void PageSizeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized) return;
        page = 0;
        UpdatePage();
    }
    private void ReloadClick(object sender, RoutedEventArgs e) => _ = ReloadAsync();

    public async Task ReloadAsync()
    {
        if (!initialized) return;
        searchConditions?.Refresh();
        searchTimer.Stop();
        var request = ++version;
        busy = true;
        ClearSelection();
        RestoreButton.IsEnabled = false;
        FeedbackText.Text = "";
        try
        {
            var module = ModuleBox.SelectedItem as string ?? "すべて";
            var keyword = SearchBox.Text;
            var records = await HiddenHistoryService.ReadAsync(module, keyword);
            if (request != version) return;
            // Existing module services own the final permission and state checks.
            var allowed = await Task.Run(() => HiddenHistoryService.RestorableRows(records));
            if (request != version) return;
            allRows = records.Select(x => new HiddenSelectionRow(x, allowed.Contains((x.Module, x.Id)))).ToArray();
            ApplyFilters(resetPage: false);
        }
        catch (Exception error)
        {
            if (request != version) return;
            System.Diagnostics.Trace.TraceError("非表示データを取得できませんでした: {0}", error);
            allRows = rows = [];
            FeedbackText.Text = error is UnauthorizedAccessException ? error.Message : "非表示データを取得できませんでした。再読込してください。";
            EmptyState.Visibility = Visibility.Collapsed;
        }
        finally
        {
            if (request == version) { busy = false; UpdatePage(); }
        }
    }

    private void UpdatePage()
    {
        if (!initialized) return;
        page = Math.Clamp(page, 0, Math.Max(0, (rows.Count - 1) / PageSize));
        ClearSelection();
        HiddenGrid.ItemsSource = rows.Skip(page * PageSize).Take(PageSize).ToArray();
        EmptyState.Visibility = rows.Count == 0 && !busy && string.IsNullOrWhiteSpace(FeedbackText.Text)
            ? Visibility.Visible : Visibility.Collapsed;
        TotalText.Text = $"（{rows.Count:N0}件）";
        RangeText.Text = HistoryListUi.Range(rows.Count, page, PageSize);
        HistoryListUi.SetPages(PageButtons, page, rows.Count == 0 ? 0 : (rows.Count - 1) / PageSize + 1,
            target => { if (!busy) { page = target; UpdatePage(); } });
        PreviousButton.IsEnabled = !busy && page > 0;
        NextButton.IsEnabled = !busy && (page + 1) * PageSize < rows.Count;
        UpdateSelection();
    }

    private void ToggleFiltersClick(object sender, RoutedEventArgs e)
    {
        AdvancedFilters.Visibility = AdvancedFilters.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        UpdateFilterToggle();
    }

    private void UpdateFilterToggle()
    {
        var expanded = AdvancedFilters.Visibility == Visibility.Visible;
        FilterChevron.Text = expanded ? "⌃" : "⌄";
        ToggleFiltersButton.Background = (Brush)FindResource(expanded ? "ThemePaleBlue" : "OrderInput");
        ToggleFiltersButton.BorderBrush = (Brush)FindResource(expanded ? "ThemePrimary" : "OrderInputBorder");
    }

    private void FilterTextChanged(object sender, TextChangedEventArgs e)
    {
        if (initialized) ApplyFilters(resetPage: true);
    }

    private void FilterDateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is DatePicker picker) invalidDates.Remove(picker);
        if (!initialized || applyingDates) return;
        HistoryListUi.MarkShortcut(DateShortcuts, null);
        ApplyFilters(resetPage: true);
    }

    private void FilterDateInvalid(object? sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        if (sender is DatePicker picker) invalidDates.Add(picker);
        if (initialized) ApplyFilters(resetPage: true);
    }

    private void DateShortcutClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton button) return;
        applyingDates = true;
        (FromDate.SelectedDate, ToDate.SelectedDate) = HistoryListUi.DateRange(button.Tag as string, DateTime.Today);
        FromDate.Text = FromDate.SelectedDate?.ToShortDateString() ?? "";
        ToDate.Text = ToDate.SelectedDate?.ToShortDateString() ?? "";
        invalidDates.Clear();
        applyingDates = false;
        HistoryListUi.MarkShortcut(DateShortcuts, button);
        ApplyFilters(resetPage: true);
    }

    private void EligibilityChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized) ApplyFilters(resetPage: true);
    }

    private void ClearFiltersClick(object sender, RoutedEventArgs e)
    {
        initialized = false;
        ActorFilter.Clear();   SearchBox.Clear();
        ModuleBox.SelectedIndex = 0;
        FromDate.SelectedDate = null;
        ToDate.SelectedDate = null;
        FromDate.Text = ToDate.Text = "";
        invalidDates.Clear();
        HistoryListUi.MarkShortcut(DateShortcuts, null);
        EligibilityBox.SelectedIndex = 0;
        initialized = true;
        AdvancedFilters.Visibility = Visibility.Collapsed;
        UpdateFilterToggle();
        page = 0;
        _ = ReloadAsync();
    }

    private void ApplyFilters(bool resetPage)
    {
        searchConditions?.Refresh();
        var actor = ActorFilter.Text.Trim();
        var from = FromDate.SelectedDate?.Date;
        var to = ToDate.SelectedDate?.Date;
        var eligibility = EligibilityBox.SelectedIndex;
        var invalidRange = from.HasValue && to.HasValue && from.Value > to.Value;
        FeedbackText.Text = invalidDates.Count > 0 ? "日付を正しく入力してください。"
            : invalidRange ? "開始日は終了日以前の日付を指定してください。" : "";
        ClearConditionsButton.Visibility = actor.Length > 0 || from.HasValue || to.HasValue
            || invalidDates.Count > 0 || eligibility > 0 || ModuleBox.SelectedIndex > 0 || SearchBox.Text.Length > 0
            ? Visibility.Visible : Visibility.Collapsed;
        var filtered = allRows.Where(row =>
        {
            var record = row.Record;
            if (actor.Length > 0 && !record.ActorName.Contains(actor, StringComparison.CurrentCultureIgnoreCase)
                && !(record.ActorId is int id && (actor.Equals($"E-{id:0000}", StringComparison.OrdinalIgnoreCase) || actor == id.ToString()))) return false;
            var hiddenDate = record.HiddenAt?.ToOffset(TimeSpan.FromHours(9)).Date;
            if (from.HasValue && (!hiddenDate.HasValue || hiddenDate.Value < from.Value)) return false;
            if (to.HasValue && (!hiddenDate.HasValue || hiddenDate.Value > to.Value)) return false;
            if (eligibility == 1 && !row.CanSelect) return false;
            if (eligibility == 2 && row.CanSelect) return false;
            return true;
        });
        rows = invalidRange || invalidDates.Count > 0 ? [] : SortRows(filtered).ToArray();
        if (resetPage) page = 0;
        UpdatePage();
    }
    private void PreviousClick(object sender, RoutedEventArgs e) { page--; UpdatePage(); }
    private void NextClick(object sender, RoutedEventArgs e) { page++; UpdatePage(); }
    private void RowSelectionClick(object sender, RoutedEventArgs e) => SyncGridSelection();
    private void ClearSelectionClick(object sender, RoutedEventArgs e) => ClearSelection();
    private void SelectPageClick(object sender, RoutedEventArgs e)
    {
        SelectVisible(!VisibleRows.Where(row => row.CanSelect).All(row => row.IsSelected));
    }
    private void UpdateSelection()
    {
        if (!initialized) return;
        var onPage = VisibleRows.Where(x => x.CanSelect).ToArray();
        var count = onPage.Count(x => x.IsSelected);
        SelectedText.Text = $"{count:N0}件選択中";
        SelectedText.Visibility = SelectionToolbar.Visibility = RestoreButton.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RestoreButton.IsEnabled = !busy && count > 0;
        if (SelectPageBox == null) return;
        SelectPageBox.IsEnabled = !busy && onPage.Length > 0;
        SelectPageBox.IsChecked = count == 0 ? false : count == onPage.Length ? true : null;
    }

    private IEnumerable<HiddenSelectionRow> VisibleRows => HiddenGrid.Items.OfType<HiddenSelectionRow>();

    private void SelectVisible(bool selected)
    {
        if (busy) return;
        foreach (var row in VisibleRows) row.IsSelected = selected && row.CanSelect;
        SyncGridSelection();
    }

    internal void ClearHistorySelection() => ClearSelection();

    private void ClearSelection()
    {
        foreach (var row in VisibleRows) row.IsSelected = false;
        SyncGridSelection();
    }

    private void SyncGridSelection()
    {
        synchronizing = true;
        try
        {
            foreach (var row in HiddenGrid.SelectedItems.OfType<HiddenSelectionRow>().ToArray())
                if (!row.IsSelected) HiddenGrid.SelectedItems.Remove(row);
            foreach (var row in VisibleRows)
                if (row.IsSelected && !HiddenGrid.SelectedItems.Contains(row)) HiddenGrid.SelectedItems.Add(row);
        }
        finally { synchronizing = false; }
        UpdateSelection();
    }

    private void HiddenGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized || synchronizing || controlClick || !ReferenceEquals(e.OriginalSource, HiddenGrid)) return;
        foreach (var row in VisibleRows) row.IsSelected = row.CanSelect && HiddenGrid.SelectedItems.Contains(row);
        UpdateSelection();
    }

    private void HiddenGridMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(HiddenGrid, source) is not DataGridRow) return;
        if (FindAncestor<ButtonBase>(source) != null)
        {
            controlClick = true;
            _ = Dispatcher.InvokeAsync(() => { controlClick = false; SyncGridSelection(); }, DispatcherPriority.Input);
        }
        else if (e.ClickCount == 1 && FindAncestor<DataGridCell>(source) is { IsKeyboardFocusWithin: true, IsSelected: true })
            HiddenGrid.Focus();
    }

    private void HiddenGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source || FindAncestor<ButtonBase>(source) != null
            || ItemsControl.ContainerFromElement(HiddenGrid, source) is not DataGridRow { Item: HiddenSelectionRow row }) return;
        e.Handled = true;
        ShowDetail(row);
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        for (var current = source; current != null;
            current = current is FrameworkContentElement element ? element.Parent : VisualTreeHelper.GetParent(current))
            if (current is T match) return match;
        return null;
    }

    private void HiddenGridKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.A || Keyboard.Modifiers != ModifierKeys.Control || !HiddenGrid.IsKeyboardFocusWithin) return;
        e.Handled = true;
        SelectVisible(true);
    }

    private IEnumerable<HiddenSelectionRow> SortRows(IEnumerable<HiddenSelectionRow> source)
    {
        IComparable? Key(HiddenSelectionRow row) => sortColumn switch
        {
            "Record.Module" => row.Record.Module,
            "Record.Number" => row.Record.Number,
            "Record.Name" => row.Record.Name,
            "Record.ActorName" => row.Record.ActorName,
            "Record.OfficeName" => row.Record.OfficeName,
            _ => row.Record.HiddenAt
        };
        return (sortDirection == ListSortDirection.Descending ? source.OrderByDescending(Key) : source.OrderBy(Key))
            .ThenByDescending(row => row.Record.HiddenAt).ThenBy(row => row.Record.Module).ThenByDescending(row => row.Record.Id);
    }

    private void SetHistorySort(string? column, ListSortDirection direction)
    {
        if (string.IsNullOrEmpty(column) || !HiddenGrid.Columns.Any(item => item.CanUserSort && item.SortMemberPath == column)) return;
        sortColumn = column;
        sortDirection = direction;
        UpdateSortIndicators();
        ApplyFilters(resetPage: true);
    }

    private void HiddenGridSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        sortDirection = sortColumn == e.Column.SortMemberPath && sortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending : ListSortDirection.Ascending;
        sortColumn = e.Column.SortMemberPath;
        UpdateSortIndicators();
        ApplyFilters(resetPage: true);
    }

    private void UpdateSortIndicators()
    {
        foreach (var column in HiddenGrid.Columns)
            column.SortDirection = column.SortMemberPath == sortColumn ? sortDirection : null;
    }

    private async void RestoreClick(object sender, RoutedEventArgs e)
    {
        await RestoreAsync(VisibleRows.Where(x => x.IsSelected && x.CanSelect).Select(x => x.Record).ToArray(), Window.GetWindow(this));
    }

    private async Task RestoreAsync(HiddenHistoryRow[] selected, Window? owner)
    {
        if (selected.Length == 0 || busy || !HiddenHistoryService.CanRestoreAny) return;
        var restorable = await Task.Run(() => HiddenHistoryService.RestorableRows(selected));
        if (selected.Any(row => !restorable.Contains((row.Module, row.Id))))
        {
            FeedbackText.Text = "選択したデータを復元する権限がないか、復元できる状態ではありません。再読込してください。";
            return;
        }
        if (!F_OrderNotice.Confirm(owner, "選択したデータを復元しますか？",
                $"選択した{selected.Length:N0}件を復元しますか？", "復元する", "キャンセル")) return;
        busy = true; RestoreButton.IsEnabled = false;
        var succeeded = 0;
        var failures = new List<string>();
        var orderIds = selected.Where(x => x.Module == "受注管理").Select(x => x.Id).ToArray();
        if (orderIds.Length > 0)
        {
            // Reuse the existing reason-required bulk order restore dialog and its transaction handling.
            var dialog = new F_OrderHide(orderIds, restore: true) { Owner = owner };
            dialog.ShowDialog();
            if (!dialog.HasAttempted) { busy = false; UpdateSelection(); return; }
            succeeded += dialog.SuccessfulOrderIds.Count;
            if (succeeded < orderIds.Length) failures.Add($"受注 {orderIds.Length - succeeded:N0}件を復元できませんでした。");
        }
        foreach (var record in selected.Where(x => x.Module != "受注管理"))
        {
            var result = await Task.Run(() => HiddenHistoryService.Restore(record));
            if (result.Succeeded) succeeded++;
            else failures.Add($"{record.Number}: {result.Message}");
        }
        busy = false;
        await ReloadAsync();
        FeedbackText.Foreground = (System.Windows.Media.Brush)FindResource(
            failures.Count == 0 ? "ThemePrimary" : "ThemeDangerText");
        FeedbackText.Text = failures.Count == 0 ? $"{succeeded:N0}件を復元しました。" :
            $"{succeeded:N0}件を復元しました。{failures.Count:N0}件は復元できませんでした。\n{string.Join("\n", failures.Take(5))}";
    }

    private void DetailClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is HiddenSelectionRow row) ShowDetail(row);
        e.Handled = true;
    }

    private async void ShowDetail(HiddenSelectionRow selection)
    {
        if (openingDetail || busy) return;
        openingDetail = true;
        try { await ShowDetailAsync(selection); }
        finally { openingDetail = false; }
    }

    private async Task ShowDetailAsync(HiddenSelectionRow selection)
    {
        if (Window.GetWindow(this) is not { } owner) return;
        var actorIdAtOpen = AppSession.Employee?.EmId;
        var row = selection.Record;
        var related = new List<(string, string)>();
        Window WithRelated(Window window, params (string Label, string Value)[] fields)
        {
            related.AddRange(fields);
            return window;
        }
        OrderDetailView? order = null;
        var canOpenOrder = false;
        var canRestore = false;
        Window? targetDialog = null;
        try
        {
            using var db = new SalesManagementContext();
            var actor = await HistoryManagementService.GetAuthorizedViewerAsync(db, default, allowLogistics: true);
            var admin = actor.Po.PoName == "管理者";
            var authorizedRows = await HiddenHistoryService.ReadAsync(row.Module, row.Number);
            var current = authorizedRows.SingleOrDefault(item => item.Id == row.Id);
            if (current == null) return;
            row = current;
            canRestore = selection.CanSelect && await Task.Run(() => HiddenHistoryService.RestorableRows([row]).Contains((row.Module, row.Id)));
            try
            {
                if (row.Module == "受注管理")
                {
                    var target = await db.TOrders.AsNoTracking().Where(x => x.OrId == row.Id && (admin || x.SoId == actor.SoId))
                        .Select(x => new { x.OrDate, x.OrDeliveryDate, x.So.SoName }).SingleOrDefaultAsync();
                    if (target != null)
                    {
                        related.Add(("受注日", target.OrDate.ToString("yyyy/MM/dd")));
                        related.Add(("納品希望日", target.OrDeliveryDate?.ToString("yyyy/MM/dd") ?? "未記録"));
                        related.Add(("対象データの営業所", target.SoName));
                        canOpenOrder = OpenOrder != null;
                    }
                }
                if (row.Module == "注文管理")
                {
                    order = await new ChumonManagementViewModel(loadOnCreate: false).GetDetailsAsync(row.Id);
                    if (order != null)
                    {
                        related.Add(("関連受注番号", order.RelatedOrderNumber));
                        related.Add(("注文状態", order.State));
                        related.Add(("受付営業所", order.OfficeName));
                    }
                }
                if (row.Module == "在庫管理" && admin)
                {
                    var stock = await db.TStocks.AsNoTracking().Where(x => x.StId == row.Id && x.StFlag == 2)
                        .Select(x => new { x.PrId, x.Pr.PrName, x.StQuantity }).SingleOrDefaultAsync();
                    if (stock != null)
                    {
                        related.Add(("商品ID", stock.PrId.ToString()));
                        related.Add(("現在庫数", stock.StQuantity.ToString("N0")));
                        targetDialog = new HiddenStockDetailWindow(owner, row.Number, stock.PrName, stock.PrId, stock.StQuantity);
                    }
                }
                targetDialog ??= row.Module switch
                {
                    "発注管理" => await Task.Run(() => PurchaseOrderService.LoadDetail(row.Id)) is { } purchase
                        ? WithRelated(new F_HattyuDetail(purchase, readOnly: true), ("発注日", purchase.Order.OrderDate.ToString("yyyy/MM/dd")),
                            ("明細件数", purchase.Lines.Count.ToString("N0"))) : null,
                    "入庫管理" => await Task.Run(() => WarehousingService.LoadDetail(row.Id)) is { } receipt
                        ? WithRelated(new F_WarehouseMovementDetail(receipt, readOnly: true), ("関連発注番号", receipt.Record.ReferenceCode),
                            ("入庫日", receipt.Record.MovementDateText)) : null,
                    "出庫管理" => await Task.Run(() => OutboundService.LoadDetail(row.Id)) is { } outbound
                        ? WithRelated(new OutboundDetailWindow(outbound, readOnly: true), ("関連伝票番号", outbound.Record.ReferenceCode),
                            ("出庫日", outbound.Record.MovementDateText)) : null,
                    "入荷管理" => await Task.Run(() => ArrivalService.LoadDetail(row.Id)) is { } arrival
                        ? WithRelated(new F_ArrivalDetail(arrival, readOnly: true), ("注文番号", arrival.Arrival.OrderCode),
                            ("入荷日", arrival.Arrival.ArrivalDateText)) : null,
                    "出荷管理" => await Task.Run(() => ShipmentService.LoadDetail(row.Id)) is { } shipment
                        ? WithRelated(new F_ShipmentDetail(shipment, readOnly: true), ("注文番号", shipment.Shipment.OrderCode),
                            ("出荷確定日", shipment.Shipment.ConfirmedDateText)) : null,
                    "売上管理" => await Task.Run(() => SalesService.GetDetail(row.Id)) is { } sale
                        ? WithRelated(new F_SaleDetail(sale, canHide: false, owner), ("売上日", sale.Sale.SaleDate.ToString("yyyy/MM/dd")),
                            ("対象データの営業所", sale.Sale.OfficeName)) : null,
                    "顧客管理" => await Task.Run(() => CustomerService.ReadDetail(row.Id)) is { } customer
                        ? WithRelated(new CustomerDetailDialog(customer, canEdit: false, owner), ("担当営業所", customer.OfficeName)) : null,
                    "商品管理" => await Task.Run(() => ProductService.ReadDetail(row.Id)) is { } product
                        ? WithRelated(new ProductDetailDialog(product, canEdit: false, owner), ("メーカー", product.Maker),
                            ("分類", product.Classification)) : null,
                    "社員管理" when admin => await Task.Run(() => EmployeeService.GetDetail(row.Id)) is { } employee
                        ? WithRelated(new EmployeeDetailDialog(employee, canManage: false, owner), ("対象社員の所属営業所", employee.Employee.OfficeName),
                            ("役職", employee.Employee.RoleLabel)) : null,
                    _ => null
                };
            }
            catch (UnauthorizedAccessException) { }
        }
        catch (UnauthorizedAccessException) { return; }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("非表示データの詳細を取得できませんでした: {0}", error);
            FeedbackText.Text = "詳細を取得できませんでした。再読込してください。";
            targetDialog?.Close();
            return;
        }
        if (!IsVisible || !owner.IsVisible || AppSession.Employee?.EmId != actorIdAtOpen) { targetDialog?.Close(); return; }
        var dialog = new HiddenRecordDetailWindow(owner, row, canRestore, related,
            canOpenOrder || order != null || targetDialog != null);
        if (dialog.ShowDialog() != true) { targetDialog?.Close(); return; }
        if (AppSession.Employee?.EmId != actorIdAtOpen) { targetDialog?.Close(); return; }
        if (dialog.RestoreRequested && canRestore)
        {
            targetDialog?.Close();
            await RestoreAsync([row], owner);
            return;
        }
        if (order != null)
            new OrderDetailDialog(order, new ChumonManagementViewModel(loadOnCreate: false),
                new OrderManagementRow { OrderId = row.Id, State = order.State }, owner, readOnly: true).ShowDialog();
        else if (canOpenOrder) OpenOrder?.Invoke(row.Id);
        else if (targetDialog != null)
        {
            targetDialog.Owner = owner;
            targetDialog.ShowDialog();
        }
    }
}
