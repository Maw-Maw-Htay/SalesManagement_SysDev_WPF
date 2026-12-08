namespace SalesManagement_SysDev;

internal sealed class OrderExportSettingsViewModel(OrderStatusTab tab, int selectedCount) : ViewModelBase
{
    private int selectionCount = selectedCount;
    private OrderExportCounts? counts;
    private OrderExportScope scope = selectedCount > 0 ? OrderExportScope.Selected : OrderExportScope.SearchResults;
    private OrderExportFormat format = OrderExportFormat.Excel;
    private OrderExportContent content = OrderExportContent.List;
    private string? error;
    private bool isChoosingFile;

    public OrderExportScope Scope
    {
        get => scope;
        set { if (Set(ref scope, value)) UpdatePreview(); }
    }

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
    public bool CanSelectChecked => selectionCount > 0;
    public bool CanCombine => Format != OrderExportFormat.Csv;
    public bool CanSave => counts != null && SelectedScopeCount > 0 && !IsChoosingFile;
    public string SelectedLabel => $"{SelectedSubject}のみ（{selectionCount:N0}件）";
    public string SearchLabel => CountLabel("現在の検索結果すべて", counts?.SearchResults);
    public string AllLabel => CountLabel("すべての受注", counts?.All);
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
        _ => counts?.All ?? 0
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
                OrderExportScope.SearchResults => $"現在の検索結果（{OrderExportRequest.TabLabel(tab)}）",
                _ => "参照できる表示中の受注"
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
        Notify(nameof(SearchLabel));
        Notify(nameof(AllLabel));
        UpdatePreview();
    }

    internal void UpdateSelectionCount(int count)
    {
        if (selectionCount == count) return;
        selectionCount = count;
        if (!CanSelectChecked && Scope == OrderExportScope.Selected) Scope = OrderExportScope.SearchResults;
        Notify(nameof(SelectedLabel));
        Notify(nameof(CanSelectChecked));
        UpdatePreview();
    }

    internal void SetCountError(string message)
    {
        Error = message;
        Notify(nameof(SearchLabel));
        Notify(nameof(AllLabel));
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        Notify(nameof(Preview));
        Notify(nameof(CanSave));
    }

    private string CountLabel(string label, int? count) => count is int value ? $"{label}（{value:N0}件）"
        : $"{label}（{(HasError ? "確認できません" : "確認中…")}）";
}
