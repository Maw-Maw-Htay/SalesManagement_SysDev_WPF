using System.Collections.ObjectModel;
using System.Globalization;

namespace SalesManagement_SysDev;

public sealed record SalesPeriodOption(string Key, string Name);
public sealed record SalesRankingCategoryOption(string Key, string Name);

public sealed class SalesMonthBar
{
    public string MonthText { get; }
    public string AmountText { get; }
    public string CountText { get; }
    public double BarHeight { get; }

    public SalesMonthBar(SalesMonthPoint point, double barHeight)
    {
        MonthText = point.Month.ToString("yyyy/MM", CultureInfo.GetCultureInfo("ja-JP"));
        AmountText = SalesManagementViewModel.FormatCurrency(point.Amount);
        CountText = $"{point.Count:N0}件";
        BarHeight = barHeight;
    }
}

public sealed record SalesRankingDisplayRow(int Rank, string Name, string AmountText, string CountText,
    string MetricText);

public sealed class SalesAnalyticsViewModel : ViewModelBase
{
    private IReadOnlyList<SalesRecord> sales = [];
    private DateTime? chartStartDate;
    private DateTime? chartEndDate;
    private DateTime? rankingStartDate;
    private DateTime? rankingEndDate;
    private string rankingPeriodKey = "thisMonth";
    private string rankingCategoryKey = "customer";
    private string chartError = "";
    private string rankingError = "";
    private string comparisonText = "";

    public IReadOnlyList<SalesPeriodOption> RankingPeriods { get; } =
    [
        new("thisMonth", "今月"), new("lastMonth", "先月"), new("thisYear", "今年"), new("custom", "期間指定")
    ];

    public IReadOnlyList<SalesRankingCategoryOption> RankingCategories { get; } =
    [
        new("customer", "顧客別"), new("employee", "担当社員別"), new("office", "営業所別")
    ];

    public ObservableCollection<SalesMonthBar> Months { get; } = [];
    public ObservableCollection<SalesRankingDisplayRow> RankingRows { get; } = [];

    public DateTime? ChartStartDate
    {
        get => chartStartDate;
        set
        {
            var month = value.HasValue ? new DateTime(value.Value.Year, value.Value.Month, 1) : (DateTime?)null;
            if (Set(ref chartStartDate, month)) RefreshChart();
        }
    }

    public DateTime? ChartEndDate
    {
        get => chartEndDate;
        set
        {
            var month = value.HasValue
                ? new DateTime(value.Value.Year, value.Value.Month, DateTime.DaysInMonth(value.Value.Year, value.Value.Month))
                : (DateTime?)null;
            if (Set(ref chartEndDate, month)) RefreshChart();
        }
    }

    public DateTime? RankingStartDate
    {
        get => rankingStartDate;
        set { if (Set(ref rankingStartDate, value?.Date)) { Notify(nameof(IsCustomRankingPeriod)); RefreshRanking(); } }
    }

    public DateTime? RankingEndDate
    {
        get => rankingEndDate;
        set { if (Set(ref rankingEndDate, value?.Date)) { Notify(nameof(IsCustomRankingPeriod)); RefreshRanking(); } }
    }

    public string RankingPeriodKey
    {
        get => rankingPeriodKey;
        set
        {
            if (!Set(ref rankingPeriodKey, value ?? "thisMonth")) return;
            if (rankingPeriodKey == "custom")
            {
                var today = DateTime.Today;
                rankingStartDate ??= new DateTime(today.Year, today.Month, 1);
                rankingEndDate ??= today;
                Notify(nameof(RankingStartDate)); Notify(nameof(RankingEndDate));
            }
            Notify(nameof(IsCustomRankingPeriod));
            RefreshRanking();
        }
    }

    public string RankingCategoryKey
    {
        get => rankingCategoryKey;
        set { if (Set(ref rankingCategoryKey, value ?? "customer")) RefreshRanking(); }
    }

    public bool IsCustomRankingPeriod => RankingPeriodKey == "custom";
    public string ChartError
    {
        get => chartError;
        private set
        {
            if (!Set(ref chartError, value)) return;
            Notify(nameof(HasChartError));
        }
    }
    public bool HasChartError => ChartError.Length > 0;
    public string RankingError
    {
        get => rankingError;
        private set
        {
            if (!Set(ref rankingError, value)) return;
            Notify(nameof(RankingEmptyMessage));
            Notify(nameof(HasRankingError));
        }
    }
    public bool HasRankingError => RankingError.Length > 0;
    public string ComparisonText { get => comparisonText; private set => Set(ref comparisonText, value); }
    public bool HasRankingRows => RankingRows.Count > 0;
    public bool ShowRankingEmpty => !HasRankingRows && !HasRankingError;
    public string RankingEmptyMessage => RankingError.Length > 0 ? RankingError : "指定期間の売上データはありません。";
    public string RankingMetricHeader => RankingCategoryKey == "employee" ? "平均売上金額" : "売上構成比";

