using System.IO;
using System.Collections.ObjectModel;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

internal enum InventorySaveScope { Filtered, Marked, All }

public sealed partial class InventoryManagementViewModel : ViewModelBase
{
    private readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private readonly Func<InventoryFilters, int, int, bool, CancellationToken, Task<InventoryPage>> loadPage;
    private CancellationTokenSource? request;
    private InventoryFilters? displayedFilters;
    private InventorySummary? summary;
    private string quickSearch = "", codeFilter = "", nameFilter = "", makerFilter = "", classificationFilter = "", minQuantity = "", maxQuantity = "", feedback = "";
    private InventoryCondition? selectedCondition;
    private InventorySort sort;
    private bool descending, isFiltersExpanded, isLoading, isExporting, queryPending, summaryNeeded = true, hiddenTab;
    private int currentPage = 1, pageSize = 20, matchCount;
    private IReadOnlyList<InventoryRowData> rows = [];

    public IReadOnlyList<InventoryRowData> Rows { get => rows; private set => Set(ref rows, value); }
    public string QuickSearch { get => quickSearch; set { if (Set(ref quickSearch, value ?? "")) ScheduleSearch(); } }
    public string CodeFilter { get => codeFilter; set { if (Set(ref codeFilter, value)) ScheduleSearch(); } }
    public string NameFilter { get => nameFilter; set { if (Set(ref nameFilter, value)) ScheduleSearch(); } }
    public string MakerFilter { get => makerFilter; set { if (Set(ref makerFilter, value)) ScheduleSearch(); } }
    public string ClassificationFilter { get => classificationFilter; set { if (Set(ref classificationFilter, value)) ScheduleSearch(); } }
    public string MinQuantity { get => minQuantity; set { if (Set(ref minQuantity, value)) ScheduleSearch(); } }
    public string MaxQuantity { get => maxQuantity; set { if (Set(ref maxQuantity, value)) ScheduleSearch(); } }
    public string Feedback { get => feedback; private set => Set(ref feedback, value); }
    public bool IsFiltersExpanded { get => isFiltersExpanded; set { if (Set(ref isFiltersExpanded, value)) Notify(nameof(FiltersToggleLabel)); } }
    public string FiltersToggleLabel => IsFiltersExpanded ? "詳細条件を折りたたむ" : "詳細条件を展開";
    public bool CanReload => !isExporting;
    private bool CanUseDisplayedFilters => !isLoading && !queryPending && !isExporting && displayedFilters != null;
    public bool CanExport => CanUseDisplayedFilters && matchCount > 0;
    public bool CanSave => CanUseDisplayedFilters && (TotalCount > 0 || HiddenCount > 0);
    public bool ShowEmpty => !isLoading && !queryPending && Rows.Count == 0 && Feedback.Length == 0;
    public bool HasConditions => !string.IsNullOrWhiteSpace(QuickSearch) || !string.IsNullOrWhiteSpace(CodeFilter) || !string.IsNullOrWhiteSpace(NameFilter)
        || !string.IsNullOrWhiteSpace(MakerFilter) || !string.IsNullOrWhiteSpace(ClassificationFilter)
        || !string.IsNullOrWhiteSpace(MinQuantity) || !string.IsNullOrWhiteSpace(MaxQuantity);
    public int? TotalCount => summary?.Registered;
    public int? NormalCount => summary?.Normal;
    public int? LowCount => summary?.Low;
    public int? EmptyCount => summary?.Empty;
    public int? HiddenCount => summary?.Hidden;
    public long? TotalQuantity => summary?.TotalQuantity;
    public string CountText => (IsHiddenTab ? HiddenCount : TotalCount) is int total ? $"{matchCount:N0} 件／全 {total:N0} 件" : "";
    public int CurrentPage => currentPage;
    public int PageCount => matchCount == 0 ? 1 : (matchCount - 1) / pageSize + 1;
    public IReadOnlyList<int> PageSizes { get; } = [10, 20, 50, 100];
    public bool StorageReady { get; private set; }
    public bool CanViewHidden => InventoryService.CanManage;
    public bool IsHiddenTab => hiddenTab;
    public string VisibilityActionText => hiddenTab ? "再表示" : "非表示";
    public string StorageNotice => displayedFilters != null && !StorageReady
        ? "在庫更新・非表示・発注方式を使うには、在庫管理用のデータベース更新が必要です。" : "";
    public IReadOnlyList<InventoryRowData> Selection => Rows.Where(row => row.IsMarked).ToArray();
    public int SelectedCount => Rows.Count(row => row.IsMarked);
    public RelayCommand ClearSelectionCommand { get; }
    public bool CanSelectPage => CanUseDisplayedFilters && Rows.Count > 0;
    public bool? PageSelection => Rows.Count == 0 || Rows.All(row => !row.IsMarked) ? false
        : Rows.All(row => row.IsMarked) ? true : null;
    public bool CanAdjustSelected => Selection is { Count: > 0 } selected && selected.All(CanAdjust);
    public bool CanChangeSelectedVisibility => StorageReady && CanUseDisplayedFilters && InventoryService.CanManage
        && Rows.Any(row => row.IsMarked);
    internal bool CanAdjust(InventoryRowData row) => StorageReady && CanUseDisplayedFilters && InventoryService.CanView
        && row.ManagementFlag == 0 && row.StockState == InventoryStockState.Available && row.StockId.HasValue
        && row.Quantity is >= 0 and <= int.MaxValue;
    internal bool CanChangeVisibility(InventoryRowData row) => StorageReady && CanUseDisplayedFilters && InventoryService.CanManage
        && row.ManagementFlag == (hiddenTab ? InventoryService.HiddenFlag : 0);
    internal bool CanSetPolicy(InventoryRowData row) => CanChangeVisibility(row) && row.ManagementFlag == 0;
    public int PageSize
    {
        get => pageSize;
        set { if (PageSizes.Contains(value) && Set(ref pageSize, value)) _ = RefreshAsync(1); }
    }
    public bool CanPrevious => !isLoading && !queryPending && currentPage > 1;
    public bool CanNext => !isLoading && !queryPending && currentPage < PageCount;
    public string PageRangeText => matchCount == 0 || Rows.Count == 0 ? "0件 / 全0件"
        : $"{(currentPage - 1) * pageSize + 1:N0}～{(currentPage - 1) * pageSize + Rows.Count:N0}件 / 全{matchCount:N0}件";

