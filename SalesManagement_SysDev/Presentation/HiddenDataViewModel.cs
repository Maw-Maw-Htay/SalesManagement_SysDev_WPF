using System.Globalization;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

internal sealed class HiddenDataSelection(HiddenDataRow data, Action selectionChanged) : ViewModelBase
{
    private bool isChecked;
    public HiddenDataRow Data { get; } = data;
    public string HiddenTime => Data.HiddenAt?.ToOffset(OrderHistoryService.JapanOffset)
        .ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture) ?? "未記録";
    public string Reason => string.IsNullOrWhiteSpace(Data.Reason) ? "未記録" : Data.Reason;
    public string Actor => string.IsNullOrWhiteSpace(Data.Actor) ? "未記録" : Data.Actor;
    public bool IsChecked
    {
        get => isChecked;
        set
        {
            if (Data.CanRestore && Set(ref isChecked, value)) selectionChanged();
        }
    }
}

internal sealed partial class HiddenDataViewModel : ViewModelBase
{
    private readonly Func<HiddenDataFilter, CancellationToken, Task<HiddenDataPage>> read;
    private readonly Func<IReadOnlyList<HiddenDataRow>, string, CancellationToken, Task<HiddenDataRestoreResult>> restore;
    private readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(275) };
    private CancellationTokenSource? query;
    private IReadOnlyList<HiddenDataSelection> rows = [];
    private bool active, isLoading, isRestoring, invalidDate, updatingFilters, loaded;
    private string module = "すべて", keyword = "", reason = "すべて", feedback = "";
    private DateTime? from, to;
    private int total, pageIndex, pageSize = 20;
    private string sortBy = nameof(HiddenDataRow.HiddenAt);
    private bool descending = true;

    internal event Action<int>? ResultsLoaded;

    internal HiddenDataViewModel(
        Func<HiddenDataFilter, CancellationToken, Task<HiddenDataPage>>? read = null,
        Func<IReadOnlyList<HiddenDataRow>, string, CancellationToken, Task<HiddenDataRestoreResult>>? restore = null)
    {
        this.read = read ?? HiddenDataService.ReadAsync;
        this.restore = restore ?? HiddenDataService.RestoreAsync;
        Modules = new[] { "すべて" }.Concat(HiddenDataService.GetModules(AppSession.Role)).ToArray();
        debounce.Tick += async (_, _) => await ReloadAsync(0);
        PreviousPage = new RelayCommand(() => _ = ReloadAsync(pageIndex - 1), () => !Busy && pageIndex > 0);
        NextPage = new RelayCommand(() => _ = ReloadAsync(pageIndex + 1), () => !Busy && pageIndex + 1 < PageCount);
        ClearSelectionCommand = new RelayCommand(() => SetPageSelection(false), () => SelectedCount > 0);
    }

    public IReadOnlyList<string> Modules { get; }
    public IReadOnlyList<string> Reasons { get; } = ["すべて", "登録ミス", "重複登録", "取扱終了", "廃番商品", "その他"];
    public IReadOnlyList<int> PageSizes { get; } = [10, 20, 50, 100];
    public RelayCommand PreviousPage { get; }
    public RelayCommand NextPage { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public IReadOnlyList<HiddenDataSelection> Rows { get => rows; private set => Set(ref rows, value); }
    public string Module { get => module; set { if (Set(ref module, value)) QueueSearch(immediate: true); } }
    public string Keyword { get => keyword; set { if (Set(ref keyword, value)) QueueSearch(); } }
    public string Reason { get => reason; set { if (Set(ref reason, value)) QueueSearch(); } }
    public DateTime? From { get => from; set { if (Set(ref from, value)) QueueSearch(immediate: true); } }
    public DateTime? To { get => to; set { if (Set(ref to, value)) QueueSearch(immediate: true); } }
    public int PageSize { get => pageSize; set { if (PageSizes.Contains(value) && Set(ref pageSize, value)) QueueSearch(immediate: true); } }
    public string Feedback { get => feedback; private set { if (Set(ref feedback, value)) Notify(nameof(ShowEmpty)); } }
    public bool Busy => isLoading || isRestoring;
    public bool CanSelect => active && !Busy && !invalidDate && !(From?.Date > To?.Date);
    public bool CanRestore => CanSelect && Rows.Any(row => row.IsChecked);
    public bool CanSelectPage => CanSelect && Rows.Any(row => row.Data.CanRestore);
    public bool ShowEmpty => loaded && !Busy && total == 0;
    public bool? PageSelection => SelectedCount switch
    {
        0 => false,
        var count when count == Rows.Count(row => row.Data.CanRestore) => true,
        _ => null
    };
    public string CountText => $"（{total:N0}件）";
    public int SelectedCount => Rows.Count(row => row.IsChecked);
    public string RangeText => total == 0 ? "0件" : $"{pageIndex * pageSize + 1:N0}～{pageIndex * pageSize + Rows.Count:N0}件 / 全{total:N0}件";
    public string PageText => $"{pageIndex + 1} / {PageCount}";
    private int PageCount => total == 0 ? 1 : (total - 1) / pageSize + 1;

    internal void Activate()
    {
        active = true;
        _ = ReloadAsync(pageIndex);
    }

    internal void Reload() => _ = ReloadAsync(pageIndex);

    internal void Deactivate()
    {
        active = false;
        CancelSearch();
        isLoading = false;
        NotifyState();
    }

    internal void SetInvalidDate(bool value)
    {
        invalidDate = value;
        QueueSearch();
    }

    internal void ClearFilters()
    {
        updatingFilters = true;
        Module = Reason = "すべて";
        Keyword = "";
        From = To = null;
        invalidDate = false;
        updatingFilters = false;
        _ = ReloadAsync(0);
    }

    internal bool Sort(string column)
    {
        descending = sortBy == column && !descending;
        sortBy = column;
        _ = ReloadAsync(0);
        return descending;
    }

    internal void TogglePageSelection()
    {
        if (!CanSelectPage) return;
        SetPageSelection(PageSelection != true);
    }

    private void SetPageSelection(bool select)
    {
        foreach (var row in Rows.Where(row => row.Data.CanRestore)) row.IsChecked = select;
    }

    internal IReadOnlyList<HiddenDataRow> CheckedRows() => Rows.Where(row => row.IsChecked).Select(row => row.Data).ToArray();

    internal async Task<HiddenDataRestoreResult> RestoreAsync(IReadOnlyList<HiddenDataRow> selected, string reason)
    {
        if (!CanSelect || selected.Count == 0 || selected.Any(row => !row.CanRestore || !Rows.Any(item => ReferenceEquals(item.Data, row))))
            return new(false, 0, "対象を選択し直してください。");
        isRestoring = true;
        NotifyState();
        HiddenDataRestoreResult result;
        try { result = await restore(selected, reason, CancellationToken.None); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            result = new(false, 0, "復元できませんでした。一覧を更新します。");
        }
        finally { isRestoring = false; NotifyState(); }

        if (active)
        {
            await ReloadAsync(pageIndex);
            if (Feedback.Length == 0) Feedback = result.Message;
        }
        return result;
    }

    private void QueueSearch(bool immediate = false)
    {
        if (DeferSearch(() => QueueSearch(immediate: true))) return;
        if (!active || updatingFilters || isRestoring) return;
        CancelSearch();
        isLoading = true;
        NotifyState();
        if (immediate) _ = ReloadAsync(0); else debounce.Start();
    }

    private async Task ReloadAsync(int requestedPage)
    {
        if (DeferSearch(() => _ = ReloadAsync(requestedPage))) return;
        if (!active || isRestoring) return;
        CancelSearch();
        if (invalidDate || From?.Date > To?.Date)
        {
            Rows = [];
            total = pageIndex = 0;
            loaded = false;
            isLoading = false;
            Feedback = "開始日と終了日を確認してください。";
            NotifyState();
            return;
        }

        var current = new CancellationTokenSource();
        var token = current.Token;
        query = current;
        isLoading = true;
        Feedback = "読み込み中…";
        NotifyState();
        try
        {
            var result = await read(new HiddenDataFilter
            {
                Module = Module, Keyword = Keyword, From = From, To = To, Reason = Reason,
                PageIndex = requestedPage, PageSize = PageSize, SortBy = sortBy, Descending = descending
            }, token);
            if (token.IsCancellationRequested) return;
            total = result.Total;
            pageIndex = result.PageIndex;
            Rows = result.Rows.Select(row => new HiddenDataSelection(row, NotifySelection)).ToArray();
            loaded = true;
            Feedback = "";
            ResultsLoaded?.Invoke(result.Total);
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            Rows = [];
            total = pageIndex = 0;
            loaded = false;
            Feedback = ex is UnauthorizedAccessException ? ex.Message : "非表示データを取得できませんでした。接続状態を確認してください。";
        }
        finally
        {
            if (ReferenceEquals(query, current))
            {
                query = null;
                isLoading = false;
                NotifyState();
            }
            current.Dispose();
        }
    }

    private void CancelSearch()
    {
        debounce.Stop();
        var previous = query;
        query = null;
        previous?.Cancel();
    }

    private void NotifySelection()
    {
        Notify(nameof(SelectedCount));
        Notify(nameof(PageSelection));
        Notify(nameof(CanRestore));
        ClearSelectionCommand.Refresh();
    }

    private void NotifyState()
    {
        NotifySelection();
        Notify(nameof(Busy));
        Notify(nameof(CanSelect));
        Notify(nameof(CanSelectPage));
        Notify(nameof(CountText));
        Notify(nameof(PageText));
        Notify(nameof(RangeText));
        Notify(nameof(ShowEmpty));
        PreviousPage.Refresh();
        NextPage.Refresh();
    }
}
