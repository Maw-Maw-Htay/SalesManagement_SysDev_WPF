using System.Globalization;

namespace SalesManagement_SysDev;

internal abstract class InventoryDialogModel : ViewModelBase
{
    private string feedback = "";
    private bool busy;
    public abstract string Title { get; }
    public virtual string SaveLabel => "保存";
    public virtual bool NeedsApproval => false;
    public virtual bool IsReadOnly => false;
    public virtual bool HasEdits => false;
    public bool IsBusy { get => busy; set { if (Set(ref busy, value)) Notify(nameof(CanSave)); } }
    public string Feedback { get => feedback; set => Set(ref feedback, value); }
    public bool CanSave => !IsBusy && IsValid;
    protected virtual bool IsValid => false;
    public virtual Task<InventoryWriteResult> SaveAsync(string approvalPassword) =>
        Task.FromResult(new InventoryWriteResult(false, "保存できません。"));
    protected void Changed() => Notify(nameof(CanSave));
}

internal sealed class InventoryAdjustmentLine(int number, InventoryRowData row) : ViewModelBase
{
    private string deltaText = "0";
    public int Number { get; } = number;
    public InventoryRowData Product { get; } = row;
    public string DeltaText
    {
        get => deltaText;
        set
        {
            if (!Set(ref deltaText, value)) return;
            Notify(nameof(AfterText));
            Notify(nameof(Error));
        }
    }

    public int? Delta => InventoryNumberBox.TryParse(DeltaText, out var value) ? value : null;
    private long? After => Product.Quantity + Delta;
    public string AfterText => After?.ToString("N0") ?? "—";
    public string Error => Delta == null ? "整数を入力してください。"
        : After < 0 ? "更新後在庫数は0以上にしてください。"
        : After > int.MaxValue ? "在庫数の上限を超えています。" : "";
    internal InventoryAdjustment ToInput() =>
        new(Product.ProductId, Product.StockId!.Value, (int)Product.Quantity!.Value, Delta!.Value, Product.LastUpdatedAt);
}

internal sealed class InventoryAdjustmentDialogModel : InventoryDialogModel
{
    private readonly Guid batchId = Guid.NewGuid();
    private string reason = "", approver = "";
    private bool hasPassword;
    public override string Title => "在庫更新";
    public override string SaveLabel => "更新を保存";
    public override bool NeedsApproval => true;
    public IReadOnlyList<InventoryAdjustmentLine> Rows { get; }
    public string Reason
    {
        get => reason;
        set
        {
            if (!Set(ref reason, value)) return;
            Notify(nameof(CharacterCount));
            Changed();
        }
    }
    public string Approver
    {
        get => approver;
        set { if (Set(ref approver, value)) Changed(); }
    }
    public bool HasPassword { get => hasPassword; set { if (Set(ref hasPassword, value)) Changed(); } }
    public string CharacterCount => $"{Reason.Length:N0} / 200";
    public int TargetCount => Rows.Count(row => row.Delta is not (null or 0));
    public long Increase => Rows.Sum(row => Math.Max(0L, row.Delta ?? 0));
    public long Decrease => Rows.Sum(row => Math.Max(0L, -(long)(row.Delta ?? 0)));
    public long Net => Increase - Decrease;
    public override bool HasEdits => Reason.Length > 0 || Approver.Length > 0 || HasPassword || Rows.Any(row => row.DeltaText != "0");
    private int ApproverId => int.TryParse(Approver, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;
    protected override bool IsValid => Reason.Trim().Length is > 0 and <= 200 && TargetCount > 0 && Rows.All(row => row.Error.Length == 0)
        && ApproverId > 0 && ApproverId != AppSession.Employee?.EmId && HasPassword;

    public InventoryAdjustmentDialogModel(IReadOnlyList<InventoryRowData> selection)
    {
        Rows = selection.Select((row, index) => new InventoryAdjustmentLine(index + 1, row)).ToArray();
        foreach (var row in Rows)
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(InventoryAdjustmentLine.DeltaText)) return;
                Notify(nameof(TargetCount)); Notify(nameof(Increase)); Notify(nameof(Decrease)); Notify(nameof(Net));
                Changed();
            };
    }

    public override Task<InventoryWriteResult> SaveAsync(string approvalPassword) =>
        InventoryService.AdjustAsync(batchId, Rows.Select(row => row.ToInput()).ToArray(), Reason, ApproverId, approvalPassword);
}

