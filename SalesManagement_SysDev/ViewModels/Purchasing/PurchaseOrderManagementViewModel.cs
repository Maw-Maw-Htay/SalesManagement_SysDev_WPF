using System.Collections.ObjectModel;
using System.Globalization;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

public sealed class PurchaseOrderRow : ViewModelBase
{
    private bool isSelected;
    public PurchaseOrderRecord Data { get; }
    public string Code => Data.Code;
    public string OrderDateText => Data.OrderDate.ToString("yyyy/MM/dd");
    public string MakerName => Data.MakerName;
    public string EmployeeName => Data.EmployeeName;
    public string ProductLineCountText => $"{Data.ProductLineCount:N0} 行";
    public string OrderedQuantityText => Data.OrderedQuantity.ToString("N0", CultureInfo.CurrentCulture);
    public string ReceivedQuantityText => Data.ReceivedQuantity.ToString("N0", CultureInfo.CurrentCulture);
    public string RemainingQuantityText => Data.RemainingQuantity.ToString("N0", CultureInfo.CurrentCulture);
    public string ProgressLabel => Data.ReceivingLabel switch
    {
        "入庫済" => "入庫完了",
        "棚入れ待ち" => "入庫待ち",
        "数量超過" or "数量要確認" or "明細なし" => "要確認",
        var label => label
    };
    public string ManagementLabel => Data.ManagementLabel;
    public Brush ProgressBackground => ProgressLabel switch
    {
        "入庫完了" => AppTheme.SuccessSurface,
        "一部入庫" => (Brush)System.Windows.Application.Current.FindResource("ThemeOrderEntryHighlight"),
        "入庫待ち" or "要確認" => AppTheme.WarningSurface,
        "—" => Brushes.Transparent,
        _ => AppTheme.Subtle
    };
    public Brush ProgressForeground => ProgressLabel switch
    {
        "入庫完了" => AppTheme.SuccessText,
        "一部入庫" => AppTheme.Primary,
        "入庫待ち" or "要確認" => AppTheme.WarningText,
        _ => AppTheme.SecondaryText
    };
    public Brush ManagementBackground => ManagementLabel switch
    {
        "表示中" => AppTheme.SuccessSurface,
        "非表示" => AppTheme.DangerSurface,
        _ => AppTheme.WarningSurface
    };
    public Brush ManagementForeground => ManagementLabel switch
    {
        "表示中" => AppTheme.SuccessText,
        "非表示" => AppTheme.DangerText,
        _ => AppTheme.WarningText
    };
    public bool IsSelectable => PurchaseOrderService.CanHide && Data.ManagementFlag == PurchaseOrderService.ActiveFlag;
    public bool CanUpdateOrConfirm => IsSelectable && Data.IsUnconfirmed;
    public bool CanPrint => PurchaseOrderService.CanView && Data.IsConfirmed;
    public bool IsSelected
    {
        get => isSelected;
        set { if (Set(ref isSelected, value)) SelectionChanged?.Invoke(this, value); }
    }

    internal Action<PurchaseOrderRow, bool>? SelectionChanged { get; set; }
    internal void SetSelectedFromViewModel(bool value) => Set(ref isSelected, value, nameof(IsSelected));
    public PurchaseOrderRow(PurchaseOrderRecord data) => Data = data;
}

public sealed partial class PurchaseOrderManagementViewModel : ViewModelBase, IDisposable
{
    private readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private IReadOnlyList<PurchaseOrderRecord> source = [];
    private IReadOnlyList<PurchaseOrderRecord> matches = [];
    private IReadOnlyList<PurchaseMakerOption> makers = [];
    private IReadOnlyList<PurchaseEmployeeOption> employees = [];
    private PurchaseOrderSummary summary = new(0, 0, 0);
    private PurchaseManagementTab activeTab = PurchaseManagementTab.Unconfirmed;
    private PurchaseProgressFilter selectedProgress;
    private PurchaseOrderRow? selectedRow;
    private string keyword = "", orderCode = "", productFilter = "", feedback = "", searchError = "", dateInputError = "";
    private PurchaseProgressFilter progressTab;
    private int page = 1, pageSize = 20;
    private Func<PurchaseOrderRecord, IComparable>? sortKey;
    private bool sortDescending, searchPending;
    private DateTime? startDate, endDate;
    private int makerSelection, employeeSelection, searchRevision;
    private bool filtersExpanded = true, isLoading, isBusy, isDisposed;

