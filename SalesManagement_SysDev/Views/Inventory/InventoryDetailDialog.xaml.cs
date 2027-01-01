using System.Windows;
using System.Windows.Input;

namespace SalesManagement_SysDev;

internal sealed partial class InventoryDetailDialog : Window
{
    private InventoryRowData row;
    private IReadOnlyList<InventoryMovementHistoryRow> movements = [];
    private readonly Func<int, CancellationToken, Task<InventoryRowData?>> loadRow;
    private readonly Func<int, CancellationToken, Task<IReadOnlyList<InventoryMovementHistoryRow>>> readHistory;
    private readonly CancellationTokenSource lifetime = new();
    private readonly RelayCommand closeCommand, hideCommand, updateCommand, historyCommand, documentCommand;
    private bool busy, loading = true, closed, available = true;
    private string historyError = "", feedback = "";
    internal bool HasChanges { get; private set; }
    internal Func<bool, Task>? RefreshListAsync { get; set; }
    internal Action<Window, int> ShowHistory { get; set; } = InventoryDetailNavigation.OpenHistory;
    internal Func<Window, InventoryRowData, bool> ShowAdjustment { get; set; } =
        (owner, row) => new InventoryAdjustmentDialog(row, owner).ShowDialog() == true;
    internal Func<Window, InventoryRowData, bool> ShowHide { get; set; } =
        (owner, row) => InventoryVisibilityFlow.Show(owner, [row]).SuccessfulIds.Contains(row.ProductId);

    internal InventoryDetailDialog(InventoryRowData row, Window? owner)
        : this(row, owner, InventoryService.LoadProductAsync,
            (id, token) => BusinessHistoryService.ReadInventoryMovementsAsync(id, 5, token)) { }

    internal InventoryDetailDialog(InventoryRowData row, Window? owner,
        Func<int, CancellationToken, Task<InventoryRowData?>> loadRow,
        Func<int, CancellationToken, Task<IReadOnlyList<InventoryMovementHistoryRow>>> readHistory)
    {
        this.row = row; this.loadRow = loadRow; this.readHistory = readHistory;
        closeCommand = new RelayCommand(Close, () => !busy);
        hideCommand = new RelayCommand(async () => await HideAsync(), CanMaintain);
        updateCommand = new RelayCommand(async () => await UpdateAsync(), CanMaintain);
        historyCommand = new RelayCommand(OpenHistory, () => !busy && InventoryService.CanView);
        documentCommand = new RelayCommand(async item => { if (item is InventoryMovementHistoryRow entry) await OpenDocumentAsync(entry); },
            item => !busy && item is InventoryMovementHistoryRow { CanOpenDocument: true });
        InitializeComponent();
        ManagementDialogFrame.Configure(this, owner, 930, 640);
        MinWidth = Math.Min(650, Width);
        Publish();
        Loaded += async (_, _) =>
        {
            await ReloadAsync();
            if (!closed) Height = Math.Min(MaxHeight, Math.Max(550, 470 + movements.Count * 34));
        };
        Closing += (_, e) => e.Cancel = busy;
        Closed += (_, _) => { closed = true; lifetime.Cancel(); };
    }

    private bool CanMaintain() => !busy && !loading && available && InventoryService.CanMaintain(row);

    private void Publish()
    {
        if (closed) return;
        DataContext = new InventoryDetailPresentation(row, closeCommand)
        { Movements = movements, LoadingHistory = loading, HistoryError = historyError, Feedback = feedback,
            HideCommand = hideCommand, UpdateCommand = updateCommand, HistoryCommand = historyCommand, DocumentCommand = documentCommand };
        closeCommand.Refresh(); hideCommand.Refresh(); updateCommand.Refresh(); historyCommand.Refresh(); documentCommand.Refresh();
    }

    private async Task ReloadAsync()
    {
        loading = true; historyError = ""; feedback = ""; Publish();
        try
        {
            var fresh = await loadRow(row.ProductId, lifetime.Token);
            if (closed) return;
            available = fresh != null;
            if (fresh == null) { feedback = "この在庫は非表示または参照できない状態です。"; movements = []; return; }
            row = fresh;
            try { movements = await readHistory(row.ProductId, lifetime.Token); }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception error)
            {
                movements = [];
                historyError = error is UnauthorizedAccessException ? "在庫移動履歴を参照する権限がありません。" : "在庫移動履歴を取得できませんでした。";
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            available = false;
            feedback = error is UnauthorizedAccessException ? "この在庫を参照する権限がありません。" : "在庫情報を再取得できませんでした。閉じて再度開いてください。";
        }
        finally { loading = false; Publish(); }
    }