    public InventoryManagementViewModel() : this(InventoryService.LoadPageAsync) { }

    internal InventoryManagementViewModel(Func<InventoryFilters, int, int, bool, CancellationToken, Task<InventoryPage>> loadPage)
    {
        this.loadPage = loadPage;
        ClearSelectionCommand = new RelayCommand(() => SetPageSelection(false), () => SelectedCount > 0);
        debounce.Tick += (_, _) => { debounce.Stop(); _ = RefreshAsync(1); };
    }

    public Task LoadAsync()
    {
        summaryNeeded = true;
        return RefreshAsync(queryPending ? 1 : currentPage);
    }

    internal Task RefreshAfterMutationAsync()
    {
        summaryNeeded = true;
        SetPageSelection(false);
        return RefreshAsync(currentPage, preserveRows: true);
    }

    internal void TogglePageSelection()
    {
        if (!CanSelectPage) return;
        SetPageSelection(PageSelection != true);
    }

    private void SetPageSelection(bool select)
    {
        foreach (var row in Rows) row.IsMarked = select;
        NotifySelection();
    }

    internal void NotifySelection()
    {
        Notify(nameof(SelectedCount)); Notify(nameof(PageSelection)); Notify(nameof(CanSelectPage));
        Notify(nameof(CanAdjustSelected)); Notify(nameof(CanChangeSelectedVisibility));
        ClearSelectionCommand.Refresh();
    }

    public async Task ExportAsync(TextWriter output) => await SaveAsync(InventorySaveScope.Filtered, output, default);

    internal bool CanSaveScope(InventorySaveScope scope) => scope switch
    {
        InventorySaveScope.Filtered => CanExport,
        InventorySaveScope.Marked => CanExport && Rows.Any(row => row.IsMarked),
        InventorySaveScope.All => CanSave && TotalCount > 0,
        _ => false
    };

    internal async Task<bool> SaveAsync(InventorySaveScope scope, TextWriter output, CancellationToken cancellationToken)
    {
        if (!CanSaveScope(scope) || displayedFilters is not { } filters) return false;
        var productIds = scope == InventorySaveScope.Marked ? Rows.Where(row => row.IsMarked).Select(row => row.ProductId).ToArray() : null;
        if (scope == InventorySaveScope.All)
            filters = new InventoryFilters("", "", "", "", "", null, null, null, filters.Sort, filters.Descending);
        isExporting = true;
        NotifyPage();
        try
        {
            await InventoryService.ExportAsync(filters, productIds, output, cancellationToken);
            return true;
        }
        finally { isExporting = false; NotifyPage(); }
    }

    public Task SelectConditionAsync(InventoryCondition? condition, bool hidden = false)
    {
        if (hidden && !CanViewHidden) return Task.CompletedTask;
        selectedCondition = condition;
        hiddenTab = hidden;
        Notify(nameof(IsHiddenTab)); Notify(nameof(VisibilityActionText)); Notify(nameof(CanViewHidden));
        return RefreshAsync(1);
    }