    public SalesAnalyticsViewModel(IReadOnlyList<SalesRecord> authorizedSales)
    {
        var today = DateTime.Today;
        chartStartDate = new DateTime(today.Year, today.Month, 1).AddMonths(-11);
        chartEndDate = new DateTime(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
        rankingStartDate = new DateTime(today.Year, today.Month, 1);
        rankingEndDate = today;
        UpdateSalesSnapshot(authorizedSales);
    }

    public void UpdateSalesSnapshot(IReadOnlyList<SalesRecord> authorizedSales)
    {
        sales = authorizedSales.ToArray();
        RefreshChart();
        RefreshRanking();
    }

    private void RefreshChart()
    {
        Months.Clear();
        ChartError = "";
        if (!chartStartDate.HasValue || !chartEndDate.HasValue)
        {
            ChartError = "グラフの開始日と終了日を指定してください。";
            ComparisonText = "";
            Notify(nameof(HasMonths));
            return;
        }
        if (chartStartDate.Value.Date > chartEndDate.Value.Date)
        {
            ChartError = "開始日は終了日以前の日付を指定してください。";
            ComparisonText = "";
            Notify(nameof(HasMonths));
            return;
        }

        var points = SalesService.BuildMonthlySeries(sales, chartStartDate.Value, chartEndDate.Value);
        var maximum = points.Count == 0 ? 0m : points.Max(x => x.Amount);
        foreach (var point in points)
        {
            var height = maximum <= 0m || point.Amount <= 0m ? 0d : Math.Max(3d, (double)(point.Amount / maximum) * 126d);
            Months.Add(new SalesMonthBar(point, height));
        }
        Notify(nameof(HasMonths));
        RefreshComparison(points);
    }

    private void RefreshComparison(IReadOnlyList<SalesMonthPoint> points)
    {
        if (points.Count == 0) { ComparisonText = "前月比較: —"; return; }
        var latestMonth = points[^1].Month;
        var currentAmount = points[^1].Amount;
        var previousMonth = latestMonth.AddMonths(-1);
        var previousAmount = sales.Where(x => x.ManagementFlag == SalesService.ActiveFlag
                && x.SaleDate.Year == previousMonth.Year && x.SaleDate.Month == previousMonth.Month)
            .Sum(x => x.Amount);
        var difference = currentAmount - previousAmount;
        var signedAmount = difference.ToString("+#,##0;-#,##0;0", CultureInfo.GetCultureInfo("ja-JP"));
        var percent = previousAmount == 0m ? "前月0円" : (difference / previousAmount * 100m)
            .ToString("+0.0;-0.0;0.0", CultureInfo.GetCultureInfo("ja-JP")) + "%";
        ComparisonText = $"{latestMonth:yyyy年M月}の前月比: {signedAmount}円（{percent}）";
    }

    private void RefreshRanking()
    {
        RankingRows.Clear();
        RankingError = "";
        if (!TryResolveRankingRange(out var start, out var end))
        {
            RankingError = "ランキング期間の開始日と終了日を確認してください。";
            Notify(nameof(HasRankingRows)); Notify(nameof(ShowRankingEmpty)); Notify(nameof(RankingMetricHeader));
            return;
        }

        var category = RankingCategoryKey switch
        {
            "employee" => SalesRankingCategory.Employee,
            "office" => SalesRankingCategory.Office,
            _ => SalesRankingCategory.Customer
        };
        foreach (var entry in SalesService.BuildRanking(sales, start, end, category))
        {
            var metric = category == SalesRankingCategory.Employee
                ? SalesManagementViewModel.FormatCurrency(entry.AverageAmount)
                : entry.SharePercent.ToString("0.0", CultureInfo.GetCultureInfo("ja-JP")) + "%";
            RankingRows.Add(new(entry.Rank, entry.Name, SalesManagementViewModel.FormatCurrency(entry.Amount),
                $"{entry.Count:N0}件", metric));
        }
        Notify(nameof(HasRankingRows)); Notify(nameof(ShowRankingEmpty)); Notify(nameof(RankingMetricHeader));
    }

    private bool TryResolveRankingRange(out DateTime start, out DateTime end)
    {
        var today = DateTime.Today;
        switch (RankingPeriodKey)
        {
            case "lastMonth":
                end = new DateTime(today.Year, today.Month, 1).AddDays(-1);
                start = new DateTime(end.Year, end.Month, 1);
                return true;
            case "thisYear":
                start = new DateTime(today.Year, 1, 1);
                end = today;
                return true;
            case "custom":
                start = rankingStartDate?.Date ?? DateTime.MinValue;
                end = rankingEndDate?.Date ?? DateTime.MinValue;
                return rankingStartDate.HasValue && rankingEndDate.HasValue && start <= end;
            default:
                start = new DateTime(today.Year, today.Month, 1);
                end = today;
                return true;
        }
    }

    public bool HasMonths => Months.Count > 0;
}
