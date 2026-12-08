namespace SalesManagement_SysDev;

public sealed partial class CustomerManagementViewModel
{
    protected override ManagementSearchState CreateSearchUi() => new(() => QuickSearch, ClearConditions, BatchSearchUpdates,
        SearchCondition.Text("顧客ID", () => CodeFilter, () => CodeFilter = ""),
        SearchCondition.Text("顧客名", () => NameFilter, () => NameFilter = ""),
        SearchCondition.Text("電話番号", () => PhoneFilter, () => PhoneFilter = ""),
        SearchCondition.Text("住所", () => AddressFilter, () => AddressFilter = ""),
        SearchCondition.Choice("担当営業所", () => OfficeFilterId.HasValue,
            () => OfficeOptions.FirstOrDefault(x => x.Id == OfficeFilterId)?.Name, () => OfficeFilterId = null));
}

public sealed partial class EmployeeManagementViewModel
{
    protected override ManagementSearchState CreateSearchUi() => new(() => QuickSearch, ClearConditions, BatchSearchUpdates,
        SearchCondition.Text("社員番号", () => IdFilter, () => IdFilter = ""),
        SearchCondition.Text("社員名", () => NameFilter, () => NameFilter = ""),
        SearchCondition.Text("電話番号", () => PhoneFilter, () => PhoneFilter = ""),
        SearchCondition.Choice("所属営業所", () => OfficeFilter.HasValue,
            () => OfficeOptions.FirstOrDefault(x => x.Value == OfficeFilter)?.Label, () => OfficeFilter = null),
        SearchCondition.Choice("権限ロール", () => RoleFilter.HasValue,
            () => RoleOptions.FirstOrDefault(x => x.Value == RoleFilter)?.Label, () => RoleFilter = null),
        SearchCondition.Choice("ログイン状態", () => LoginFilter.HasValue,
            () => LoginOptions.FirstOrDefault(x => x.Value == LoginFilter)?.Label, () => LoginFilter = null),
        SearchCondition.Dates("入社日", () => HiredFrom, () => HiredTo, () => { HiredFrom = HiredTo = null; }));
}

public sealed partial class ProductManagementViewModel
{
    protected override ManagementSearchState CreateSearchUi() => new(() => QuickSearch, ClearConditions, BatchSearchUpdates,
        SearchCondition.Text("商品コード", () => CodeFilter, () => CodeFilter = ""),
        SearchCondition.Text("商品名", () => NameFilter, () => NameFilter = ""),
        SearchCondition.Choice("カテゴリ", () => ClassificationFilter.HasValue,
            () => ClassificationOptions.FirstOrDefault(x => x.Id == ClassificationFilter)?.Name, () => ClassificationFilter = null),
        SearchCondition.Choice("メーカー", () => MakerFilter.HasValue,
            () => MakerOptions.FirstOrDefault(x => x.Id == MakerFilter)?.Name, () => MakerFilter = null),
        SearchCondition.Choice("在庫状態", () => StockSelection >= 0,
            () => StockOptions.FirstOrDefault(x => x.Id == StockSelection)?.Name, () => StockSelection = -1),
        SearchCondition.Text("販売単価の下限", () => MinimumPrice, () => MinimumPrice = ""),
        SearchCondition.Text("販売単価の上限", () => MaximumPrice, () => MaximumPrice = ""),
        SearchCondition.Text("JANコード", () => JanFilter, () => JanFilter = ""),
        SearchCondition.Text("型番", () => ModelFilter, () => ModelFilter = ""),
        SearchCondition.Dates("発売日", () => ReleaseFrom, () => ReleaseTo, () => { ReleaseFrom = ReleaseTo = null; }));
}

public sealed partial class InventoryManagementViewModel
{
    protected override ManagementSearchState CreateSearchUi() => new(() => QuickSearch, () => _ = ClearConditionsAsync(), BatchSearchUpdates,
        SearchCondition.Text("商品コード", () => CodeFilter, () => CodeFilter = ""),
        SearchCondition.Text("商品名", () => NameFilter, () => NameFilter = ""),
        SearchCondition.Text("カテゴリ", () => ClassificationFilter, () => ClassificationFilter = ""),
        SearchCondition.Text("メーカー", () => MakerFilter, () => MakerFilter = ""),
        SearchCondition.Text("在庫数の最小", () => MinQuantity, () => MinQuantity = ""),
        SearchCondition.Text("在庫数の最大", () => MaxQuantity, () => MaxQuantity = ""));
}