    public IReadOnlyList<PurchaseOrderRow> Rows { get; private set; } = [];
    public IReadOnlyList<PurchaseMakerOption> MakerOptions => [new(0, "すべて"), .. makers];
    public IReadOnlyList<PurchaseEmployeeOption> EmployeeOptions => [new(0, "すべて"), .. employees];
    public IReadOnlyList<PurchaseProgressOption> ProgressOptions { get; } =
    [
        new(PurchaseProgressFilter.All, "すべて"),
        new(PurchaseProgressFilter.Waiting, "入庫待ち"),
        new(PurchaseProgressFilter.Partial, "一部入庫"),
        new(PurchaseProgressFilter.Received, "入庫完了"),
        new(PurchaseProgressFilter.Review, "要確認")
    ];
    public string Keyword { get => keyword; set { if (Set(ref keyword, value ?? "")) ScheduleSearch(); } }
    public string OrderCode { get => orderCode; set { if (Set(ref orderCode, value)) ScheduleSearch(); } }
    public string ProductFilter { get => productFilter; set { if (Set(ref productFilter, value)) ScheduleSearch(); } }
    public DateTime? StartDate { get => startDate; set { if (Set(ref startDate, value?.Date)) ScheduleSearch(); } }
    public DateTime? EndDate { get => endDate; set { if (Set(ref endDate, value?.Date)) ScheduleSearch(); } }
    public int MakerSelection { get => makerSelection; set { if (Set(ref makerSelection, value)) ScheduleSearch(); } }
    public int EmployeeSelection { get => employeeSelection; set { if (Set(ref employeeSelection, value)) ScheduleSearch(); } }
    public PurchaseProgressFilter SelectedProgress { get => selectedProgress; set { if (Set(ref selectedProgress, value)) ScheduleSearch(); } }
    public string Feedback { get => feedback; private set => Set(ref feedback, value); }
    public string SearchError { get => searchError; private set { if (Set(ref searchError, value)) Notify(nameof(ShowSearchError)); } }
    public bool ShowSearchError => !string.IsNullOrWhiteSpace(SearchError);
    public PurchaseManagementTab ActiveTab { get => activeTab; private set { if (Set(ref activeTab, value)) NotifyTabCounts(); } }
    public PurchaseOrderRow? SelectedRow { get => selectedRow; private set { if (Set(ref selectedRow, value)) NotifySelection(); } }
    public bool IsFiltersExpanded { get => filtersExpanded; set { if (Set(ref filtersExpanded, value)) Notify(nameof(FiltersToggleLabel)); } }
    public string FiltersToggleLabel => IsFiltersExpanded ? "詳細条件を折りたたむ" : "詳細条件を展開";
    public bool IsLoading { get => isLoading; private set { if (Set(ref isLoading, value)) NotifyActions(); } }
    public bool IsBusy { get => isBusy; private set { if (Set(ref isBusy, value)) NotifyActions(); } }
    public bool CanReload => !IsLoading && !IsBusy;
    public bool CanRegister => PurchaseOrderService.CanRegister && !IsLoading && !IsBusy;
    public bool CanAssignOffice => PurchaseOrderService.CanAssignOffice;
    private bool CanOperateOnSelectedOrder => !IsLoading && !IsBusy && !searchPending
        && ActiveTab != PurchaseManagementTab.Hidden && SelectedRow is { IsSelectable: true };
    public bool CanHide => PurchaseOrderService.CanHide && CanOperateOnSelectedOrder;
    public bool CanConfirmSelected => PurchaseOrderService.CanView && CanOperateOnSelectedOrder
        && SelectedRow?.Data is { WarehouseFlag: 0, HasLinkedReceipt: false };
    public bool CanRequestConfirm => !IsLoading && !IsBusy && !searchPending && PurchaseOrderService.CanView && ActiveTab is PurchaseManagementTab.All or PurchaseManagementTab.Visible or PurchaseManagementTab.Unconfirmed;
    public bool CanBulkConfirm => CanRequestConfirm
        && Rows.Any(row => row.IsSelected && row.IsSelectable && row.Data.IsUnconfirmed);
    public bool CanRequestHide => !IsLoading && !IsBusy && !searchPending && PurchaseOrderService.CanHide;
    public bool CanBulkHide => CanRequestHide
        && Rows.Any(row => row.IsSelected && row.IsSelectable);
    public bool CanClearSelection => SelectedRow != null;
    public string SelectionText => SelectedRow == null ? "選択なし" : $"選択 {Rows.Count(x => x.IsSelected):N0} 件";
    public bool? PageSelection => !Rows.Any(x => x.IsSelected) ? false
        : Rows.All(x => !x.IsSelectable || x.IsSelected) ? true : null;
    public bool CanSelectPage => Rows.Any(x => x.IsSelectable);

    public void SelectPage(bool selected)
    {
        foreach (var row in Rows) row.SetSelectedFromViewModel(selected && row.IsSelectable);
        SelectedRow = Rows.FirstOrDefault(x => x.IsSelected);
        NotifySelection();
    }
    public bool CanViewHidden => PurchaseOrderService.CanViewHidden;
    public int TotalCount => VisibleCount;
    public int UnconfirmedCount => source.Count(x => x.ManagementFlag == PurchaseOrderService.ActiveFlag && x.IsUnconfirmed);
    public int ConfirmedCount => source.Count(x => x.ManagementFlag == PurchaseOrderService.ActiveFlag && x.IsConfirmed);
    public int VisibleCount => source.Count(x => x.ManagementFlag == PurchaseOrderService.ActiveFlag);
    public int HiddenCount => CanViewHidden ? source.Count(x => x.ManagementFlag == PurchaseOrderService.HiddenFlag) : 0;
    public int WaitingCount => source.Count(x => x.ManagementFlag == PurchaseOrderService.ActiveFlag && x.IsOutstanding);
    public int PartialCount => CountProgress(PurchaseReceiptStatus.Partial);
    public int ReceivedCount => CountProgress(PurchaseReceiptStatus.Received);
    public string CountText => $"{matches.Count:N0} 件 / 全 {CurrentTabCount:N0} 件";
    public string PageText => matches.Count == 0 ? "0 件" : $"{(Page - 1) * PageSize + 1:N0}～{(Page - 1) * PageSize + Rows.Count:N0} 件 / 全 {matches.Count:N0} 件";
    public IReadOnlyList<int> PageSizes { get; } = [20, 50, 100];
    public int PageSize { get => pageSize; set { if (PageSizes.Contains(value) && Set(ref pageSize, value)) ShowPage(1); } }
    public int Page => page;
    public int PageCount => matches.Count == 0 ? 1 : (matches.Count - 1) / PageSize + 1;
    public bool CanPrevious => Page > 1 && !searchPending && !IsLoading;
    public bool CanNext => Page < PageCount && !searchPending && !IsLoading;
    public bool CanExport => matches.Count > 0 && !searchPending && !IsLoading && !IsBusy && PurchaseOrderService.CanView;
    public IReadOnlyList<PurchaseOrderRecord> ExportRows => CanExport ? matches : [];
    public string AllTabText => $"すべて　{TotalCount:N0}";
    public string VisibleTabText => $"表示中　{VisibleCount:N0}";
    public string HiddenTabText => $"非表示　{HiddenCount:N0}";
    public string SummaryScope => "全期間・表示中発注（管理者／物流担当の全社範囲）";
    public string TotalSummaryText => $"{summary.Total:N0} 件";
    public string OutstandingSummaryText => $"{summary.Outstanding:N0} 件";
    public string FullyReceivedSummaryText => $"{summary.FullyReceived:N0} 件";
    public string EmptyTitle => ShowSearchError ? "検索条件を確認してください" : "発注データがありません";
    public string EmptyDescription => ShowSearchError ? SearchError : "発注登録を行うか、検索条件を変更してください。";
    public bool IsEmpty => Rows.Count == 0;
    public bool ShowEmptyState => !IsLoading && IsEmpty;
    public bool HasConditions => !string.IsNullOrWhiteSpace(Keyword) || StartDate.HasValue || EndDate.HasValue
        || MakerSelection > 0 || EmployeeSelection > 0 || SelectedProgress != PurchaseProgressFilter.All
        || !string.IsNullOrWhiteSpace(OrderCode) || !string.IsNullOrWhiteSpace(ProductFilter) || dateInputError.Length > 0;
    private int CurrentTabCount => ActiveTab switch
    {
        PurchaseManagementTab.Unconfirmed => UnconfirmedCount,
        PurchaseManagementTab.Confirmed => ConfirmedCount,
        PurchaseManagementTab.Visible => progressTab switch
        {
            PurchaseProgressFilter.Waiting => WaitingCount,
            PurchaseProgressFilter.Partial => PartialCount,
            PurchaseProgressFilter.Received => ReceivedCount,
            _ => VisibleCount
        },
        PurchaseManagementTab.Hidden => HiddenCount,
        _ => TotalCount
    };

