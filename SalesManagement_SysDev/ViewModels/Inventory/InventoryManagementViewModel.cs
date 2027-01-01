using System.IO;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

public sealed partial class InventoryManagementViewModel : ManagementExportFeedback
{
    private readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private readonly Func<InventoryFilters, int, int, bool, CancellationToken, Task<InventoryPage>> loadPage;
    private readonly Func<CancellationToken, Task<IReadOnlyList<string>>> loadMakerNames;
    private static readonly ManagementSearchOption AllMakers = new(0, "すべてのメーカー");
    private bool reloadMakerOptions = true;
    public IReadOnlyList<ManagementSearchOption> MakerOptions { get; private set; } = [AllMakers];
    public ManagementSearchOption SelectedMaker
    {
        get => MakerOptions.FirstOrDefault(option => option.Id != 0 && option.Name == makerFilter) ?? AllMakers;
        set { if (value != null) MakerFilter = value.Id == 0 ? "" : value.Name; }
    }
    private CancellationTokenSource? request;
    private InventoryFilters? displayedFilters;
    private InventorySummary? summary;
    private string quickSearch = "", codeFilter = "", nameFilter = "", makerFilter = "", classificationFilter = "", minQuantity = "", maxQuantity = "", feedback = "";
    private InventoryCondition? selectedCondition;
    private InventorySort sort;
    private bool descending, isFiltersExpanded, isLoading, queryPending, summaryNeeded = true;
    private int currentPage = 1, pageSize = 20, matchCount;

    private IReadOnlyList<InventoryRowData> rows = [];
    public IReadOnlyList<InventoryRowData> Rows { get => rows; private set => Set(ref rows, value); }
    public string QuickSearch { get => quickSearch; set { if (Set(ref quickSearch, value ?? "")) ScheduleSearch(); } }
    public string CodeFilter { get => codeFilter; set { if (Set(ref codeFilter, value)) ScheduleSearch(); } }
    public string NameFilter { get => nameFilter; set { if (Set(ref nameFilter, value)) ScheduleSearch(); } }
    public string MakerFilter
    {
        get => makerFilter;
        set
        {
            if (!Set(ref makerFilter, value ?? "")) return;
            Notify(nameof(SelectedMaker));
            ApplyMakerSelection();
        }
    }
    public string ClassificationFilter { get => classificationFilter; set { if (Set(ref classificationFilter, value)) ScheduleSearch(); } }
    public string MinQuantity { get => minQuantity; set { if (Set(ref minQuantity, value)) ScheduleSearch(); } }
    public string MaxQuantity { get => maxQuantity; set { if (Set(ref maxQuantity, value)) ScheduleSearch(); } }
    public string Feedback { get => feedback; private set => Set(ref feedback, value); }
    public bool IsFiltersExpanded { get => isFiltersExpanded; set { if (Set(ref isFiltersExpanded, value)) Notify(nameof(FiltersToggleLabel)); } }
    public string FiltersToggleLabel => IsFiltersExpanded ? "詳細条件を折りたたむ" : "詳細条件を展開";
    public bool CanReload => !IsExporting;
    public bool CanOpenReports => !isLoading && !queryPending && !IsExporting && displayedFilters != null;
    public bool CanExport => !isLoading && !queryPending && !IsExporting && displayedFilters != null && matchCount > 0;
    public bool ShowEmpty => !isLoading && !queryPending && Rows.Count == 0 && Feedback.Length == 0;
    public bool HasDetailedConditions => ActiveSearchChipCount > 0;
    public bool HasConditions => !string.IsNullOrWhiteSpace(QuickSearch) || !string.IsNullOrWhiteSpace(CodeFilter) || !string.IsNullOrWhiteSpace(NameFilter)
        || !string.IsNullOrWhiteSpace(MakerFilter) || !string.IsNullOrWhiteSpace(ClassificationFilter)
        || !string.IsNullOrWhiteSpace(MinQuantity) || !string.IsNullOrWhiteSpace(MaxQuantity);
    public int? TotalCount => summary?.Registered;
    public int? NormalCount => summary?.Normal;
    public int? LowCount => summary?.Low;
    public int? EmptyCount => summary?.Empty;
    public long? TotalQuantity => summary?.TotalQuantity;
    public string CountText => TotalCount is int total ? $"{matchCount:N0} 件／全 {total:N0} 件" : "";
    public RelayCommand SortAscendingCommand { get; }
    public RelayCommand SortDescendingCommand { get; }
    public InventorySort SortColumn => sort;
    public System.ComponentModel.ListSortDirection SortDirection => descending
        ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending;
    public int CurrentPage => currentPage;
    public IReadOnlyList<OrderPageLink> PageLinks => ManagementPagination.Build(currentPage, PageCount).ToArray();
    public RelayCommand GoToPageCommand { get; }
    public int PageCount => matchCount == 0 ? 1 : (matchCount - 1) / pageSize + 1;
    public IReadOnlyList<int> PageSizes { get; } = [10, 20, 50, 100];
    public int PageSize
    {
        get => pageSize;
        set { if (PageSizes.Contains(value) && Set(ref pageSize, value)) _ = RefreshAsync(1); }
    }
    public bool CanPrevious => !isLoading && !queryPending && currentPage > 1;
    public bool CanNext => !isLoading && !queryPending && currentPage < PageCount;
    public string PageRangeText => matchCount == 0 || Rows.Count == 0 ? "0件 / 全0件"
        : $"{(currentPage - 1) * pageSize + 1:N0}～{(currentPage - 1) * pageSize + Rows.Count:N0}件 / 全{matchCount:N0}件";