public sealed partial class OrderManagementViewModel
{
    public IReadOnlyList<CustomerOffice> SearchOfficeOptions { get; set; } = [];
    internal Action<Action>? ApplySearchEdit { get; set; }
    protected override ManagementSearchState CreateSearchUi() => new(() => QuickSearchText,
        () => ClearFiltersCommand.Execute(null),
        edit => { if (ApplySearchEdit != null) ApplySearchEdit(edit); else BatchSearchUpdates(edit); },
        SearchCondition.Text("受注番号", () => OrderNumberFilter, () => OrderNumberFilter = ""),
        SearchCondition.Text("顧客ID・顧客名", () => CustomerFilter, () => CustomerFilter = ""),
        SearchCondition.Text("担当者", () => EmployeeFilter, () => EmployeeFilter = ""),
        SearchCondition.Choice("受付営業所", () => SelectedOfficeId >= 0,
            () => SearchOfficeOptions.FirstOrDefault(x => x.Id == SelectedOfficeId)?.Name, () => SelectedOfficeId = -1),
        SearchCondition.Dates("受注期間", () => OrderDateFrom, () => OrderDateTo, () => { OrderDateFrom = OrderDateTo = null; }),
        SearchCondition.Dates("納期", () => DeliveryDateFrom, () => DeliveryDateTo,
            () => { DeliveryDateFrom = DeliveryDateTo = null; DeliveryDateUnsetOnly = false; }, () => DeliveryDateUnsetOnly));
}

public sealed partial class ChumonManagementViewModel
{
    protected override ManagementSearchState CreateSearchUi() => new(() => QuickSearchText, ClearConditions, BatchSearchUpdates,
        SearchCondition.Text("注文番号", () => OrderFilter, () => OrderFilter = ""),
        SearchCondition.Text("顧客ID・顧客名", () => CustomerFilter, () => CustomerFilter = ""),
        SearchCondition.Dates("注文期間", () => FromDate, () => ToDate, () => { FromDate = ToDate = null; }),
        SearchCondition.Dates("納期", () => DeliveryFrom, () => DeliveryTo, () => { DeliveryFrom = DeliveryTo = null; }),
        SearchCondition.Choice("営業所", () => OfficeFilter >= 0,
            () => OfficeOptions.FirstOrDefault(x => x.Value == OfficeFilter)?.Label, () => OfficeFilter = -1),
        SearchCondition.Choice("注文状態", () => StateFilter >= 0,
            () => StateOptions.FirstOrDefault(x => x.Value == StateFilter)?.Label, () => StateFilter = -1));
}

public sealed partial class SalesManagementViewModel
{
    protected override ManagementSearchState CreateSearchUi() => new(() => Keyword, ClearConditions, BatchSearchUpdates,
        SearchCondition.Dates("売上期間", () => StartDate, () => EndDate, () => { StartDate = EndDate = null; }),
        SearchCondition.Choice("担当社員", () => EmployeeSelection > 0,
            () => EmployeeOptions.FirstOrDefault(x => x.Id == EmployeeSelection)?.Name, () => EmployeeSelection = 0),
        SearchCondition.Choice("営業所", () => OfficeSelection > 0,
            () => OfficeOptions.FirstOrDefault(x => x.Id == OfficeSelection)?.Name, () => OfficeSelection = 0),
        SearchCondition.Text("売上金額の最小", () => MinimumAmount, () => MinimumAmount = ""),
        SearchCondition.Text("売上金額の最大", () => MaximumAmount, () => MaximumAmount = ""));
}

public sealed partial class PurchaseOrderManagementViewModel
{
    protected override ManagementSearchState CreateSearchUi() => new(() => Keyword, ClearConditions, BatchSearchUpdates,
        SearchCondition.Text("発注番号", () => OrderCode, () => OrderCode = ""),
        SearchCondition.Text("商品", () => ProductFilter, () => ProductFilter = ""),
        SearchCondition.Dates("発注期間", () => StartDate, () => EndDate, () => { StartDate = EndDate = null; }),
        SearchCondition.Choice("仕入先", () => MakerSelection > 0,
            () => MakerOptions.FirstOrDefault(x => x.Id == MakerSelection)?.Name, () => MakerSelection = 0),
        SearchCondition.Choice("担当者", () => EmployeeSelection > 0,
            () => EmployeeOptions.FirstOrDefault(x => x.Id == EmployeeSelection)?.Name, () => EmployeeSelection = 0),
        SearchCondition.Choice("入庫状況", () => SelectedProgress != PurchaseProgressFilter.All,
            () => ProgressOptions.FirstOrDefault(x => x.Value == SelectedProgress)?.Name, () => SelectedProgress = PurchaseProgressFilter.All));
}

public sealed partial class ArrivalManagementViewModel
{
    protected override ManagementSearchState CreateSearchUi() => new(() => Keyword, ClearConditions, BatchSearchUpdates,
        SearchCondition.Dates("入荷期間", () => StartDate, () => EndDate, () => { StartDate = EndDate = null; }),
        SearchCondition.Choice("営業所", () => OfficeSelection > 0,
            () => OfficeOptions.FirstOrDefault(x => x.Id == OfficeSelection)?.Name, () => OfficeSelection = 0),
        SearchCondition.Choice("入荷担当者", () => EmployeeSelection > 0,
            () => EmployeeOptions.FirstOrDefault(x => x.Id == EmployeeSelection)?.Name, () => EmployeeSelection = 0),
        SearchCondition.Choice("入荷状況", () => SelectedState != ArrivalStateFilter.All,
            () => StateOptions.FirstOrDefault(x => x.Value == SelectedState)?.Name, () => SelectedState = ArrivalStateFilter.All));
}