    public PurchaseOrderManagementViewModel()
        : this(loadOnCreate: true)
    {
    }

    internal PurchaseOrderManagementViewModel(bool loadOnCreate)
    {
        debounce.Tick += async (_, _) => { debounce.Stop(); await ApplyFiltersAsync(); };
        if (loadOnCreate) _ = LoadAsync();
    }

    public async Task LoadAsync()
    {
        if (IsLoading || IsBusy || isDisposed) return;
        IsLoading = true;
        Feedback = "発注一覧を読み込んでいます…";
        try
        {
            var directory = await Task.Run(PurchaseOrderService.Load);
            source = directory.Orders;
            makers = directory.Makers;
            employees = directory.Employees;
            summary = directory.Summary;
            Notify(nameof(MakerOptions)); Notify(nameof(EmployeeOptions));
            Notify(nameof(TotalSummaryText)); Notify(nameof(OutstandingSummaryText));
            Notify(nameof(FullyReceivedSummaryText)); Notify(nameof(SummaryScope));
            NotifyTabCounts();
            Feedback = source.Count == 0 ? "表示できる発注はありません。" : "";
            await ApplyFiltersAsync();
        }
        catch (UnauthorizedAccessException ex)
        {
            source = []; ClearResults(); Feedback = ex.Message; NotifyTabCounts();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Purchase order load failed: {ex}");
            source = []; ClearResults(); Feedback = "発注一覧を読み込めませんでした。LocalDB の起動状態とデータベース接続を確認してください。";
            NotifyTabCounts();
        }
        finally { IsLoading = false; NotifyEmptyState(); }
    }

    public void SelectTab(PurchaseManagementTab tab, PurchaseProgressFilter progress = PurchaseProgressFilter.All)
    {
        if (tab == PurchaseManagementTab.Hidden && !CanViewHidden) return;
        progressTab = progress;
        ActiveTab = tab;
        _ = ApplyFiltersAsync();
    }

    public void ToggleFilters() => IsFiltersExpanded = !IsFiltersExpanded;

    public void ClearConditions()
    {
        debounce.Stop();
        Keyword = ""; StartDate = null; EndDate = null; MakerSelection = 0;
        EmployeeSelection = 0; SelectedProgress = PurchaseProgressFilter.All; OrderCode = ""; ProductFilter = "";
        dateInputError = "";
        debounce.Stop();
        _ = ApplyFiltersAsync();
    }

    protected override ManagementSearchState CreateSearchUi() => new(() => Keyword, ClearConditions, BatchSearchUpdates,
        SearchCondition.Text("発注番号", () => OrderCode, () => OrderCode = ""),
        SearchCondition.Text("商品", () => ProductFilter, () => ProductFilter = ""),
        SearchCondition.Dates("発注日", () => StartDate, () => EndDate, () => { StartDate = EndDate = null; }),
        SearchCondition.Choice("仕入先", () => MakerSelection > 0,
            () => makers.FirstOrDefault(option => option.Id == MakerSelection)?.Name, () => MakerSelection = 0),
        SearchCondition.Choice("担当社員", () => EmployeeSelection > 0,
            () => employees.FirstOrDefault(option => option.Id == EmployeeSelection)?.Name, () => EmployeeSelection = 0),
        SearchCondition.Choice("入庫状況", () => SelectedProgress != PurchaseProgressFilter.All,
            () => ProgressOptions.FirstOrDefault(option => option.Value == SelectedProgress)?.Name,
            () => SelectedProgress = PurchaseProgressFilter.All));

    public void SetDateInputError(string message)
    {
        dateInputError = message;
        ScheduleSearch();
    }

    public void ClearSelection()
    {
        foreach (var row in Rows.Where(x => x.IsSelected)) row.SetSelectedFromViewModel(false);
        SelectedRow = null;
    }

    public void SelectOnly(PurchaseOrderRow row)
    {
        if (!row.IsSelectable) return;
        foreach (var other in Rows.Where(x => !ReferenceEquals(x, row) && x.IsSelected))
            other.SetSelectedFromViewModel(false);
        row.SetSelectedFromViewModel(true);
        SelectedRow = row;
    }

    public async Task<PurchaseOperationResult> HideAsync(PurchaseOrderRow row, string reason)
    {
        if (!CanHide || !ReferenceEquals(SelectedRow, row))
            return new(false, null, "非表示にできる発注を1件選択してください。");
        IsBusy = true;
        try
        {
            var result = await Task.Run(() => PurchaseOrderService.Hide(AppSession.Employee!.EmId, row.Data.Id, reason));
            if (result.Succeeded)
            {
                ClearSelection();
                await ReloadCoreAsync();
            }
            return result;
        }
        finally { IsBusy = false; }
    }

    private void ScheduleSearch()
    {
        if (DeferSearch(ScheduleSearch)) return;
        Interlocked.Increment(ref searchRevision);
        searchPending = true;
        Notify(nameof(HasConditions));
        NotifyPaging();
        debounce.Stop();
        if (!isDisposed) debounce.Start();
    }

