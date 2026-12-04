using System.Reflection;
using System.IO;
using System.Text;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static int checks;
    private static async Task<int> Main(string[] args)
    {
        try
        {
            if (args is ["--benchmark-isolated"])
            {
                BenchmarkIsolatedSalesDirectory();
                return 0;
            }
            CheckSearchAndFormatting();
            CheckMonthlyVisibleSummary();
            CheckAnalytics();
            await CheckCsvOutputAsync();
            CheckPermissionsAndHideValidation();
            Console.WriteLine($"PASS: {checks} sales management checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { AppSession.Employee = null; }
    }

    private static void CheckAnalytics()
    {
        var sales = new[]
        {
            Sale(1, new DateTime(2025, 2, 2), 1, "顧客A", 4, "社員A", 8, "営業所A", 400m),
            Sale(2, new DateTime(2025, 2, 18), 1, "顧客A", 4, "社員A", 9, "営業所B", 100m),
            Sale(3, new DateTime(2025, 3, 10), 2, "顧客B", 5, "社員B", 8, "営業所A", 300m),
            Sale(4, new DateTime(2025, 3, 12), 3, "非表示顧客", 6, "非表示社員", 9, "営業所B", 900m)
                with { ManagementFlag = SalesService.HiddenFlag }
        };

        var monthly = SalesService.BuildMonthlySeries(sales, new DateTime(2025, 2, 1), new DateTime(2025, 4, 30));
        Check(monthly.Count == 3, "monthly chart creates every month in the selected range");
        Check(monthly[0] == new SalesMonthPoint(new DateTime(2025, 2, 1), 2, 500m), "monthly chart groups stored totals and counts");
        Check(monthly[1] == new SalesMonthPoint(new DateTime(2025, 3, 1), 1, 300m), "monthly chart excludes hidden records");
        Check(monthly[2] == new SalesMonthPoint(new DateTime(2025, 4, 1), 0, 0m), "monthly chart fills empty months with zero");

        var customers = SalesService.BuildRanking(sales, new DateTime(2025, 2, 1), new DateTime(2025, 3, 31), SalesRankingCategory.Customer);
        Check(customers.Count == 2 && customers[0].Name == "顧客A" && customers[0].Amount == 500m
            && customers[0].Count == 2 && customers[0].SharePercent == 62.5m, "customer ranking sorts totals and calculates share");
        var employees = SalesService.BuildRanking(sales, new DateTime(2025, 2, 1), new DateTime(2025, 3, 31), SalesRankingCategory.Employee);
        Check(employees[0].Name == "社員A" && employees[0].Amount == 500m && employees[0].AverageAmount == 250m,
            "employee ranking calculates average sale amount");
        var offices = SalesService.BuildRanking(sales, new DateTime(2025, 2, 1), new DateTime(2025, 3, 31), SalesRankingCategory.Office);
        Check(offices[0].Name == "営業所A" && offices[0].Amount == 700m && offices[0].SharePercent == 87.5m,
            "office ranking aggregates sales and calculates share");

        var many = Enumerable.Range(1, 12).Select(i => Sale(i, new DateTime(2025, 2, 1), i,
            $"顧客{i:00}", 1, "担当", 1, "営業所", i * 10m)).ToArray();
        var topTen = SalesService.BuildRanking(many, new DateTime(2025, 2, 1), new DateTime(2025, 2, 28), SalesRankingCategory.Customer);
        Check(topTen.Count == 10 && topTen[0].Amount == 120m && topTen[0].Rank == 1 && topTen[9].Amount == 30m,
            "ranking returns the ten highest totals in descending order");
        var emptyAnalytics = new SalesAnalyticsViewModel([]);
        Check(!emptyAnalytics.HasRankingRows && emptyAnalytics.RankingEmptyMessage.Contains("ありません", StringComparison.Ordinal),
            "empty rankings provide a helpful no-data message");

        var criteria = new SalesSearchCriteria("顧客A", new DateTime(2025, 2, 1), new DateTime(2025, 2, 28),
            4, 8, 300m, 500m);
        var filtered = SalesFilter.Filter(sales, criteria, SalesStatusTab.Visible);
        Check(filtered.Count == 1 && filtered[0].Id == 1, "shared list filters return all matching visible records");
        Check(SalesFilter.Filter(sales, criteria with { Keyword = "", EndDate = new DateTime(2025, 3, 31), EmployeeId = null, OfficeId = null,
            MinimumAmount = null, MaximumAmount = null }, SalesStatusTab.Hidden).Count == 1,
            "shared list filters honor the hidden status tab");
        var allMatching = new[]
        {
            Sale(10, new DateTime(2025, 2, 5), 1, "顧客A", 4, "社員A", 8, "営業所A", 400m),
            Sale(11, new DateTime(2025, 2, 20), 1, "顧客A", 4, "社員A", 8, "営業所A", 350m)
        };
        Check(SalesFilter.Filter(allMatching, criteria, SalesStatusTab.Visible).Count == 2,
            "CSV filter source includes every matching record rather than one displayed row");

        var thisMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var analytics = new SalesAnalyticsViewModel([
            Sale(20, thisMonth.AddMonths(-1), 1, "顧客", 4, "社員", 8, "営業所", 300m),
            Sale(21, thisMonth, 1, "顧客", 4, "社員", 8, "営業所", 500m)
        ]);
        Check(analytics.Months.Count == 12, "analytics window defaults to the latest twelve months");
        Check(analytics.ComparisonText.Contains("+200円", StringComparison.Ordinal)
            && analytics.ComparisonText.Contains("+66.7%", StringComparison.Ordinal),
            "analytics window compares the last displayed month with its previous month");
    }

    private static async Task CheckCsvOutputAsync()
    {
        AppSession.Employee = Employee("管理者");
        var sale = Sale(1, new DateTime(2025, 2, 1), 1, "=1+1,\"x\"\n二行目", 2,
            "社員, \"一\"", 3, "東京営業所", 1234m);
        using var text = new StringWriter();
        await SalesService.WriteCsvAsync([sale], text);
        var csv = text.ToString();
        Check(csv.StartsWith("売上番号,売上日,注文番号,顧客名,担当社員,営業所,売上金額,管理状態", StringComparison.Ordinal),
            "CSV writes the expected Japanese header");
        Check(csv.Contains("\"'=1+1,\"\"x\"\"\n二行目\"", StringComparison.Ordinal),
            "CSV quotes commas, newlines, quotes, and formula-like text safely");
        Check(csv.Contains("\"社員, \"\"一\"\"\"", StringComparison.Ordinal), "CSV escapes embedded quotation marks");

        using var bytes = new MemoryStream();
        await using (var writer = new StreamWriter(bytes, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), 1024, leaveOpen: true))
        {
            await SalesService.WriteCsvAsync([sale], writer);
            await writer.FlushAsync();
        }
        var output = bytes.ToArray();
        Check(output.Length >= 3 && output[0] == 0xEF && output[1] == 0xBB && output[2] == 0xBF,
            "CSV stream starts with a UTF-8 BOM for Excel");
        var decoded = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetString(output, 0, output.Length);
        Check(decoded.StartsWith("\uFEFF売上番号,売上日", StringComparison.Ordinal), "BOM CSV round-trips its Japanese header as UTF-8");
        AppSession.Employee = null;
    }

    private static SalesRecord Sale(int id, DateTime date, int customerId, string customerName,
        int employeeId, string employeeName, int officeId, string officeName, decimal amount) =>
        new(id, date, id + 100, customerId, customerName, officeId, officeName, employeeId, employeeName,
            SalesService.ActiveFlag, null, 1, amount);

    private static void CheckSearchAndFormatting()
    {
        var sale = new SalesRecord(12, new DateTime(2026, 10, 31, 23, 59, 59), 25, 8,
            "株式会社サンプル", 5, "北大阪営業所", 11, "田中 太郎", 0, null, 2, 165_000m);
        var criteria = new SalesSearchCriteria("サンプル", new DateTime(2026, 10, 1), new DateTime(2026, 10, 31),
            11, 5, 150_000m, 170_000m);
        Check(SalesFilter.Matches(sale, criteria, SalesStatusTab.Visible), "combined filters match an authorized visible sale");
        Check(SalesFilter.Matches(sale, criteria with { Keyword = "SL-1" }, SalesStatusTab.Visible), "sale numbers support partial prefixed search");
        Check(SalesFilter.Matches(sale, criteria with { Keyword = "ORD-2" }, SalesStatusTab.Visible), "order numbers support partial prefixed search");
        Check(SalesFilter.Matches(sale, criteria with { Keyword = "C-8" }, SalesStatusTab.Visible), "customer codes support partial prefixed search");
        Check(SalesFilter.Matches(sale, criteria with { Keyword = "" }, SalesStatusTab.Visible), "end-date search includes the entire selected date");
        Check(!SalesFilter.Matches(sale, criteria with { EndDate = new DateTime(2026, 10, 30) }, SalesStatusTab.Visible), "end-date search excludes later dates");
        Check(!SalesFilter.Matches(sale, criteria with { EmployeeId = 12 }, SalesStatusTab.Visible), "employee filter excludes other employees");
        Check(!SalesFilter.Matches(sale, criteria with { OfficeId = 4 }, SalesStatusTab.Visible), "office filter excludes other offices");
        Check(!SalesFilter.Matches(sale, criteria with { MinimumAmount = 165_001m }, SalesStatusTab.Visible), "minimum amount filters stored sale totals");

        var hidden = sale with { ManagementFlag = SalesService.HiddenFlag, HiddenReason = "重複登録" };
        Check(SalesFilter.Matches(hidden, criteria with { Keyword = "" }, SalesStatusTab.Hidden), "hidden tab includes logically hidden sales");
        Check(!SalesFilter.Matches(hidden, criteria with { Keyword = "" }, SalesStatusTab.Visible), "visible tab excludes hidden sales");
        Check(SalesFilter.Validate(criteria with { StartDate = new DateTime(2026, 11, 1) }) != null, "reversed date range is rejected");
        Check(SalesFilter.Validate(criteria with { MinimumAmount = 200_000m }) != null, "minimum amount above maximum is rejected");
        Check(SalesFilter.Validate(criteria with { MaximumAmount = -1m }) != null, "negative amount range is rejected");

        Check(SalesFilter.ParseAmountRange("1,000", "2,000", out var minimum, out var maximum) == null
            && minimum == 1_000m && maximum == 2_000m, "amount range parses grouped decimal values");
        Check(SalesFilter.ParseAmountRange("abc", "", out _, out _) != null, "invalid amount input is rejected");
        Check(SalesFilter.ParseAmountRange("20", "10", out _, out _) != null, "reversed amount range is rejected");
        Check(new SalesSummary(0, 0m).AverageAmount == 0m, "average safely handles an empty month");
        Check(new SalesSummary(2, 100m).AverageAmount == 50m, "average uses sales-record count");
        Check(SalesManagementViewModel.FormatCurrency(165_000m) == "¥165,000", "currency uses yen and thousands separators");
    }

    private static void CheckMonthlyVisibleSummary()
    {
        var month = new DateTime(2026, 12, 1);
        var today = month.AddDays(10);
        var sale = new SalesRecord(1, month, 25, 8, "顧客", 5, "営業所", 11, "担当者",
            SalesService.ActiveFlag, null, 2, 160_000m);
        var method = typeof(SalesService).GetMethod("SummarizeVisibleMonth", BindingFlags.Static | BindingFlags.NonPublic)!;
        SalesSummary Summary(SalesRecord[] rows) => (SalesSummary)method.Invoke(null, [rows, today])!;

        var summary = Summary([
            sale,
            sale with { Id = 2, SaleDate = month.AddMonths(1).AddSeconds(-1), Amount = -10_000m },
            sale with { Id = 3, LineCount = 0, Amount = 0m },
            sale with { Id = 4, SaleDate = month.AddSeconds(-1) },
            sale with { Id = 5, SaleDate = month.AddMonths(1) },
            sale with { Id = 6, ManagementFlag = SalesService.HiddenFlag },
            sale with { Id = 7, ManagementFlag = 1 }
        ]);
        Check(summary == new SalesSummary(3, 150_000m) && summary.AverageAmount == 50_000m,
            "monthly summary keeps only visible current-month sales and includes a zero-line sale in the count");
        Check(Summary([]) == new SalesSummary(0, 0m), "monthly summary is zero for an empty authorized list");
    }

    private static void CheckPermissionsAndHideValidation()
    {
        AppSession.Employee = Employee("営業");
        Check(SalesService.CanView && !SalesService.CanHide, "sales staff can view but cannot hide sales");
        Check(!SalesService.Hide(10, 1, "理由").Succeeded, "sales staff are rejected before a database write");
        AppSession.Employee = Employee("物流");
        Check(!SalesService.CanView, "logistics staff cannot open sales management");
        AppSession.Employee = Employee("管理者");
        Check(SalesService.CanView && SalesService.CanHide, "administrators can view and hide sales");
        Check(!SalesService.Hide(10, 1, " ").Succeeded, "empty hide reasons are rejected before database access");
        Check(SalesService.ValidateHideReason("重複登録") == null, "a nonempty hide reason is accepted");
        Check(SalesService.ValidateHideReason(new string('理', 501)) != null, "hide reason length is bounded");
        AppSession.Employee!.EmFlag = 2;
        Check(!SalesService.CanView && !SalesService.CanHide, "inactive administrators lose sales permissions");
        AppSession.Employee = null;
        Check(!SalesService.CanView && !SalesService.CanHide, "missing session denies sales access");
    }

    private static MEmployee Employee(string role) => new()
    {
        EmId = 10,
        EmFlag = 0,
        SoId = 5,
        Po = new MPosition { PoName = role, PoFlag = 0 },
        So = new MSalesOffice { SoId = 5, SoName = "北大阪営業所" }
    };

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + name);
        checks++;
        Console.WriteLine("PASS " + name);
    }
}
