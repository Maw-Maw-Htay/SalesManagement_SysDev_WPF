
namespace SalesManagement_SysDev;

public sealed record HomeAction(string Title, string Icon, string Target);
public sealed record HomeActionGroup(string Title, string Icon, IReadOnlyList<HomeAction> Items);
public sealed record HomeMetric(string Title, string Icon, string Value, string Detail, string Color,
    string Background, string Target, bool Enabled, string Hint, double Progress = 0, bool ShowProgress = false)
{
    public string BorderColor => Color switch { "#208040" => "#B6DDBB", "#C52C35" => "#F1C4C8", _ => "#C8DEF3" };
    public string ValueColor => Color == "#C52C35" ? Color : "#0C1E3C";
}
public sealed record HomeAlert(string Title, string Description, string Value, string Color, string Background,
    string Target, bool Enabled, int? Count = null)
{
    public string DisplayColor => Count == 0 ? "#208040" : Count == null ? "#64748B" : Color;
    public string DisplayBackground => Count == 0 ? "#EDF8F0" : Count == null ? "#F1F4F8" : Background;
    public string StatusDescription => Count == 0 ? "現在、対象の項目はありません。" : Count == null ? "データ未取得、または閲覧権限がありません。" : Description;
}

public sealed class HomeViewModel : ViewModelBase
{
    private readonly Action<string> navigate;
    private CancellationTokenSource? request;
    private HomeDashboardData? data;
    private bool isLoading, month;
    private string feedback = "", updated = "最終更新：未取得";
    private IReadOnlyList<HomeMetric> metrics = [];
    private IReadOnlyList<HomeAlert> alerts = [];
    private IReadOnlyList<HomeSalesPoint> chartPoints = [];
    public string Updated { get => updated; private set => Set(ref updated, value); }
    public string Feedback { get => feedback; private set => Set(ref feedback, value); }
    public bool IsLoading { get => isLoading; private set { Set(ref isLoading, value); RefreshCommand.Refresh(); } }
    public bool IsMonth { get => month; set { if (Set(ref month, value)) { Notify(nameof(IsWeek)); UpdateChart(); } } }
    public bool IsWeek { get => !month; set { if (value) IsMonth = false; } }
    public IReadOnlyList<HomeMetric> Metrics { get => metrics; private set => Set(ref metrics, value); }
    public IReadOnlyList<HomeAlert> Alerts { get => alerts; private set => Set(ref alerts, value); }
    public IReadOnlyList<HomeSalesPoint> ChartPoints
    {
        get => chartPoints;
        private set { Set(ref chartPoints, value); Notify(nameof(PeriodSalesTotal)); Notify(nameof(PeriodSalesLabel)); }
    }
    public string PeriodSalesLabel => IsMonth ? "今月の売上合計" : "直近7日間の売上合計";
    public string PeriodSalesTotal => data != null && CanNavigate("売上管理") ? $"¥{ChartPoints.Sum(p => p.Amount):N0}" : "—";
    public IReadOnlyList<HomeActionGroup> Groups { get; }
    public RelayCommand NavigateCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public HomeViewModel(Action<string> navigate)
    {
        this.navigate = navigate;
        NavigateCommand = new(p => { if (p is string target && CanNavigate(target.Split('|')[0])) this.navigate(target); });
        RefreshCommand = new(async () => await RefreshAsync(), () => !IsLoading);
        HomeAction[] Actions(params (string Name, string Icon)[] items) => items
            .Where(i => CanNavigate(i.Name)).Select(i => new HomeAction(i.Name, i.Icon, i.Name)).ToArray();
        Groups = new HomeActionGroup[]
        {
            new("販売業務", "Sales", Actions(("受注管理", "Order"), ("注文管理", "Details"), ("売上管理", "Sales"))),
            new("在庫・物流業務", "Product", Actions(("在庫管理", "Inventory"), ("発注管理", "Purchase"), ("入庫管理", "Inbound"),
                ("出庫管理", "Outbound"), ("入荷管理", "Arrival"), ("出荷管理", "Shipment"))),
            new("マスタ・その他", "Customer", Actions(("顧客管理", "Customer"), ("商品管理", "Product"), ("社員管理", "Employee"), ("履歴管理", "History")))
        }.Where(g => g.Items.Count > 0).ToArray();
        UpdateCards();
    }
    private static bool CanNavigate(string page) => AppSession.Employee is { EmFlag: 0 } && page switch
    {
        "受注管理" or "注文管理" or "売上管理" or "入荷管理" or "出荷管理" => AppSession.IsAdmin || AppSession.IsSales,
        "在庫管理" or "発注管理" or "入庫管理" or "出庫管理" => AppSession.IsAdmin || AppSession.IsLogistics,
        "顧客管理" => CustomerService.CanView,
        "商品管理" => ProductService.CanView,
        "社員管理" => AppSession.IsAdmin,
        "履歴管理" => AppSession.IsAdmin || AppSession.IsSales || AppSession.IsLogistics,
        _ => false
    };
    public async Task RefreshAsync()
    {
        if (IsLoading) return;
        request = new();
        IsLoading = true;
        Feedback = "業務状況を取得しています…";
        try
        {
            data = await HomeDashboardService.LoadAsync(request.Token);
            Updated = $"最終更新：{DateTime.Now:HH:mm}";
            Feedback = "";
            UpdateCards(); UpdateChart();
        }
        catch (OperationCanceledException) { Feedback = "更新を中断しました。更新ボタンで再取得できます。"; }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("ホームの取得に失敗: {0}", ex);
            data = null; UpdateCards(); UpdateChart();
            Feedback = "業務状況を取得できませんでした。接続・ログイン状態を確認して更新してください。";
            Updated = "最終更新：取得失敗";
        }
        finally { IsLoading = false; request?.Dispose(); request = null; }
    }
    public void StopLoading() => request?.Cancel();
    private static string Count(int? n, string unit = "件") => n.HasValue ? $"{n:N0} {unit}" : "—";
    private void UpdateCards()
    {
        var sales = CanNavigate("売上管理"); var inventory = CanNavigate("在庫管理");
        var delta = data == null ? "データ未取得" : data.PreviousSales == 0 ? "前営業日比：比較対象なし"
            : $"前営業日比 {(data.Sales - data.PreviousSales) / data.PreviousSales:+0.0%;-0.0%;0.0%}";
        var progress = data?.Scheduled > 0 ? 100d * data.Completed!.Value / data.Scheduled.Value : 0;
        const string planHint = "受注の納品希望日が本日の受注数。表示中の確定済み出荷がある受注を完了として集計。";
        Metrics = new HomeMetric[]
        {
            new("本日の売上", "Sales", sales && data != null ? $"¥{data.Sales:N0}" : "—", sales ? delta : "閲覧権限がありません", "#208040", "#F3FAF3", "売上管理|today", sales, "保存済み売上明細金額の合計。前営業日は土日を除く直近日（祝日を除外しません）。"),
            new("未確定受注", "Order", Count(data?.Pending), sales ? "確認・確定が必要です" : "閲覧権限がありません", "#0085D5", "#F2F8FF", "受注管理|pending", sales, "表示中・未確定の受注数"),
            new("本日の出荷予定", "Shipment", Count(data?.Scheduled), sales ? data == null ? "データ未取得" : $"出荷完了 {Count(data.Completed)}（進捗 {progress:0}%）" : "閲覧権限がありません", "#0085D5", "#F4F9FF", "受注管理|due", sales, planHint, progress, sales && data != null),
            new("在庫不足", "Product", Count(data?.LowStock, "商品"), inventory ? "安全在庫を下回っています" : "閲覧権限がありません", "#C52C35", "#FFF6F6", "在庫管理|low", inventory, "安全在庫未満の商品数（安全在庫が正の在庫切れ商品を含む）。商品単位の共通在庫。")
        };
        Alerts = new HomeAlert[]
        {
            new("納期超過の受注", "納期を過ぎた未出荷の受注です。", Count(data?.Overdue), "#C52C35", "#FFF0F1", "受注管理|overdue", sales, data?.Overdue),
            new("在庫切れの商品", "在庫数が0の商品です。", Count(data?.EmptyStock, "商品"), "#C52C35", "#FFF0F1", "在庫管理|empty", inventory, data?.EmptyStock),
            new("安全在庫未満の商品", "補充・発注が必要な商品です。", Count(data?.LowStock, "商品"), "#B87500", "#FFF6E5", "在庫管理|low", inventory, data?.LowStock),
            new("本日中に出荷が必要", "本日納品希望の未出荷受注です。", Count(data?.Due), "#007CC8", "#EAF5FF", "受注管理|due", sales, data?.Due)
        };
    }
    private void UpdateChart()
    {
        if (data == null || !CanNavigate("売上管理")) { ChartPoints = []; return; }
        var today = DateTime.Today;
        var start = IsMonth ? new DateTime(today.Year, today.Month, 1) : today.AddDays(-6);
        ChartPoints = Enumerable.Range(0, (today - start).Days + 1).Select(i => start.AddDays(i))
            .Select(d => new HomeSalesPoint(d, data.SalesPoints.Where(p => p.Date == d).Sum(p => p.Amount))).ToArray();
    }
}
