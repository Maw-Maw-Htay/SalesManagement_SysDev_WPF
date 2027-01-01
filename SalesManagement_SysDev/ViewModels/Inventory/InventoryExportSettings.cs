namespace SalesManagement_SysDev;

internal sealed class InventoryExportSettings(bool print = false) : ManagementExportSettings
{
    private InventoryReportData? data;
    private OrderExportScope scope = OrderExportScope.SearchResults;
    private OrderExportFormat format = OrderExportFormat.Excel;
    private OrderExportContent content;
    private bool busy;
    private string? error;
    public override string DialogTitle => print ? "印刷設定" : base.DialogTitle;
    public override string ScopeTitle => print ? "印刷対象" : base.ScopeTitle;
    public override string ActionLabel => print ? "プレビュー" : base.ActionLabel;
    public override bool CanChooseOptions => !IsChoosingFile;
    public override bool ShowFormats => !print;
    public override string FirstContentLabel => "在庫一覧表";
    public override string SecondContentLabel => "実地棚卸表（棚卸作業用）";
    public override string CombinedLabel => "在庫不足リスト（在庫不足・在庫切れ）";
    public override bool CanCombine => true;
    public override bool ShowFormatHint => Content == OrderExportContent.Details;
    public override string FormatHint => "実地棚卸表はPDF専用です。印刷し、実在庫数・差異・備考を手書きで記入します。";
    public override bool CanExcel => !print && Content != OrderExportContent.Details;
    public override bool CanCsv => CanExcel;
    public override bool CanSelectAllRecords => true;
    public override OrderExportScope Scope { get => scope; set { if (Enum.IsDefined(value) && (value != OrderExportScope.Selected || CanSelectSelected) && Set(ref scope, value)) Update(); } }
    public override OrderExportFormat Format
    {
        get => print ? OrderExportFormat.Pdf : format;
        set { if (Enum.IsDefined(value) && InventoryReports.Supports(Report, value) && Set(ref format, value)) Update(); }
    }
    public override OrderExportContent Content
    {
        get => content;
        set
        {
            if (!Enum.IsDefined(value) || !Set(ref content, value)) return;
            if (Content == OrderExportContent.Details) format = OrderExportFormat.Pdf;
            foreach (var name in new[] { nameof(Format), nameof(CanExcel), nameof(CanCsv), nameof(ShowFormatHint) }) Notify(name);
            Update();
        }
    }
    internal InventoryReportKind Report => Content switch { OrderExportContent.Details => InventoryReportKind.CountSheet, OrderExportContent.Combined => InventoryReportKind.Shortage, _ => InventoryReportKind.List };
    internal IReadOnlyList<InventoryReportRow> Rows => data?.Rows(Scope, Report) ?? [];
    public override bool CanSelectSelected => data?.Selected.Count > 0;
    public override bool IsChoosingFile { get => busy; set { if (Set(ref busy, value)) { Notify(nameof(CanChooseOptions)); Update(); } } }
    public override string? Error { get => error; set { if (Set(ref error, value)) { Notify(nameof(HasError)); Update(); } } }
    public override bool HasError => Error != null;
    public override bool CanSave => data != null && Rows.Count > 0 && !IsChoosingFile && InventoryReports.Supports(Report, Format);
    public override string SelectedLabel => $"選択した在庫のみ（{data?.Selected.Count ?? 0:N0}件）";
    public override string SearchResultsLabel => $"現在の検索結果すべて（{data?.Search.Count ?? 0:N0}件）";
    public override string AllScopeLabel => $"すべての在庫（{data?.All.Count ?? 0:N0}件）";
    public override string? TabHint => data is { SettingsAvailable: false } ? "発注方式・補充数量の設定テーブルが未準備です。数量は補完しません。" : null;
    public override string Preview
    {
        get
        {
            if (data == null) return HasError ? "対象件数を取得できませんでした。" : "対象件数を確認しています…";
            if (Rows.Count == 0) return Report == InventoryReportKind.Shortage
                ? "現在の対象には在庫不足・在庫切れの商品がありません。別の対象範囲を選んでください。"
                : "出力できる在庫がありません。別の対象範囲を選んでください。";
            var action = print ? "印刷プレビューに表示" : ManagementExportFiles.FormatName(Format) + "形式で保存";
            if (Report == InventoryReportKind.Shortage)
                return $"{ScopeText}から在庫不足・在庫切れの商品{Rows.Count:N0}件を抽出し、{action}します。";
            return $"{ScopeText}{Rows.Count:N0}件の{InventoryReports.Title(Report)}を{action}します。"
                + (Report == InventoryReportKind.CountSheet ? "実在庫数・差異・備考は空欄になります。" : "");
        }
    }
    internal string ScopeText => Scope switch { OrderExportScope.Selected => "選択した在庫", OrderExportScope.AllOrders => "すべての在庫", _ => "現在の検索結果" };
    internal void SetData(InventoryReportData value)
    {
        data = value;
        foreach (var name in new[] { nameof(Scope), nameof(SelectedLabel), nameof(SearchResultsLabel), nameof(AllScopeLabel), nameof(CanSelectSelected), nameof(TabHint) }) Notify(name);
        Update();
    }
    private void Update() { Notify(nameof(Preview)); Notify(nameof(CanSave)); }
}