    private async Task ApplyFiltersAsync()
    {
        debounce.Stop();
        var revision = Interlocked.Increment(ref searchRevision);
        searchPending = true;
        NotifyPaging();
        var criteria = new PurchaseOrderSearchCriteria(Keyword, StartDate, EndDate,
            MakerSelection > 0 ? MakerSelection : null,
            EmployeeSelection > 0 ? EmployeeSelection : null, SelectedProgress)
            { OrderCode = OrderCode, Product = ProductFilter };
        var tab = ActiveTab;
        var tabProgress = progressTab;
        SearchError = dateInputError.Length > 0 ? dateInputError : PurchaseOrderFilter.Validate(criteria) ?? "";
        if (SearchError.Length > 0)
        {
            if (revision == Volatile.Read(ref searchRevision))
            {
                searchPending = false;
                ClearResults();
            }
            NotifyCounts(); NotifyEmptyState();
            return;
        }

        try
        {
            IReadOnlySet<int>? productOrderIds = null;
            IReadOnlySet<int>? advancedProductOrders = null;
            if (!string.IsNullOrWhiteSpace(criteria.Keyword))
                productOrderIds = await Task.Run(() => PurchaseOrderService.FindProductOrderIds(criteria.Keyword));
            if (!string.IsNullOrWhiteSpace(criteria.Product))
                advancedProductOrders = string.Equals(criteria.Product.Trim(), criteria.Keyword.Trim(), StringComparison.OrdinalIgnoreCase)
                    ? productOrderIds : await Task.Run(() => PurchaseOrderService.FindProductOrderIds(criteria.Product));
            if (revision != Volatile.Read(ref searchRevision) || isDisposed) return;
            var filtered = source.Where(x => x.ManagementFlag == PurchaseOrderService.ActiveFlag
                && PurchaseOrderFilter.Matches(x, criteria, tab,
                CanViewHidden, productOrderIds, advancedProductOrders)
                && PurchaseOrderFilter.MatchesProgress(x, tabProgress));
            matches = (sortKey == null ? filtered : sortDescending ? filtered.OrderByDescending(sortKey) : filtered.OrderBy(sortKey)).ToArray();
            SearchError = "";
            ShowPage(1);
        }
        catch (Exception ex)
        {
            if (revision != Volatile.Read(ref searchRevision) || isDisposed) return;
            System.Diagnostics.Debug.WriteLine($"Purchase order search failed: {ex}");
            SearchError = ex is UnauthorizedAccessException ? ex.Message : "発注を検索できませんでした。データベースの接続状態を確認してください。";
            ClearResults();
        }
        finally
        {
            if (revision == Volatile.Read(ref searchRevision)) { searchPending = false; NotifyPaging(); }
        }
    }

    private int CountProgress(PurchaseReceiptStatus status) => source.Count(x =>
        x.ManagementFlag == PurchaseOrderService.ActiveFlag && x.ReceiptStatus == status);

    public void GoToPage(int requested)
    {
        if (!searchPending && !IsLoading && requested >= 1 && requested <= PageCount && requested != Page)
            ShowPage(requested);
    }

    public void Sort(Func<PurchaseOrderRecord, IComparable> key, ListSortDirection direction)
    {
        sortKey = key;
        sortDescending = direction == ListSortDirection.Descending;
        _ = ApplyFiltersAsync();
    }

    private void ShowPage(int requested)
    {
        var selectedId = SelectedRow?.Data.Id;
        ClearSelection();
        page = Math.Clamp(requested, 1, PageCount);
        // Let the grid observe only completed page snapshots, never a page being rebuilt.
        Rows = matches.Skip((page - 1) * PageSize).Take(PageSize)
            .Select(record => new PurchaseOrderRow(record) { SelectionChanged = OnSelectionChanged }).ToArray();
        if (Rows.FirstOrDefault(x => x.Data.Id == selectedId && x.IsSelectable) is { } selected) SelectOnly(selected);
        Notify(nameof(Rows));
        Notify(nameof(CanSelectPage));
        NotifySelection();
        NotifyCounts(); NotifyEmptyState(); NotifyPaging();
    }

    private void ClearResults()
    {
        matches = [];
        ShowPage(1);
    }

    private void NotifyPaging()
    {
        Notify(nameof(Page)); Notify(nameof(PageCount)); Notify(nameof(PageText));
        Notify(nameof(CanNext)); Notify(nameof(CanPrevious)); Notify(nameof(CanExport));
        Notify(nameof(CanHide)); Notify(nameof(CanConfirmSelected));
        Notify(nameof(CanRequestHide)); Notify(nameof(CanRequestConfirm)); Notify(nameof(CanBulkHide)); Notify(nameof(CanBulkConfirm));
    }

    private async Task ReloadCoreAsync()
    {
        IsLoading = true;
        Feedback = "発注一覧を更新しています…";
        try
        {
            var directory = await Task.Run(PurchaseOrderService.Load);
            source = directory.Orders;
            makers = directory.Makers; employees = directory.Employees; summary = directory.Summary;
            Notify(nameof(MakerOptions)); Notify(nameof(EmployeeOptions));
            Notify(nameof(TotalSummaryText)); Notify(nameof(OutstandingSummaryText));
            Notify(nameof(FullyReceivedSummaryText)); Notify(nameof(SummaryScope));
            NotifyTabCounts(); Feedback = "";
            await ApplyFiltersAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Purchase order refresh failed: {ex}");
            Feedback = "発注一覧を更新できませんでした。データベースの接続状態を確認してください。";
        }
        finally { IsLoading = false; NotifyEmptyState(); }
    }

    private void OnSelectionChanged(PurchaseOrderRow row, bool selected)
    {
        if (selected)
        {
            if (!row.IsSelectable) { row.SetSelectedFromViewModel(false); return; }
            SelectedRow = row;
        }
        else if (ReferenceEquals(SelectedRow, row)) SelectedRow = Rows.FirstOrDefault(x => x.IsSelected);
        NotifySelection();
    }

    private void NotifyTabCounts()
    {
        Notify(nameof(UnconfirmedCount)); Notify(nameof(ConfirmedCount));
        Notify(nameof(TotalCount)); Notify(nameof(VisibleCount)); Notify(nameof(HiddenCount));
        Notify(nameof(WaitingCount)); Notify(nameof(PartialCount)); Notify(nameof(ReceivedCount));
        Notify(nameof(AllTabText)); Notify(nameof(VisibleTabText)); Notify(nameof(HiddenTabText));
        Notify(nameof(CountText)); Notify(nameof(CanHide)); Notify(nameof(CanConfirmSelected)); NotifyEmptyState();
    }

