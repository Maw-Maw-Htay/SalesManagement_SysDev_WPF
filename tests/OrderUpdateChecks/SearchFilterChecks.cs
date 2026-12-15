using System.Reflection;
using System.ComponentModel;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckSearchFilterChips()
    {
        var model = new OrderManagementViewModel(() => { }, () => { }, () => { }, _ => { }, _ => { },
            showHistory: false, () => { }, () => { }, _ => { });
        typeof(OrderManagementViewModel).GetMethod("SetSearchOfficeOptions", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(model, [new[] { new ManagementSearchOption(1, "北大阪営業所") }]);
        model.QuickSearchText = "顧客1";
        model.SelectedOfficeId = 1;
        model.OrderDateFrom = new DateTime(2026, 11, 1);
        model.OrderDateTo = new DateTime(2026, 11, 30);
        model.SelectTab(OrderStatusTab.Pending);
        model.SortBy(nameof(OrderListSort.OrderDate), ListSortDirection.Ascending);
        var orderSort = (model.SortColumn, model.SortDirection);
        model.SearchUi.Chips.Single(chip => chip.Text.StartsWith("受付営業所：", StringComparison.Ordinal))
            .RemoveCommand.Execute(null);
        Check(model.SelectedOfficeId == -1 && model.OrderDateFrom == new DateTime(2026, 11, 1)
            && model.OrderDateTo == new DateTime(2026, 11, 30),
            "removing registered-order office chip retains date filters");
        Check(model.SelectedTab == OrderStatusTab.Pending && model.QuickSearchText == "顧客1"
            && model.SortColumn == orderSort.SortColumn && model.SortDirection == orderSort.SortDirection,
            "removing registered-order office preserves status, keyword, and sort");
        Check(model.SearchUi.Chips.Any(chip => chip.Text.StartsWith("受注期間：", StringComparison.Ordinal)),
            "remaining registered-order date condition stays visible as a chip");

        var chumonCtor = typeof(ChumonManagementViewModel).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(bool)], null)!;
        var chumon = (ChumonManagementViewModel)chumonCtor.Invoke([false]);
        var load = typeof(ChumonManagementViewModel).GetMethod("ApplyLoadedRows", BindingFlags.Instance | BindingFlags.NonPublic)!;
        load.Invoke(chumon, [new[] { new OrderManagementRow { OrderId = 1, OfficeId = 1, Office = "北大阪営業所" } }]);
        chumon.OfficeFilter = 1;
        chumon.FromDate = new DateTime(2026, 11, 1);
        chumon.ToDate = new DateTime(2026, 11, 30);
        chumon.QuickSearchText = "顧客1";
        chumon.SelectTab(1);
        chumon.SortBy(nameof(OrderManagementRow.State), ListSortDirection.Descending);
        var chumonSort = (chumon.SortColumn, chumon.SortDirection);
        chumon.SearchUi.Chips.Single(chip => chip.Text.StartsWith("営業所：", StringComparison.Ordinal))
            .RemoveCommand.Execute(null);
        Check(chumon.OfficeFilter == -1 && chumon.FromDate == new DateTime(2026, 11, 1)
            && chumon.ToDate == new DateTime(2026, 11, 30), "removing chumon office chip retains date filters");
        Check(chumon.ActiveTab == 1 && chumon.QuickSearchText == "顧客1"
            && chumon.SortColumn == chumonSort.SortColumn && chumon.SortDirection == chumonSort.SortDirection,
            "removing chumon office preserves status, keyword, and sort");
    }
}