    public Task SortAsync(InventorySort column, bool reverse)
    {
        sort = column;
        descending = reverse;
        return RefreshAsync(1);
    }

    public Task GoToPageAsync(int page) =>
        isLoading || queryPending || page < 1 || page > PageCount || page == currentPage
            ? Task.CompletedTask
            : RefreshAsync(page);

    public void ToggleFilters() => IsFiltersExpanded = !IsFiltersExpanded;

    public Task ClearConditionsAsync()
    {
        Set(ref quickSearch, "", nameof(QuickSearch));
        Set(ref codeFilter, "", nameof(CodeFilter));
        Set(ref nameFilter, "", nameof(NameFilter));
        Set(ref makerFilter, "", nameof(MakerFilter));
        Set(ref classificationFilter, "", nameof(ClassificationFilter));
        Set(ref minQuantity, "", nameof(MinQuantity));
        Set(ref maxQuantity, "", nameof(MaxQuantity));
        summaryNeeded = true;
        return RefreshAsync(1);
    }

    public void StopRequests()
    {
        debounce.Stop();
        var previous = request;
        request = null;
        previous?.Cancel();
        isLoading = queryPending = false;
    }

    private void ScheduleSearch()
    {
        if (DeferSearch(() => _ = RefreshAsync(1))) return;
        request?.Cancel();
        queryPending = true;
        summaryNeeded = true;
        debounce.Stop();
        debounce.Start();
        NotifyPage();
    }

    private async Task RefreshAsync(int page, bool preserveRows = false)
    {
        if (DeferSearch(() => _ = RefreshAsync(page, preserveRows))) return;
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
                MakerFilter.Trim(), ClassificationFilter.Trim(), min, max, selectedCondition, sort, descending)
                { Hidden = hiddenTab };
            var result = await loadPage(filters, page, pageSize, summaryNeeded, next.Token);
            if (!ReferenceEquals(request, next) || next.IsCancellationRequested) return;
            if (result.Summary is { } totals) { summary = totals; summaryNeeded = false; }
            StorageReady = result.ManagementStorageReady;
            displayedFilters = filters;
            matchCount = result.MatchCount;
            currentPage = result.Number;
            if (preserveRows && Rows is ObservableCollection<InventoryRowData> current)
                ReplaceChangedRows(current, result.Rows);
            else
                Rows = new ObservableCollection<InventoryRowData>(result.Rows);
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

    private static void ReplaceChangedRows(ObservableCollection<InventoryRowData> current, IReadOnlyList<InventoryRowData> next)
    {
        var nextIds = next.Select(row => row.ProductId).ToHashSet();
        for (var index = current.Count - 1; index >= 0; index--)
            if (!nextIds.Contains(current[index].ProductId)) current.RemoveAt(index);

        for (var index = 0; index < next.Count; index++)
        {
            var incoming = next[index];
            var existingIndex = index;
            while (existingIndex < current.Count && current[existingIndex].ProductId != incoming.ProductId)
                existingIndex++;
            if (existingIndex == current.Count)
            {
                current.Insert(index, incoming);
                continue;
            }

            // Move the existing row before replacing its data so the list never contains two rows for the same product.
            if (existingIndex != index) current.Move(existingIndex, index);
            var existing = current[index];
            if (existing.Quantity != incoming.Quantity || existing.ManagementFlag != incoming.ManagementFlag
                || existing.StockId != incoming.StockId || existing.StockState != incoming.StockState
                || existing.SafetyStock != incoming.SafetyStock || existing.LastUpdatedAt != incoming.LastUpdatedAt
                || existing.Classification != incoming.Classification || existing.ProductName != incoming.ProductName
                || existing.ProductCode != incoming.ProductCode || existing.Maker != incoming.Maker
                || existing.ModelNumber != incoming.ModelNumber || existing.Color != incoming.Color || existing.ReleaseDate != incoming.ReleaseDate)
                current[index] = incoming;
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
        Rows = [];
        displayedFilters = null;
        matchCount = 0;
        currentPage = 1;
        Feedback = message;
    }

    private void NotifyPage()
    {
        foreach (var name in new[] { nameof(TotalCount), nameof(NormalCount), nameof(LowCount), nameof(EmptyCount), nameof(HiddenCount),
                     nameof(TotalQuantity), nameof(CountText), nameof(CurrentPage), nameof(PageCount), nameof(PageRangeText),
                     nameof(CanPrevious), nameof(CanNext), nameof(CanExport), nameof(CanSave), nameof(CanReload), nameof(ShowEmpty),
                     nameof(HasConditions), nameof(StorageReady), nameof(StorageNotice) })
            Notify(name);
        NotifySelection();
    }
}