    private void NotifyCounts() { Notify(nameof(CountText)); Notify(nameof(IsEmpty)); }
    private void NotifyEmptyState() { Notify(nameof(EmptyTitle)); Notify(nameof(EmptyDescription)); Notify(nameof(ShowEmptyState)); }
    private void NotifySelection()
    {
        Notify(nameof(CanBulkConfirm)); Notify(nameof(CanBulkHide));
        Notify(nameof(PageSelection));
        Notify(nameof(SelectedRow)); Notify(nameof(CanHide)); Notify(nameof(CanConfirmSelected)); Notify(nameof(CanClearSelection)); Notify(nameof(SelectionText));
    }
    private void NotifyActions()
    {
        Notify(nameof(CanBulkConfirm)); Notify(nameof(CanBulkHide));
        Notify(nameof(CanReload)); Notify(nameof(CanRegister)); Notify(nameof(CanHide)); Notify(nameof(CanConfirmSelected));
        NotifyPaging();
    }

    public void Dispose()
    {
        isDisposed = true;
        debounce.Stop();
    }
}

public sealed record PurchaseProgressOption(PurchaseProgressFilter Value, string Name);

public sealed class PurchaseOrderDetailViewModel : ViewModelBase
{
    public PurchaseOrderRecord Order { get; }
    public IReadOnlyList<PurchaseOrderLineRecord> Lines { get; }
    private string lineSearch = "";
    public string LineSearch
    {
        get => lineSearch;
        set { if (Set(ref lineSearch, value ?? "")) Notify(nameof(VisibleLines)); }
    }
    public IReadOnlyList<PurchaseOrderLineRecord> VisibleLines => Lines.Where(line =>
        line.ProductCode.Contains(LineSearch.Trim(), StringComparison.OrdinalIgnoreCase)
        || line.ProductName.Contains(LineSearch.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToArray();
    public string RelatedReceiptNumbers => Receipts.Count == 0 ? "未生成" : string.Join("、", Receipts.Select(x => x.Code));
    public string LineSummary => $"{Lines.Count:N0} 品目 / {Order.OrderedQuantity:N0} 点";
    public double ReceivingProgress => !Order.IsConfirmed || Order.OrderedQuantity <= 0 ? 0
        : Math.Min(100, 100d * Lines.Sum(line => (long)Math.Clamp(line.ReceivedQuantity, 0, Math.Max(0, line.OrderedQuantity)))
            / Order.OrderedQuantity);
    public IReadOnlyList<PurchaseReceiptRecord> Receipts { get; }
    public string OfficeName { get; }
    public bool CanHide { get; }
    public bool CanRestore { get; }
    public bool CanEdit => CanHide && Order.ManagementFlag == PurchaseOrderService.ActiveFlag
        && Order.WarehouseFlag == 0 && !Order.HasLinkedReceipt && Receipts.Count == 0;
    public bool IsHidden => Order.ManagementFlag == PurchaseOrderService.HiddenFlag;
    public bool HasHiddenReason => IsHidden && !string.IsNullOrWhiteSpace(Order.HiddenReason);
    public string OrderedQuantityText => $"{Order.OrderedQuantity:N0}";
    public string ReceivedQuantityText => $"{Order.ReceivedQuantity:N0}";
    public string RemainingQuantityText => $"{Order.RemainingQuantity:N0}";
    public string RequestedReceiptDateText { get; }

    public PurchaseOrderDetailViewModel(PurchaseOrderDetail detail, bool canHide, bool canRestore = false)
    {
        Order = detail.Order;
        Lines = detail.Lines;
        Receipts = detail.Receipts;
        RequestedReceiptDateText = detail.RequestedReceiptDate?.ToString("yyyy/MM/dd") ?? "未設定";
        OfficeName = string.IsNullOrWhiteSpace(detail.OfficeName) ? "未記録" : detail.OfficeName;
        CanHide = canHide && !IsHidden;
        CanRestore = canRestore && PurchaseOrderService.IsRestorablePendingPurchase(
            Order.ManagementFlag, Order.WarehouseFlag, Order.HasLinkedReceipt);
    }
}

public sealed class PurchaseOrderDraftLine : ViewModelBase
{
    public PurchaseProductOption Product { get; }
    private string quantityText;
    public string QuantityText
    {
        get => quantityText;
        set { if (Set(ref quantityText, value)) Notify(nameof(Quantity)); }
    }
    public int Quantity => int.TryParse(QuantityText, out var quantity) && quantity > 0 ? quantity : 0;
    public string Code => Product.DisplayCode;
    public string Name => Product.Name;
    public string MakerName => Product.MakerName;
    public int StockQuantity => Product.StockQuantity;
    public int SafetyStock => Product.SafetyStock;
    public int OutstandingPurchaseQuantity => Product.OutstandingPurchaseQuantity;
    public PurchaseOrderDraftLine(PurchaseProductOption product, int quantity)
    {
        Product = product;
        quantityText = quantity.ToString(CultureInfo.CurrentCulture);
    }
}

public sealed partial class PurchaseOrderRegisterViewModel : ViewModelBase
{
    private string quantityText = "1", feedback = "", productSearchText = "", detailSearch = "", deletionNotice = "";
    private IReadOnlyList<PurchaseMakerOption> makers = [];
    private IReadOnlyList<PurchaseProductOption> products = [];
    private PurchaseMakerOption? selectedMaker;
    private PurchaseProductOption? selectedProduct;
    private IReadOnlyList<(PurchaseOrderDraftLine Line, int Index)> removedLines = [];
    private DateTime initialDate = DateTime.Today;
    private int? initialMakerId;
    private DateTime? orderDate = DateTime.Today;
    private DateTime? requestedReceiptDate;
    private bool isLoading = true, isSaving, isRegistrationFlowActive;
    private bool hasDateInputError, hasRequestedReceiptDateInputError, supportsRequestedReceiptDate;
    private ((int Employee, int Maker, DateTime? Date, DateTime? ReceiptDate) Header,
        PurchaseLineInput[] Lines, Guid Id)? registrationAttempt;

    public ObservableCollection<PurchaseOrderDraftLine> Lines { get; } = [];
    public IReadOnlyList<PurchaseMakerOption> Makers => Draft?.Form.Maker is { } saved
        && makers.All(maker => maker.Id != saved.Id) ? [.. makers, saved] : makers;
    public bool CanChangeMaker => !IsSaving && Lines.Count == 0;
    public string DetailSearch
    {
        get => detailSearch;
        set
        {
            if (!Set(ref detailSearch, value ?? "")) return;
            Notify(nameof(VisibleLines)); Notify(nameof(VisibleLineCount));
            Notify(nameof(EmptyDetailTitle)); Notify(nameof(EmptyDetailHint));
        }
    }
    public IReadOnlyList<PurchaseOrderDraftLine> VisibleLines => string.IsNullOrWhiteSpace(DetailSearch)
        ? Lines.ToArray()
        : Lines.Where(x => x.Code.Contains(DetailSearch.Trim(), StringComparison.CurrentCultureIgnoreCase)
            || x.Name.Contains(DetailSearch.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToArray();
    public int VisibleLineCount => VisibleLines.Count;
    public string EmptyDetailTitle => Lines.Count == 0 ? "発注明細がありません" : "該当する明細がありません";
    public string EmptyDetailHint => Lines.Count == 0
        ? "左側の「商品入力」で商品を選択し、「商品を追加」ボタンで明細に登録してください。"
        : "商品コード・商品名の検索条件を変更してください。";
    public IReadOnlyList<PurchaseProductOption> AvailableProducts => selectedMaker == null
        ? [] : products.Where(x => x.MakerId == selectedMaker.Id
            && (string.IsNullOrWhiteSpace(ProductSearchText)
                || x.SearchLabel.Contains(ProductSearchText.Trim(), StringComparison.CurrentCultureIgnoreCase)))
            .ToArray();
    public string ProductSearchText
    {
        get => productSearchText;
        set { if (Set(ref productSearchText, value ?? "")) { Notify(nameof(AvailableProducts)); NotifyRegistrationState(); } }
    }
    public PurchaseMakerOption? SelectedMaker
    {
        get => selectedMaker;
        set
        {
            if (!Set(ref selectedMaker, value)) return;
            if (SelectedProduct?.MakerId != value?.Id) SelectedProduct = null;
            Notify(nameof(AvailableProducts)); NotifyRegistrationState();
        }
    }
    public PurchaseProductOption? SelectedProduct
    {
        get => selectedProduct;
        set
        {
            if (!Set(ref selectedProduct, value)) return;
            Notify(nameof(InventoryReferenceText)); Notify(nameof(InventoryWarning));
            Notify(nameof(HasInventoryReference)); NotifyRegistrationState();
            if (value != null) ProductSearchText = value.SearchLabel;
        }
    }
    public DateTime? OrderDate { get => orderDate; set { if (Set(ref orderDate, value?.Date)) NotifyRegistrationState(); } }
    public DateTime? RequestedReceiptDate
    {
        get => requestedReceiptDate;
        set { if (Set(ref requestedReceiptDate, value?.Date)) NotifyRegistrationState(); }
    }
    public bool SupportsRequestedReceiptDate
    {
        get => supportsRequestedReceiptDate;
        private set
        {
            if (!Set(ref supportsRequestedReceiptDate, value)) return;
            Notify(nameof(RequestedReceiptDateHint));
            NotifyRegistrationState();
        }
    }
    public bool HasRequestedReceiptDateInputError
    {
        get => hasRequestedReceiptDateInputError;
        set { if (Set(ref hasRequestedReceiptDateInputError, value)) NotifyRegistrationState(); }
    }
    public string RequestedReceiptDateHint => SupportsRequestedReceiptDate
        ? "任意です。実際の入庫日は、入庫処理で記録します。"
        : "このデータベースには希望日列がありません。列の準備SQLを適用すると入力できます。";
    public bool HasDateInputError
    {
        get => hasDateInputError;
        set { if (Set(ref hasDateInputError, value)) NotifyRegistrationState(); }
    }
    public string QuantityText { get => quantityText; set { if (Set(ref quantityText, value ?? "")) NotifyRegistrationState(); } }
    public string Feedback { get => feedback; private set => Set(ref feedback, value); }
    public string DeletionNotice
    {
        get => deletionNotice;
        private set
        {
            if (Set(ref deletionNotice, value)) Notify(nameof(HasDeletionNotice));
        }
    }
    public bool HasDeletionNotice => !string.IsNullOrEmpty(DeletionNotice);
    public bool IsLoading { get => isLoading; private set { if (Set(ref isLoading, value)) NotifyRegistrationState(); } }
    public bool IsSaving { get => isSaving; private set { if (Set(ref isSaving, value)) NotifyRegistrationState(); } }
    public bool HasUnsavedChanges => Draft is { } saved
        ? !saved.RegistrationPending && !CaptureDraft(saved.Form.DateText).Matches(saved.Form)
        : Lines.Count > 0 || removedLines.Count > 0 || SelectedMaker?.Id != initialMakerId
        || OrderDate != initialDate || RequestedReceiptDate != null || HasDateInputError
        || HasRequestedReceiptDateInputError || SelectedProduct != null
        || !string.IsNullOrWhiteSpace(ProductSearchText) || QuantityText != "1";
    internal bool IsRegistrationFlowActive
    {
        get => isRegistrationFlowActive;
        set { if (Set(ref isRegistrationFlowActive, value)) NotifyRegistrationState(); }
    }
    public bool CanCancel => !IsSaving && !IsRegistrationFlowActive;
    public bool HasInventoryReference => SelectedProduct != null;
    public string InventoryReferenceText => SelectedProduct is { } product
        ? $"現在庫 {product.StockQuantity:N0}　発注点 {product.SafetyStock:N0}\n倉庫到着待ち {product.OutstandingPurchaseQuantity:N0}　棚入れ待ち {product.PendingShelvingQuantity:N0}"
        : "商品を選択すると在庫情報を表示します。";

    public string InventoryWarning
    {
        get
        {
            if (SelectedProduct is { } product
                && (product.OutstandingPurchaseQuantity > 0 || product.PendingShelvingQuantity > 0))
                return IsBelowReorderPoint
                    ? "発注点以下です。追加発注前に倉庫到着待ち・棚入れ待ちの数量を確認してください。"
                    : "倉庫到着待ちまたは棚入れ待ちの数量があります。登録前に重複がないか確認してください。";

            return IsBelowReorderPoint
                ? "発注点以下のため補充を検討してください。標準発注量は商品マスタにありません。"
                : "在庫数・発注点は参照情報です。発注登録では在庫を変更しません。";
        }
    }

    public bool IsBelowReorderPoint => SelectedProduct is { } product && product.StockQuantity <= product.SafetyStock;
    public int TotalLineCount => Lines.Count;
    public long TotalQuantity => Lines.Sum(x => (long)x.Quantity);
    public string EmployeeName => AppSession.Employee?.EmName ?? "ログイン情報を確認できません";
    public string OfficeName => AppSession.Employee?.So?.SoName ?? "未記録";
    public string OrderNumberNote => "発注番号は登録時にデータベースが採番します。";
    public string AmountNote => "仕入単価・発注金額は未記録";
    public string ValidationMessage => Draft?.RegistrationPending == true ? PurchaseDraftStore.PendingMessage
        : IsLoading ? "商品・メーカーを読み込んでいます…"
        : IsSaving ? "発注を登録しています…"
        : !PurchaseOrderService.CanRegister ? "発注を登録する権限がありません。"
        : SelectedMaker == null ? "仕入先（メーカー）を選択してください。"
        : HasDateInputError || OrderDate.GetValueOrDefault() == default ? "発注日を正しく入力してください。"
        : HasRequestedReceiptDateInputError ? "入庫希望日を正しく入力してください。"
        : Lines.Count == 0 ? "商品と正の発注数量を入力して明細に追加してください。"
        : Lines.Any(x => x.Quantity <= 0) ? "各明細の発注数量を1以上の整数で入力してください。"
        : Lines.Any(x => x.Product.MakerId != SelectedMaker.Id) ? "仕入先と異なる商品を明細から削除してください。"
        : HasUnavailableDraftItems ? "利用できない仕入先・商品を確認し、該当する明細を取り除いてください。"
        : "登録内容を確認できます。";
    private PurchaseOrderDraftLine? SelectedProductLine => SelectedProduct is { } product
        ? Lines.FirstOrDefault(line => line.Product.Id == product.Id)
        : null;

    internal string SupplierSelectionError => SelectedMaker == null
        ? "仕入先（メーカー）を選択してください。" : "";

    internal string ProductSelectionError => SelectedProduct == null || SelectedProduct.Id <= 0
        ? "商品を選択してください。"
        : SelectedProduct.MakerId != SelectedMaker?.Id
            ? "選択した仕入先（メーカー）の商品を選択してください。" : "";

    internal string AddQuantityError
    {
        get
        {
            if (!RegistrationQuantity.TryParse(QuantityText, out var quantity))
                return "発注数量は1以上の整数を入力してください。";
            if (SelectedProductLine is not { } existing) return "";
            if (existing.Quantity < 1) return "加算する前に明細の数量を1以上の整数に修正してください。";
            return quantity > int.MaxValue - existing.Quantity ? "加算後の発注数量が上限を超えます。" : "";
        }
    }

    private string AddLineError => SupplierSelectionError.Length > 0 ? SupplierSelectionError
        : ProductSelectionError.Length > 0 ? ProductSelectionError
        : AddQuantityError;

    public string AddLineGuidance => AddLineError.Length > 0 ? AddLineError
        : SelectedProductLine != null ? "この商品は既に明細に登録されています。再度追加すると数量を加算します。"
        : $"{SelectedProduct!.Name}を選択中です。";
    public string AddLineSuccess { get; private set; } = "";
    public bool CanAddLine => !IsLoading && CanEditForm && AddLineError.Length == 0;
    public bool CanRegister => !IsLoading && !IsSaving && PurchaseOrderService.CanRegister && SelectedMaker != null
        && !HasDateInputError && OrderDate.GetValueOrDefault() != default && !HasRequestedReceiptDateInputError
        && Lines.Count > 0 && Lines.All(x => x.Quantity > 0 && x.Product.MakerId == SelectedMaker.Id)
        && Draft?.RegistrationPending != true && !HasUnavailableDraftItems;
    public bool CanStartRegistration => !IsRegistrationFlowActive && CanRegister;
    public bool CanUndoRemove => !IsSaving && removedLines.Count > 0
        && removedLines.All(removed => removed.Line.Product.MakerId == SelectedMaker?.Id)
        && removedLines.All(removed => Lines.All(x => x.Product.Id != removed.Line.Product.Id));
    public bool CanRemoveAllLines => !IsSaving && Lines.Count > 0;
    public RelayCommand AddLineCommand { get; }
    public RelayCommand RemoveLineCommand { get; }
    public RelayCommand RemoveAllLinesCommand { get; }
    public RelayCommand UndoRemoveCommand { get; }

    public PurchaseOrderRegisterViewModel() : this(loadOnCreate: true) { }

    internal PurchaseOrderRegisterViewModel(bool loadOnCreate)
    {
        AddLineCommand = new RelayCommand(AddSelectedLine, () => CanAddLine);
        RemoveLineCommand = new RelayCommand(RemoveLine, parameter => !IsSaving && parameter is PurchaseOrderDraftLine);
        RemoveAllLinesCommand = new RelayCommand(RemoveAllLines, () => !IsSaving && Lines.Count > 0);
        UndoRemoveCommand = new RelayCommand(UndoRemove, () => CanUndoRemove);
        Lines.CollectionChanged += (_, _) =>
        {
            Notify(nameof(TotalLineCount)); Notify(nameof(TotalQuantity));
            Notify(nameof(VisibleLines)); Notify(nameof(VisibleLineCount));
            Notify(nameof(EmptyDetailTitle)); Notify(nameof(EmptyDetailHint));
            NotifyRegistrationState();
        };
        if (loadOnCreate) _ = LoadCatalogAsync();
        else IsLoading = false;
    }

    public async Task LoadCatalogAsync()
    {
        IsLoading = true;
        try
        {
            var catalog = await Task.Run(PurchaseOrderService.LoadRegistrationCatalog);
            makers = catalog.Makers;
            products = catalog.Products;
            SupportsRequestedReceiptDate = catalog.SupportsRequestedReceiptDate;
            Notify(nameof(Makers)); Notify(nameof(AvailableProducts));
            if (SelectedMaker == null && makers.Count == 1)
            {
                initialMakerId = makers[0].Id;
                SelectedMaker = makers[0];
            }
            Feedback = makers.Count == 0 ? "利用できるメーカーがありません。メーカーと商品マスタを確認してください。" : "";
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Purchase registration catalog load failed: {ex}");
            Feedback = ex is UnauthorizedAccessException ? ex.Message
                : "メーカー・商品を読み込めませんでした。データベースの接続状態を確認してください。";
        }
        finally
        {
            if (Draft is { } draft) RestoreDraft(draft.Form);
            IsLoading = false;
        }
    }

    public void ClearFeedback() => Feedback = "";

    public void AddSelectedLine()
    {
        if (!CanAddLine || SelectedProduct == null || !RegistrationQuantity.TryParse(QuantityText, out var quantity)) return;
        var product = SelectedProduct;
        if (SelectedProductLine is { } existing)
        {
            var total = existing.Quantity + quantity;
            existing.QuantityText = total.ToString(CultureInfo.CurrentCulture);
            AddLineSuccess = $"{product.Name}の発注数量に{quantity:N0}個を加算しました。（合計：{total:N0}個）";
        }
        else
        {
            var line = new PurchaseOrderDraftLine(product, quantity);
            line.PropertyChanged += LineChanged;
            Lines.Add(line);
            AddLineSuccess = $"{product.Name}を発注明細に追加しました。";
        }
        Notify(nameof(AddLineSuccess));
        Feedback = "";
        SelectedProduct = null;
        ProductSearchText = "";
        QuantityText = "1";
        NotifyRegistrationState();
    }

    private void RemoveLine(object? parameter)
    {
        if (parameter is not PurchaseOrderDraftLine line) return;
        var index = Lines.IndexOf(line);
        if (index < 0) return;
        removedLines = [(line, index)];
        line.PropertyChanged -= LineChanged;
        Lines.RemoveAt(index);
        DeletionNotice = "発注明細から削除しました。";
    }

    private void RemoveAllLines()
    {
        if (IsSaving || Lines.Count == 0) return;
        removedLines = Lines.Select((line, index) => (Line: line, Index: index)).ToArray();
        foreach (var removed in removedLines) removed.Line.PropertyChanged -= LineChanged;
        Lines.Clear();
        DeletionNotice = "発注明細をすべて削除しました。";
    }

    private void UndoRemove()
    {
        if (!CanUndoRemove) return;
        foreach (var removed in removedLines.OrderBy(x => x.Index))
        {
            removed.Line.PropertyChanged += LineChanged;
            Lines.Insert(Math.Min(removed.Index, Lines.Count), removed.Line);
        }
        removedLines = [];
        DeletionNotice = "";
        NotifyRegistrationState();
    }

    private void LineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PurchaseOrderDraftLine.Quantity)) return;
        Notify(nameof(TotalQuantity));
        NotifyRegistrationState();
    }

    internal string? GetRegistrationError() => !CanRegister || SelectedMaker == null
        ? ValidationMessage
        : PurchaseOrderService.ValidateRegistration(SelectedMaker.Id, OrderDate, BuildRegistrationLines());

    private PurchaseLineInput[] BuildRegistrationLines() =>
        Lines.Select(x => new PurchaseLineInput(x.Product.Id, x.Quantity)).ToArray();

    internal void ResetAfterRegistration()
    {
        SetDraft(null);
        foreach (var line in Lines) line.PropertyChanged -= LineChanged;
        removedLines = [];
        Lines.Clear();
        initialDate = DateTime.Today;
        initialMakerId = makers.Count == 1 ? makers[0].Id : null;
        SelectedMaker = initialMakerId.HasValue ? makers[0] : null;
        OrderDate = initialDate;
        RequestedReceiptDate = null;
        HasDateInputError = false;
        HasRequestedReceiptDateInputError = false;
        SelectedProduct = null;
        ProductSearchText = "";
        DetailSearch = "";
        QuantityText = "1";
        DeletionNotice = "";
        AddLineSuccess = "";
        Notify(nameof(AddLineSuccess));
        Feedback = "";
        NotifyRegistrationState();
    }

    public Task<PurchaseOperationResult> RegisterAsync() => RegisterAsync(null);

    internal async Task<PurchaseOperationResult> RegisterAsync(string? dateText)
    {
        if (!CanRegister || SelectedMaker == null)
            return new(false, null, ValidationMessage);
        var input = BuildRegistrationLines();
        if (PurchaseOrderService.ValidateRegistration(SelectedMaker.Id, OrderDate, input) is { } validation)
            return new(false, null, validation);
        IsSaving = true;
        Feedback = "発注を登録しています…";
        try
        {
            var header = (AppSession.Employee!.EmId, SelectedMaker.Id, OrderDate, RequestedReceiptDate);
            if (registrationAttempt is not { } attempt || attempt.Header != header || !attempt.Lines.SequenceEqual(input))
                registrationAttempt = (header, input, Guid.NewGuid());
            var commandId = registrationAttempt.Value.Id;
            var result = Draft is { } draft
                ? await RegisterDraftAsync(draft, input, dateText)
                : await Task.Run(() => PurchaseOrderService.Register(
                    header.Item1, header.Item2, header.Item3, input, header.Item4, commandId));
            if (result.Succeeded) registrationAttempt = null;
            Feedback = result.Message;
            return result;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Purchase registration failed: {ex}");
            var result = new PurchaseOperationResult(false, null,
                "発注を登録できませんでした。接続を確認してから、一覧を再読込してください。");
            Feedback = result.Message;
            return result;
        }
        finally { IsSaving = false; }
    }

    private void NotifyRegistrationState()
    {
        Notify(nameof(AddLineGuidance));
        Notify(nameof(CanEditForm));
        Notify(nameof(CanSaveDraft));
        Notify(nameof(CanStartRegistration));
        Notify(nameof(HasUnsavedChanges)); Notify(nameof(ValidationMessage)); Notify(nameof(CanAddLine)); Notify(nameof(CanRegister)); Notify(nameof(CanCancel)); Notify(nameof(CanChangeMaker)); Notify(nameof(CanRemoveAllLines));
        AddLineCommand?.Refresh(); RemoveLineCommand?.Refresh(); RemoveAllLinesCommand?.Refresh(); UndoRemoveCommand?.Refresh();
    }
}

public sealed class PurchaseOrderHideDialogViewModel : ViewModelBase
{
    private string reason = "";
    public PurchaseOrderRecord Order { get; }
    public string Reason
    {
        get => reason;
        set
        {
            if (!Set(ref reason, value ?? "")) return;
            Notify(nameof(ValidationMessage)); Notify(nameof(CanConfirm)); ConfirmCommand.Refresh();
        }
    }
    public string ValidationMessage => PurchaseOrderService.ValidateHideReason(Reason) ?? "";
    public bool CanConfirm => ValidationMessage.Length == 0;
    public RelayCommand ConfirmCommand { get; }
    public PurchaseOrderHideDialogViewModel(PurchaseOrderRecord order, Action confirm)
    {
        Order = order;
        ConfirmCommand = new RelayCommand(confirm, () => CanConfirm);
    }
}
