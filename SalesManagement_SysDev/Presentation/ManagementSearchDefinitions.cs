namespace SalesManagement_SysDev;

public sealed record ManagementSearchOption(int Id, string Name);

public sealed partial class OrderManagementViewModel
{
    public IReadOnlyList<ManagementSearchOption> SearchOfficeOptions { get; private set; } = [];
    internal Action<Action>? ApplySearchEdit { get; set; }

    internal void SetSearchOfficeOptions(IEnumerable<ManagementSearchOption> options)
    {
        SearchOfficeOptions = options.ToArray();
        Notify(nameof(SearchOfficeOptions));
    }

    protected override ManagementSearchState CreateSearchUi() => new(() => QuickSearchText,
        () => ClearFiltersCommand.Execute(null),
        edit =>
        {
            if (ApplySearchEdit is { } apply) apply(edit);
            else BatchSearchUpdates(edit);
        },
        SearchCondition.Text("受注番号", () => OrderNumberFilter, () => OrderNumberFilter = ""),
        SearchCondition.Text("顧客ID・顧客名", () => CustomerFilter, () => CustomerFilter = ""),
        SearchCondition.Text("担当者", () => EmployeeFilter, () => EmployeeFilter = ""),
        SearchCondition.Choice("受付営業所", () => SelectedOfficeId >= 0,
            () => SearchOfficeOptions.FirstOrDefault(option => option.Id == SelectedOfficeId)?.Name, () => SelectedOfficeId = -1),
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
            () => OfficeOptions.FirstOrDefault(option => option.Value == OfficeFilter)?.Label, () => OfficeFilter = -1),
        SearchCondition.Choice("注文状態", () => StateFilter >= 0,
            () => StateOptions.FirstOrDefault(option => option.Value == StateFilter)?.Label, () => StateFilter = -1),
        SearchCondition.Choice("管理状態", () => ManagementFilter >= 0,
            () => ManagementOptions.FirstOrDefault(option => option.Value == ManagementFilter)?.Label, () => ManagementFilter = -1));
}

public sealed partial class CustomerManagementViewModel
{
    protected override ManagementSearchState CreateSearchUi() => new(() => QuickSearch, ClearConditions, BatchSearchUpdates,
        SearchCondition.Text("顧客ID", () => CodeFilter, () => CodeFilter = ""),
        SearchCondition.Text("顧客名", () => NameFilter, () => NameFilter = ""),
        SearchCondition.Text("電話番号", () => PhoneFilter, () => PhoneFilter = ""),
        SearchCondition.Text("住所", () => AddressFilter, () => AddressFilter = ""),
        SearchCondition.Choice("担当営業所", () => OfficeFilterId.HasValue,
            () => Offices.FirstOrDefault(office => office.Id == OfficeFilterId)?.Name ?? OfficeFilterId?.ToString(),
            () => OfficeFilterId = null),
        SearchCondition.Choice("管理状態", () => VisibilitySelection >= 0,
            () => VisibilityOptions.FirstOrDefault(option => option.Id == VisibilitySelection)?.Name,
            () => VisibilitySelection = -1));
}
