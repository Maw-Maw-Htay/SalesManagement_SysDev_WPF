using System.Windows.Threading;

namespace SalesManagement_SysDev;

internal sealed partial class StockUpdateHistoryViewModel : ViewModelBase
{
    private readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(275) };
    private CancellationTokenSource? request;
    private string productCode = "", productName = "", actor = "", message = "";
    private DateTime? from, to;
    private bool active, invalidDate, loading;
    private int page = 1, pageSize = 20, count;
    private StockUpdateDirection direction;
    private IReadOnlyList<InventoryHistoryEntry> rows = [];

    internal StockUpdateHistoryViewModel()
    {
        debounce.Tick += async (_, _) => await LoadAsync(1);
        PreviousCommand = new RelayCommand(async () => await LoadAsync(page - 1), () => !loading && page > 1);
        NextCommand = new RelayCommand(async () => await LoadAsync(page + 1), () => !loading && page < TotalPages);
    }

    public string ProductCode { get => productCode; set { if (Set(ref productCode, value)) QueueLoad(); } }
    public string ProductName { get => productName; set { if (Set(ref productName, value)) QueueLoad(); } }
    public string Actor { get => actor; set { if (Set(ref actor, value)) QueueLoad(); } }
    public DateTime? From { get => from; set { if (Set(ref from, value)) QueueLoad(immediate: true); } }
    public DateTime? To { get => to; set { if (Set(ref to, value)) QueueLoad(immediate: true); } }
    public StockUpdateDirection Direction { get => direction; set { if (Set(ref direction, value)) QueueLoad(immediate: true); } }
    public int PageSize { get => pageSize; set { if (PageSizes.Contains(value) && Set(ref pageSize, value)) QueueLoad(immediate: true); } }
    public IReadOnlyList<int> PageSizes { get; } = [10, 20, 50, 100];
    public IReadOnlyList<DirectionOption> Directions { get; } =
        [new("すべて", StockUpdateDirection.All), new("増加", StockUpdateDirection.Increase), new("減少", StockUpdateDirection.Decrease)];
    public IReadOnlyList<InventoryHistoryEntry> Rows { get => rows; private set => Set(ref rows, value); }
    public string Message { get => message; private set { if (Set(ref message, value)) Notify(nameof(ShowMessage)); } }
    public bool ShowMessage => Message.Length > 0;
    public string RangeLabel => count == 0 ? "0件" : $"{(page - 1) * pageSize + 1:N0}〜{(page - 1) * pageSize + Rows.Count:N0}件 / 全{count:N0}件";
    public string PageLabel => $"{page} / {TotalPages}";
    public RelayCommand PreviousCommand { get; }
    public RelayCommand NextCommand { get; }
    private int TotalPages => count == 0 ? 1 : (count - 1) / pageSize + 1;

    internal void Activate()
    {
        active = true;
        _ = LoadAsync(page);
    }

    internal void Deactivate()
    {
        active = false;
        debounce.Stop();
        request?.Cancel();
    }

    internal void SetInvalidDate(bool invalid)
    {
        invalidDate = invalid;
        if (invalid) _ = LoadAsync(1);
        else QueueLoad();
    }

    internal void ClearFilters()
    {
        invalidDate = false;
        ProductCode = ProductName = Actor = "";
        From = To = null;
        Direction = StockUpdateDirection.All;
        _ = LoadAsync(1);
    }

    private void QueueLoad(bool immediate = false)
    {
        if (DeferSearch(() => QueueLoad(immediate: true))) return;
        if (!active) return;
        request?.Cancel();
        loading = true;
        UpdatePageLabels();
        debounce.Stop();
        if (immediate) _ = LoadAsync(1); else debounce.Start();
    }

    private async Task LoadAsync(int requestedPage)
    {
        if (DeferSearch(() => _ = LoadAsync(requestedPage))) return;
        if (!active) return;
        debounce.Stop();
        request?.Cancel();
        request = null;
        if (invalidDate || From?.Date > To?.Date)
        {
            Rows = [];
            count = 0;
            page = 1;
            loading = false;
            Message = invalidDate ? "日付を正しい形式で入力してください。" : "開始日は終了日以前を指定してください。";
            UpdatePageLabels();
            return;
        }

        using var next = new CancellationTokenSource();
        request = next;
        loading = true;
        Message = "在庫更新履歴を読み込んでいます…";
        UpdatePageLabels();
        try
        {
            var result = await InventoryService.ReadStockUpdatesAsync(new(ProductCode, ProductName, Actor, From, To,
                Direction, requestedPage, PageSize), next.Token);
            if (next.IsCancellationRequested) return;
            Rows = result.Entries;
            count = result.Count;
            page = result.Page;
            Message = count == 0 ? "該当するデータがありません。" : "";
        }
        catch (OperationCanceledException) when (next.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (next.IsCancellationRequested) return;
            Rows = [];
            page = 1;
            count = 0;
            Message = ex is UnauthorizedAccessException || ex is InvalidOperationException && ex.Message == InventoryService.HistoryStorageNotReady
                ? ex.Message : "在庫更新履歴を取得できませんでした。";
        }
        finally
        {
            if (ReferenceEquals(request, next))
            {
                request = null;
                loading = false;
                UpdatePageLabels();
            }
        }
    }

    private void UpdatePageLabels()
    {
        Notify(nameof(RangeLabel));
        Notify(nameof(PageLabel));
        PreviousCommand.Refresh();
        NextCommand.Refresh();
    }

    public sealed record DirectionOption(string Label, StockUpdateDirection Value);
}
