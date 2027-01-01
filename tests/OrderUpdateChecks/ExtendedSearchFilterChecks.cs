using System.Reflection;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckExtendedSearchFilterChips()
    {
        var sales = new SalesManagementViewModel
        {
            Keyword = "売上キーワード",
            StartDate = new DateTime(2026, 11, 1),
            EndDate = new DateTime(2026, 11, 30),
            EmployeeSelection = 11,
            OfficeSelection = 5,
            MinimumAmount = "1000",
            MaximumAmount = "9000"
        };
        sales.SelectTab(SalesStatusTab.Hidden);
        sales.SearchUi.Chips.Single(chip => chip.Text.StartsWith("担当社員：", StringComparison.Ordinal))
            .RemoveCommand.Execute(null);
        Check(sales.EmployeeSelection == 0 && sales.OfficeSelection == 5
            && sales.StartDate == new DateTime(2026, 11, 1) && sales.EndDate == new DateTime(2026, 11, 30)
            && sales.MinimumAmount == "1000" && sales.MaximumAmount == "9000",
            "removing sales employee chip clears only employee condition");
        Check(sales.ActiveTab == SalesStatusTab.Hidden && sales.Keyword == "売上キーワード",
            "removing sales chip preserves keyword and management tab");
        sales.SearchUi.Chips.Single(chip => chip.Text.StartsWith("売上日：", StringComparison.Ordinal))
            .RemoveCommand.Execute(null);
        Check(sales.StartDate == null && sales.EndDate == null,
            "removing sales date chip clears both date inputs");
        Check(sales.SearchUi.Chips.All(chip => !chip.Text.StartsWith("売上日：", StringComparison.Ordinal)),
            "sales date chip disappears after clearing its date range");
        sales.Dispose();

        var inventory = new InventoryManagementViewModel((_, page, _, _, _) =>
            Task.FromResult(new InventoryPage([], 0, page, null)),
            _ => Task.FromResult<IReadOnlyList<string>>(["メーカー名"]))
        {
            QuickSearch = "在庫キーワード",
            CodeFilter = "P-001",
            NameFilter = "商品名",
            MakerFilter = "メーカー名",
            ClassificationFilter = "周辺機器",
            MinQuantity = "2",
            MaxQuantity = "20"
        };
        inventory.SelectConditionAsync(InventoryCondition.Low).GetAwaiter().GetResult();
        inventory.SortAsync(InventorySort.Name, true).GetAwaiter().GetResult();
        inventory.SearchUi.Chips.Single(chip => chip.Text.StartsWith("カテゴリ：", StringComparison.Ordinal))
            .RemoveCommand.Execute(null);
        Check(inventory.ClassificationFilter == "" && inventory.CodeFilter == "P-001"
            && inventory.NameFilter == "商品名" && inventory.MakerFilter == "メーカー名"
            && inventory.MinQuantity == "2" && inventory.MaxQuantity == "20",
            "removing inventory category chip clears only category condition");
        Check(inventory.QuickSearch == "在庫キーワード",
            "removing inventory chip preserves quick-search keyword");
        inventory.StopRequests();
        SetRole("物流");
        Check(InventoryService.CanView, "logistics can view inventory");
        SetRole("営業");
        Check(!InventoryService.CanView, "sales role is denied inventory viewing");
        SetRole("管理者");

        var purchase = new PurchaseOrderManagementViewModel(loadOnCreate: false)
        {
            Keyword = "発注キーワード",
            OrderCode = "PO-000012",
            ProductFilter = "商品A",
            StartDate = new DateTime(2026, 10, 1),
            EndDate = new DateTime(2026, 10, 31),
            MakerSelection = 3,
            EmployeeSelection = 8,
            SelectedProgress = PurchaseProgressFilter.Partial
        };
        purchase.SelectTab(PurchaseManagementTab.Visible, PurchaseProgressFilter.Waiting);
        purchase.SearchUi.Chips.Single(chip => chip.Text.StartsWith("仕入先：", StringComparison.Ordinal))
            .RemoveCommand.Execute(null);
        Check(purchase.MakerSelection == 0 && purchase.EmployeeSelection == 8
            && purchase.OrderCode == "PO-000012" && purchase.ProductFilter == "商品A"
            && purchase.StartDate == new DateTime(2026, 10, 1) && purchase.EndDate == new DateTime(2026, 10, 31),
            "removing purchase maker chip clears only maker condition");
        Check(purchase.ActiveTab == PurchaseManagementTab.Visible
            && purchase.SelectedProgress == PurchaseProgressFilter.Partial
            && purchase.Keyword == "発注キーワード",
            "removing purchase chip preserves search, progress condition, and management tab");
        purchase.SearchUi.Chips.Single(chip => chip.Text.StartsWith("発注日：", StringComparison.Ordinal))
            .RemoveCommand.Execute(null);
        Check(purchase.StartDate == null && purchase.EndDate == null,
            "removing purchase date chip clears both date inputs");
        var selectedProgressTab = typeof(PurchaseOrderManagementViewModel)
            .GetField("progressTab", BindingFlags.Instance | BindingFlags.NonPublic)!;
        purchase.SearchUi.Chips.Single(chip => chip.Text == "入庫状況：一部入庫")
            .RemoveCommand.Execute(null);
        Check(purchase.SelectedProgress == PurchaseProgressFilter.All
            && purchase.ActiveTab == PurchaseManagementTab.Visible
            && selectedProgressTab.GetValue(purchase) is PurchaseProgressFilter.Waiting
            && purchase.EmployeeSelection == 8 && purchase.Keyword == "発注キーワード",
            "removing purchase progress chip clears the detail filter and preserves the waiting tab and other conditions");
        Check(purchase.SearchUi.Chips.All(chip => !chip.Text.StartsWith("入庫状況：", StringComparison.Ordinal)),
            "purchase progress chip disappears after clearing the detail filter");
        purchase.Dispose();
    }
}