public sealed partial class ShipmentManagementViewModel
{
    protected override ManagementSearchState CreateSearchUi() => new(() => Keyword, ClearConditions, BatchSearchUpdates,
        SearchCondition.Dates("確定期間", () => StartDate, () => EndDate, () => { StartDate = EndDate = null; }),
        SearchCondition.Choice("出荷状況", () => SelectedState != ShipmentStateFilter.All,
            () => StateOptions.FirstOrDefault(x => x.Value == SelectedState)?.Name, () => SelectedState = ShipmentStateFilter.All));
}

public sealed partial class WarehouseMovementViewModel
{
    protected override ManagementSearchState CreateSearchUi()
    {
        var conditions = new List<SearchCondition>();
        if (Kind == WarehouseMovementKind.Inbound)
        {
            conditions.AddRange([
                SearchCondition.Text("入庫番号", () => ReceiptNumber, () => ReceiptNumber = ""),
                SearchCondition.Text("発注番号", () => PurchaseNumber, () => PurchaseNumber = ""),
                SearchCondition.Text("仕入先", () => Supplier, () => Supplier = ""),
                SearchCondition.Text("商品コード", () => ReceiptProductCode, () => ReceiptProductCode = ""),
                SearchCondition.Text("商品名", () => ReceiptProductName, () => ReceiptProductName = ""),
                SearchCondition.Dates("発注期間", () => PurchaseFrom, () => PurchaseTo, () => { PurchaseFrom = PurchaseTo = null; })]);
        }
        else
        {
            conditions.AddRange([
                SearchCondition.Text("出庫番号", () => OutboundCode, () => OutboundCode = ""),
                SearchCondition.Text("注文番号", () => RelatedCode, () => RelatedCode = ""),
                SearchCondition.Text("顧客名", () => Customer, () => Customer = ""),
                SearchCondition.Text("商品", () => Product, () => Product = ""),
                SearchCondition.Choice("入荷状況", () => ArrivalSelection >= 0,
                    () => ArrivalOptions.FirstOrDefault(x => x.Id == ArrivalSelection)?.Name, () => ArrivalSelection = -1)]);
        }
        conditions.AddRange([
            SearchCondition.Dates(Kind == WarehouseMovementKind.Inbound ? "入庫期間" : "出庫期間",
                () => StartDate, () => EndDate, () => { StartDate = EndDate = null; }),
            SearchCondition.Choice(PrimaryFilterLabel, () => PrimarySelection > 0,
                () => PrimaryOptions.FirstOrDefault(x => x.Id == PrimarySelection)?.Name, () => PrimarySelection = 0),
            SearchCondition.Choice(Kind == WarehouseMovementKind.Inbound ? "入庫担当者" : "出庫担当者", () => EmployeeSelection > 0,
                () => EmployeeOptions.FirstOrDefault(x => x.Id == EmployeeSelection)?.Name, () => EmployeeSelection = 0),
            SearchCondition.Choice(Kind == WarehouseMovementKind.Inbound ? "入庫状態" : "出庫状態",
                () => SelectedStatus != WarehouseBusinessStatusFilter.All,
                () => StatusOptions.FirstOrDefault(x => x.Value == SelectedStatus)?.Name, () => SelectedStatus = WarehouseBusinessStatusFilter.All)]);
        return new(() => Keyword, ClearConditions, BatchSearchUpdates, conditions.ToArray());
    }
}

internal sealed partial class HiddenDataViewModel
{
    private bool searchExpanded;
    public bool IsFiltersExpanded { get => searchExpanded; set => Set(ref searchExpanded, value); }
    protected override ManagementSearchState CreateSearchUi() => new(() => Keyword, ClearFilters, BatchSearchUpdates,
        SearchCondition.Choice("対象管理", () => Module != "すべて", () => Module, () => Module = "すべて"),
        SearchCondition.Choice("非表示理由", () => Reason != "すべて", () => Reason, () => Reason = "すべて"),
        SearchCondition.Dates("非表示期間", () => From, () => To, () => { From = To = null; }));
}

internal sealed partial class StockUpdateHistoryViewModel
{
    private bool searchExpanded;
    public bool IsFiltersExpanded { get => searchExpanded; set => Set(ref searchExpanded, value); }
    protected override ManagementSearchState CreateSearchUi() => new(() => ProductCode, ClearFilters, BatchSearchUpdates,
        SearchCondition.Text("商品名", () => ProductName, () => ProductName = ""),
        SearchCondition.Text("更新担当者", () => Actor, () => Actor = ""),
        SearchCondition.Choice("更新区分", () => Direction != StockUpdateDirection.All,
            () => Directions.FirstOrDefault(x => x.Value == Direction)?.Label, () => Direction = StockUpdateDirection.All),
        SearchCondition.Dates("更新期間", () => From, () => To, () => { From = To = null; }));
}