    private async Task UpdateAsync()
    {
        if (!CanMaintain()) return;
        busy = true; Publish();
        try
        {
            // Only a finalized, committed adjustment returns true. Closing or failed approval does not refresh as success.
            if (!ShowAdjustment(this, row)) return;
            HasChanges = true;
            await ReloadAsync();
            if (RefreshListAsync != null) await RefreshListAsync(false);
        }
        catch (Exception) { feedback = "更新結果の表示を確認できませんでした。一覧を再読込してください。"; }
        finally { busy = false; Publish(); }
    }

    private async Task HideAsync()
    {
        if (!CanMaintain()) return;
        busy = true; Publish();
        try
        {
            if (!ShowHide(this, row)) return;
            HasChanges = true;
            if (RefreshListAsync != null) await RefreshListAsync(true);
            busy = false;
            Close();
        }
        catch (Exception) { feedback = "非表示処理の結果を一覧・履歴管理で確認してください。"; }
        finally { busy = false; Publish(); }
    }

    private void OpenHistory()
    {
        if (busy || !InventoryService.CanView) return;
        ShowHistory(this, row.ProductId);
    }

    private async Task OpenDocumentAsync(InventoryMovementHistoryRow entry)
    {
        if (busy || !entry.CanOpenDocument || entry.ProductId != row.ProductId) return;
        busy = true; Publish();
        try
        {
            var current = await BusinessHistoryService.ReadInventoryMovementAsync(row.ProductId, entry.Id, lifetime.Token);
            if (current is not { CanOpenDocument: true, DocumentId: int id })
            { feedback = "関連伝票を参照できません。"; return; }
            var dialog = await HistoryOriginalDetails.LoadAsync(current.DocumentModule, id, this);
            if (dialog == null) { feedback = "関連伝票を参照できません。"; return; }
            dialog.Owner = this; dialog.ShowDialog();
        }
        catch (Exception) { feedback = "関連伝票を開けませんでした。権限と接続を確認してください。"; }
        finally { busy = false; Publish(); }
    }
}

internal sealed record InventoryDetailPresentation(InventoryRowData Row, ICommand CloseCommand)
{
    public InventoryCondition Condition => Row.Condition;
    public IReadOnlyList<InventoryMovementHistoryRow> Movements { get; init; } = [];
    public bool LoadingHistory { get; init; }
    public string HistoryError { get; init; } = "";
    public string Feedback { get; init; } = "";
    public bool ShowEmptyHistory => !LoadingHistory && HistoryError.Length == 0 && Feedback.Length == 0 && Movements.Count == 0;
    public ICommand? HideCommand { get; init; }
    public ICommand? UpdateCommand { get; init; }
    public ICommand? HistoryCommand { get; init; }
    public ICommand? DocumentCommand { get; init; }
    public bool HasShortage => Row.StockState == InventoryStockState.Available && Row.Quantity is >= 0 && Row.SafetyStock > Row.Quantity;
    public string ShortageText => HasShortage ? $"{Row.SafetyStock - Row.Quantity:N0}個不足" : "";
    public string CurrentQuantity => Row.StockState == InventoryStockState.Available && Row.Quantity is >= 0 ? $"{Row.Quantity:N0}個" : Row.QuantityText;
    public string SafetyQuantity => Row.SafetyStock is >= 0 ? $"{Row.SafetyStock:N0}個" : "未設定";
    public string OutstandingQuantity => $"{Row.OutstandingPurchaseQuantity:N0}個";
    public OrderDetailBadge Status => new(Row.ConditionLabel, Row.Condition switch
    { InventoryCondition.Normal => "Success", InventoryCondition.Low => "Warning", InventoryCondition.Empty => "Danger", _ => "Neutral" });
    private static string Value(string? text) => string.IsNullOrWhiteSpace(text) ? "未登録" : text;
    public string JanCode => Value(Row.ProductCode);
    public string Maker => Value(Row.Maker);
    public string Category => Value(Row.Classification);
    public string ModelNumber => Value(Row.ModelNumber);
    public string Color => Value(Row.Color);
}