internal sealed class InventoryVisibilityDialogModel(IReadOnlyList<InventoryRowData> selection, bool hide) : InventoryDialogModel
{
    private string? reason;
    private string comment = "";
    public override string Title => hide ? "商品を非表示にする" : "商品を再表示する";
    public override string SaveLabel => hide ? "非表示にする" : "再表示する";
    public bool Hide => hide;
    public string Guide => hide ? "選択した商品を在庫一覧で非表示にします。" : "選択した商品を在庫一覧に再表示します。";
    public IReadOnlyList<string> Reasons => InventoryService.HideReasons;
    public IReadOnlyList<InventoryRowData> Rows { get; } = selection;
    public string? Reason { get => reason; set { if (Set(ref reason, value)) Changed(); } }
    public string Comment { get => comment; set { if (Set(ref comment, value)) Changed(); } }
    public override bool HasEdits => Reason != null || Comment.Length > 0;
    protected override bool IsValid => Rows.Count > 0 && Comment.Length <= 200
        && (!hide || Reason != null && Reasons.Contains(Reason));

    public override Task<InventoryWriteResult> SaveAsync(string approvalPassword) =>
        InventoryService.SetVisibilityAsync(Rows.Select(row => row.ProductId).ToArray(), hide, Reason ?? "", Comment);
}

internal sealed class InventoryReorderDialogModel(InventoryRowData product, InventoryReorderSnapshot snapshot) : InventoryDialogModel
{
    private bool periodic = snapshot.Policy?.Mode == InventoryReorderMode.Periodic;
    private string reorderPoint = (snapshot.Policy?.ReorderPoint ?? product.SafetyStock ?? 0).ToString(CultureInfo.InvariantCulture);
    private string orderQuantity = (snapshot.Policy?.OrderQuantity ?? 0).ToString(CultureInfo.InvariantCulture);
    private string intervalDays = (snapshot.Policy?.IntervalDays ?? 0).ToString(CultureInfo.InvariantCulture);
    private string targetQuantity = (snapshot.Policy?.TargetQuantity ?? 0).ToString(CultureInfo.InvariantCulture);
    private DateTime? nextOrderDate = snapshot.Policy?.NextOrderDate;
    private bool dateError;
    public override string Title => "発注方式設定";
    public InventoryRowData Product { get; } = product;
    public int OutstandingQuantity => snapshot.OutstandingQuantity;
    public bool IsFixed { get => !periodic; set { if (value) IsPeriodic = false; } }
    public bool IsPeriodic
    {
        get => periodic;
        set { if (Set(ref periodic, value)) { Notify(nameof(IsFixed)); InputChanged(); } }
    }
    public string ReorderPoint { get => reorderPoint; set { if (Set(ref reorderPoint, value)) InputChanged(); } }
    public string OrderQuantity { get => orderQuantity; set { if (Set(ref orderQuantity, value)) InputChanged(); } }
    public string IntervalDays { get => intervalDays; set { if (Set(ref intervalDays, value)) InputChanged(); } }
    public string TargetQuantity { get => targetQuantity; set { if (Set(ref targetQuantity, value)) InputChanged(); } }
    public DateTime? NextOrderDate { get => nextOrderDate; set { if (Set(ref nextOrderDate, value)) InputChanged(); } }
    public bool DateError { get => dateError; set { if (Set(ref dateError, value)) InputChanged(); } }

    private InventoryReorderPolicy Policy => IsFixed
        ? new(InventoryReorderMode.FixedQuantity, Parse(ReorderPoint), Parse(OrderQuantity), null, null, null)
        : new(InventoryReorderMode.Periodic, null, null, Parse(IntervalDays), Parse(TargetQuantity), NextOrderDate);
    private static int? Parse(string text) => InventoryNumberBox.TryParse(text, out var value) ? value : null;
    public override bool HasEdits => dirty;
    private bool dirty;
    protected override bool IsValid => (IsFixed || !DateError) && InventoryService.IsValidReorderPolicy(Policy);

