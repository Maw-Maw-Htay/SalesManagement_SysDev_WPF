namespace SalesManagement_SysDev;

internal sealed class OrderExportSettingsViewModel(OrderStatusTab tab, int selectedCount, OrderExportScope scope) : ViewModelBase
{
    private int selectionCount = selectedCount;
    private OrderExportCounts? counts;
    private readonly OrderExportScope scope = scope;
    private OrderExportFormat format = OrderExportFormat.Excel;
    private OrderExportContent content = OrderExportContent.List;
    private string? error;
    private bool isChoosingFile;
    private OrderExportScope selectedScope = scope;

    public OrderExportScope Scope
    {
        get => selectedScope;
        set
        {
            if (value == OrderExportScope.Selected && !CanSelectSelected
                || value == OrderExportScope.AllOrders && !CanSelectAllOrders) return;
            if (Set(ref selectedScope, value)) UpdatePreview();
        }
    }

    public bool CanSelectSelected => selectionCount > 0;
    public bool CanSelectAllOrders => tab != OrderStatusTab.Draft;

    public OrderExportFormat Format
    {
        get => format;
        set
        {
            if (!Set(ref format, value)) return;
            if (!CanCombine && Content == OrderExportContent.Combined) Content = OrderExportContent.List;
            Notify(nameof(CanCombine));
            Notify(nameof(CombinedLabel));
            UpdatePreview();
        }
    }

    public OrderExportContent Content
    {
        get => content;
        set
        {
            if (value == OrderExportContent.Combined && !CanCombine) return;
            if (Set(ref content, value)) UpdatePreview();
        }
    }

    public bool IsChoosingFile
    {
        get => isChoosingFile;
        set { if (Set(ref isChoosingFile, value)) Notify(nameof(CanSave)); }
    }

    public string? Error
    {
        get => error;
        set { if (Set(ref error, value)) Notify(nameof(HasError)); }
    }

    public bool HasError => Error != null;
    public bool CanCombine => Format != OrderExportFormat.Csv;
    public bool CanSave => counts != null && SelectedScopeCount > 0 && !IsChoosingFile;
    public string SelectedLabel => $"選択した{(tab == OrderStatusTab.Draft ? "下書き" : "受注")}のみ（{selectionCount:N0}件）";
    public string SearchResultsLabel => $"現在の検索結果すべて（{counts?.SearchResults ?? 0:N0}件）";
    public string AllOrdersLabel => $"すべての受注（{counts?.AllOrders ?? 0:N0}件）";
    public string? TabHint => tab switch
    {
        OrderStatusTab.Draft => "選択行と検索結果は下書きが対象です。",
        OrderStatusTab.Hidden => "選択行と検索結果は非表示の受注が対象です。",
        _ => null
    };
    public string CombinedLabel => Format == OrderExportFormat.Excel ? "受注一覧 ＋ 受注明細（2シート）" : "受注一覧 ＋ 受注明細";

    private string SelectedSubject => tab == OrderStatusTab.Draft ? "選択した下書き" : "選択した受注";
    private int SelectedScopeCount => Scope switch
    {
        OrderExportScope.Selected => selectionCount,
        OrderExportScope.SearchResults => counts?.SearchResults ?? 0,
        OrderExportScope.AllOrders => counts?.AllOrders ?? 0,
        _ => 0
    };

    public string Preview
    {
        get
        {
            if (counts == null) return HasError ? "保存対象の件数を取得できませんでした。" : "保存対象の件数を確認しています…";
            if (SelectedScopeCount == 0) return "保存対象は0件です。別の保存対象を選んでください。";

            var subject = Scope switch
            {
                OrderExportScope.Selected => SelectedSubject,
                OrderExportScope.AllOrders => "すべての受注",
                _ => $"現在の検索結果（{OrderExportRequest.TabLabel(tab)}）"
            };
            var destination = Format switch
            {
                OrderExportFormat.Excel when Content == OrderExportContent.Combined => "1つのExcelブック（2シート：受注一覧・受注明細）",
                OrderExportFormat.Excel => "1つのExcelブック",
                OrderExportFormat.Pdf when Content == OrderExportContent.Combined => "1つのPDF（受注一覧・受注明細の2部構成）",
                OrderExportFormat.Pdf => "1つのPDF",
                _ => "1つのCSV"
            };
            var contents = Content switch
            {
                OrderExportContent.List => "の一覧",
                OrderExportContent.Details => "の商品別明細",
                _ => ""
            };
            return $"{subject}{SelectedScopeCount:N0}件{contents}を{destination}に保存します。";
        }
    }

    internal void SetCounts(OrderExportCounts value)
    {
        counts = value;
        Notify(nameof(SearchResultsLabel));
        Notify(nameof(AllOrdersLabel));
        UpdatePreview();
    }

    internal void SetCountError(string message)
    {
        Error = message;
        Notify(nameof(SearchResultsLabel));
        Notify(nameof(AllOrdersLabel));
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        Notify(nameof(Preview));
        Notify(nameof(CanSave));
    }
}