    public ManagementPageSelection<InventoryRowData> Selection { get; }
    public IReadOnlyList<InventoryRowData> SelectedRows => Selection.SelectedRows;
    public int SelectedCount => Selection.Count;
    public bool HasSelection => Selection.HasSelection;
    public string SelectionText => Selection.Text;
    public bool IsSelectionEnabled => !isLoading && !queryPending && !IsExporting;
    public bool CanSelectAll => IsSelectionEnabled && Selection.CanSelectAll;
    public bool CanHideSelected => IsSelectionEnabled && SelectedRows.Count > 0 && SelectedRows.All(InventoryService.CanMaintain);
    public bool? PageSelectionState => Selection.State;
    public RelayCommand ClearSelectionCommand { get; }

    public void TogglePageSelection()
    {
        if (CanSelectAll) Selection.SelectAll(PageSelectionState != true);
    }

    public void ApplyPageSelection(IEnumerable<InventoryRowData> selectedRows) => Selection.Apply(selectedRows);
    public void ClearSelection() => Selection.Clear();

    public void RemoveSelection(IEnumerable<int> ids)
    {
        var removed = ids.ToHashSet();
        Selection.Apply(SelectedRows.Where(row => !removed.Contains(row.ProductId)));
    }

    private void SelectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InventoryRowData.IsMarked) && !Selection.IsUpdating) NotifySelection();
    }

    private void NotifySelection()
    {
        Notify(nameof(SelectedCount)); Notify(nameof(SelectedRows)); Notify(nameof(HasSelection)); Notify(nameof(SelectionText));
        Notify(nameof(CanHideSelected)); Notify(nameof(CanSelectAll)); Notify(nameof(IsSelectionEnabled)); Notify(nameof(PageSelectionState));
    }

    public InventoryManagementViewModel() : this(InventoryService.LoadPageAsync, InventoryService.LoadMakerNamesAsync) { }

    internal InventoryManagementViewModel(Func<InventoryFilters, int, int, bool, CancellationToken, Task<InventoryPage>> loadPage)
        : this(loadPage, _ => Task.FromResult<IReadOnlyList<string>>([])) { }

    internal InventoryManagementViewModel(Func<InventoryFilters, int, int, bool, CancellationToken, Task<InventoryPage>> loadPage,
        Func<CancellationToken, Task<IReadOnlyList<string>>> loadMakerNames)
    {
        Selection = new(() => Rows, row => row.ProductId, _ => InventoryService.CanView, row => row.IsMarked,
            (row, value) => row.IsMarked = value, NotifySelection);
        ClearSelectionCommand = new(_ => ClearSelection());
        this.loadPage = loadPage;
        this.loadMakerNames = loadMakerNames;
        GoToPageCommand = new(value => { if (value is OrderPageLink link) _ = GoToPageAsync(link.Number); },
            value => !isLoading && !queryPending && value is OrderPageLink { IsPage: true });
        SortAscendingCommand = new(value => { if (Enum.TryParse<InventorySort>(value as string, out var column)) _ = SortAsync(column, false); });
        SortDescendingCommand = new(value => { if (Enum.TryParse<InventorySort>(value as string, out var column)) _ = SortAsync(column, true); });
        debounce.Tick += (_, _) => { debounce.Stop(); _ = RefreshAsync(1); };
    }

    protected override void ExportStateChanged() => NotifyPage();
    internal InventoryFilters? ExportFilters => displayedFilters;

    public Task LoadAsync()
    {
        reloadMakerOptions = true;
        summaryNeeded = true;
        return RefreshAsync(queryPending ? 1 : currentPage);
    }

    public async Task ExportAsync(TextWriter output)
    {
        if (!CanExport || displayedFilters is not { } filters) return;
        IsExporting = true;
        NotifyPage();
        try { await InventoryService.ExportAsync(filters, output); }
        finally { IsExporting = false; NotifyPage(); }
    }

    public Task SelectConditionAsync(InventoryCondition? condition)
    {
        ClearSelection();
        selectedCondition = condition;
        return RefreshAsync(1);
    }

    public Task SortAsync(InventorySort column, bool reverse)
    {
        sort = column;
        descending = reverse;
        return RefreshAsync(currentPage, preserveSelection: true);
    }

    public Task GoToPageAsync(int page) =>
        isLoading || queryPending || page < 1 || page > PageCount || page == currentPage
            ? Task.CompletedTask
            : RefreshAsync(page);

    public void ToggleFilters() => IsFiltersExpanded = !IsFiltersExpanded;

    public Task ClearConditionsAsync()
    {
        ClearSelection();
        summaryNeeded = true;
        Set(ref quickSearch, "", nameof(QuickSearch));
        Set(ref codeFilter, "", nameof(CodeFilter));
        Set(ref nameFilter, "", nameof(NameFilter));
        Set(ref makerFilter, "", nameof(MakerFilter));
        Notify(nameof(SelectedMaker));
        Set(ref classificationFilter, "", nameof(ClassificationFilter));
        Set(ref minQuantity, "", nameof(MinQuantity));
        Set(ref maxQuantity, "", nameof(MaxQuantity));
        return RefreshAsync(1);
    }

    protected override ManagementSearchState CreateSearchUi() => new(() => QuickSearch,
        () => _ = ClearConditionsAsync(), BatchSearchUpdates,
        SearchCondition.Text("商品コード", () => CodeFilter, () => CodeFilter = ""),
        SearchCondition.Text("商品名", () => NameFilter, () => NameFilter = ""),
        SearchCondition.Text("メーカー", () => MakerFilter, () => MakerFilter = ""),
        SearchCondition.Text("カテゴリ", () => ClassificationFilter, () => ClassificationFilter = ""),
        SearchCondition.Text("在庫数（最小）", () => MinQuantity, () => MinQuantity = ""),
        SearchCondition.Text("在庫数（最大）", () => MaxQuantity, () => MaxQuantity = ""));

    public void StopRequests()
    {
        debounce.Stop();
        var previous = request;
        request = null;
        previous?.Cancel();
        isLoading = queryPending = false;
    }

    private void ApplyMakerSelection()
    {
        if (DeferSearch(ApplyMakerSelection)) return;
        ClearSelection();
        summaryNeeded = true;
        _ = RefreshAsync(1);
    }

    private void ScheduleSearch()
    {
        if (DeferSearch(ScheduleSearch)) return;
        ClearSelection();
        summaryNeeded = true;
        request?.Cancel();
        queryPending = true;
        debounce.Stop();
        debounce.Start();
        NotifyPage();
    }

    private async Task RefreshAsync(int page, bool preserveSelection = false)
    {
        var selectedIds = preserveSelection ? SelectedRows.Select(row => row.ProductId).ToHashSet() : [];
        ClearSelection();
        debounce.Stop();
        request?.Cancel();
        using var next = new CancellationTokenSource();
        request = next;
        queryPending = false;
        isLoading = true;
        Feedback = "";
        NotifyPage();
        try
        {
            if (reloadMakerOptions)
            {
                var names = await loadMakerNames(next.Token);
                if (!ReferenceEquals(request, next) || next.IsCancellationRequested) return;
                MakerOptions = [AllMakers, .. names.Select((name, index) => new ManagementSearchOption(index + 1, name))];
                reloadMakerOptions = false;
                if (makerFilter.Length > 0 && !names.Contains(makerFilter)) Set(ref makerFilter, "", nameof(MakerFilter));
                Notify(nameof(MakerOptions));
                Notify(nameof(SelectedMaker));
            }
            if (!TryReadQuantity(MinQuantity, out var min) || !TryReadQuantity(MaxQuantity, out var max))
            {
                ClearPage("在庫数の条件は0以上の整数で入力してください。");
                return;
            }
            if (min > max)
            {
                ClearPage("在庫数の最小値は最大値以下にしてください。");
                return;
            }
            var filters = new InventoryFilters(QuickSearch.Trim(), CodeFilter.Trim(), NameFilter.Trim(),
                MakerFilter.Trim(), ClassificationFilter.Trim(), min, max, selectedCondition, sort, descending);
            var result = await loadPage(filters, page, pageSize, summaryNeeded, next.Token);
            if (!ReferenceEquals(request, next) || next.IsCancellationRequested) return;
            if (result.Summary is { } totals) { summary = totals; summaryNeeded = false; }
            displayedFilters = filters;
            matchCount = result.MatchCount;
            currentPage = result.Number;
            foreach (var row in Rows) row.PropertyChanged -= SelectionChanged;
            Rows = result.Rows;
            foreach (var row in Rows)
            {
                row.IsMarked = false;
                row.PropertyChanged += SelectionChanged;
            }
            Selection.Apply(Rows.Where(row => selectedIds.Contains(row.ProductId)));
        }
        catch (OperationCanceledException) when (next.IsCancellationRequested) { }
        catch (UnauthorizedAccessException ex) when (ReferenceEquals(request, next) && !next.IsCancellationRequested)
        {
            summary = null;
            summaryNeeded = true;
            ClearPage(ex.Message);
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(request, next) || next.IsCancellationRequested) return;
            System.Diagnostics.Debug.WriteLine($"Inventory load failed: {ex}");
            summary = null;
            summaryNeeded = true;
            ClearPage(InventoryService.DescribeUnavailableStock(InventoryStockState.QueryFailed) + "。接続を確認して再読込してください。");
        }
        finally
        {
            if (ReferenceEquals(request, next)) { request = null; isLoading = false; NotifyPage(); }
        }
    }

    private static bool TryReadQuantity(string text, out int? quantity)
    {
        quantity = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!int.TryParse(text, out var value) || value < 0) return false;
        quantity = value;
        return true;
    }

    private void ClearPage(string message)
    {
        ClearSelection();
        foreach (var row in Rows) row.PropertyChanged -= SelectionChanged;
        Rows = [];
        displayedFilters = null;
        matchCount = 0;
        currentPage = 1;
        Feedback = message;
    }

    private void NotifyPage()
    {
        NotifySelection();
        GoToPageCommand.Refresh();
        foreach (var name in new[] { nameof(TotalCount), nameof(NormalCount), nameof(LowCount), nameof(EmptyCount),
                     nameof(TotalQuantity), nameof(CountText), nameof(CurrentPage), nameof(SortColumn), nameof(SortDirection), nameof(PageLinks), nameof(GoToPageCommand), nameof(PageCount), nameof(PageRangeText),
                     nameof(CanPrevious), nameof(CanNext), nameof(CanOpenReports), nameof(CanExport), nameof(CanReload), nameof(ShowEmpty), nameof(HasConditions), nameof(HasDetailedConditions) })
            Notify(name);
    }
}