    public string Advice
    {
        get
        {
            if (Product.Quantity is not long quantity) return "現在庫を確認できないため、発注目安を計算できません。";
            if (!IsValid) return "発注条件を入力すると目安を表示します。";
            var policy = Policy;
            if (IsFixed)
            {
                if (OutstandingQuantity > 0) return "未入庫の発注があります。二重発注を避けるため、到着予定を確認してください。";
                var suggested = quantity <= policy.ReorderPoint!.Value ? policy.OrderQuantity!.Value : 0;
                return $"追加発注の目安 {suggested:N0}個";
            }
            if (NextOrderDate > DateTime.Today) return $"次回発注予定 {NextOrderDate:yyyy/MM/dd}";
            var gap = Math.Max(0, policy.TargetQuantity!.Value - quantity - OutstandingQuantity);
            return $"未入庫数を差し引いた追加発注の目安 {gap:N0}個";
        }
    }

    private void InputChanged() { dirty = true; Notify(nameof(Advice)); Changed(); }
    public override Task<InventoryWriteResult> SaveAsync(string approvalPassword) =>
        InventoryService.SaveReorderAsync(Product.ProductId, snapshot.Version, Policy);
}

internal sealed class InventoryHistoryDialogModel(
    Func<string, DateTime?, DateTime?, int?, int, Task<InventoryHistoryPage>>? read = null) : InventoryDialogModel
{
    private IReadOnlyList<InventoryHistoryEntry> entries = [];
    private IReadOnlyList<InventoryHistoryActor> actors = [new(0, "すべての担当者")];
    private int page = 1, pageCount = 1;
    private bool dateError;
    public override string Title => "在庫更新履歴";
    public override bool IsReadOnly => true;
    public string ProductSearch { get; set; } = "";
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int SelectedActorId { get; set; }
    public bool DateError { get => dateError; set => Set(ref dateError, value); }
    public IReadOnlyList<InventoryHistoryEntry> Entries { get => entries; private set => Set(ref entries, value); }
    public IReadOnlyList<InventoryHistoryActor> Actors { get => actors; private set => Set(ref actors, value); }
    public string PageText => $"{page} / {pageCount}";
    public bool CanPrevious => !IsBusy && page > 1;
    public bool CanNext => !IsBusy && page < pageCount;

    public async Task LoadAsync(int direction = 0)
    {
        if (IsBusy) return;
        if (DateError || From > To) { Feedback = "開始日と終了日を確認してください。"; return; }
        IsBusy = true;
        Notify(nameof(CanPrevious)); Notify(nameof(CanNext));
        try
        {
            var actor = SelectedActorId;
            var result = await (read ?? InventoryService.SearchHistoryAsync)(ProductSearch, From, To,
                actor == 0 ? null : actor, direction == 0 ? 1 : page + direction);
            Entries = result.Entries;
            var nextActors = new[] { new InventoryHistoryActor(0, "すべての担当者") }.Concat(result.Actors).ToArray();
            if (!Actors.SequenceEqual(nextActors)) Actors = nextActors;
            SelectedActorId = actor;
            Notify(nameof(SelectedActorId));
            page = result.Page;
            pageCount = Math.Max(1, (result.Count - 1) / result.PageSize + 1);
            Notify(nameof(PageText));
            Feedback = result.Count == 0 ? "条件に一致する履歴がありません。" : "";
        }
        catch (InvalidOperationException ex) when (ex.Message == InventoryService.HistoryStorageNotReady)
        {
            Feedback = InventoryService.HistoryStorageNotReady;
        }
        catch (UnauthorizedAccessException ex)
        {
            Feedback = ex.Message;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            Feedback = "更新履歴を読み込めませんでした。";
        }
        finally { IsBusy = false; Notify(nameof(CanPrevious)); Notify(nameof(CanNext)); }
    }
}

