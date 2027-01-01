using System.Windows;

namespace SalesManagement_SysDev;

/// <summary>Uses owning services to recheck current record access and existing read-only dialogs.</summary>
internal static class HistoryOriginalDetails
{
    internal static Task<Window?> LoadAsync(HistoryEventRow row, Window owner) =>
        int.TryParse(row.TargetKey, out var id) ? LoadAsync(row.Module, id, owner) : Task.FromResult<Window?>(null);

    internal static async Task<Window?> LoadAsync(string module, int id, Window owner)
    {
        try
        {
            return module switch
            {
                "注文管理" => await new ChumonManagementViewModel(loadOnCreate: false).GetDetailsAsync(id) is { } order
                    ? new OrderDetailDialog(order, new ChumonManagementViewModel(loadOnCreate: false),
                        new OrderManagementRow { OrderId = id, State = order.State }, owner, readOnly: true) : null,
                "発注管理" => await Task.Run(() => PurchaseOrderService.LoadDetail(id)) is { } purchase
                    ? new F_HattyuDetail(purchase, readOnly: true) : null,
                "入庫管理" => await Task.Run(() => WarehousingService.LoadDetail(id)) is { } receipt
                    ? new F_WarehouseMovementDetail(receipt, readOnly: true) : null,
                "出庫管理" => await Task.Run(() => OutboundService.LoadDetail(id)) is { } outbound
                    ? new OutboundDetailWindow(outbound, readOnly: true) : null,
                "入荷管理" => await Task.Run(() => ArrivalService.LoadDetail(id)) is { } arrival
                    ? new F_ArrivalDetail(arrival, readOnly: true) : null,
                "出荷管理" => await Task.Run(() => ShipmentService.LoadDetail(id)) is { } shipment
                    ? new F_ShipmentDetail(shipment, readOnly: true) : null,
                "売上管理" => await Task.Run(() => SalesService.GetDetail(id)) is { } sale
                    ? new F_SaleDetail(sale, canHide: false, owner) : null,
                "顧客管理" => await Task.Run(() => CustomerService.ReadDetail(id)) is { } customer
                    ? new CustomerDetailDialog(customer, canEdit: false, owner) : null,
                "商品管理" => await Task.Run(() => ProductService.ReadDetail(id)) is { } product
                    ? new ProductDetailDialog(product, canEdit: false, owner) : null,
                "社員管理" when AppSession.IsAdmin => await Task.Run(() => EmployeeService.GetDetail(id)) is { } employee
                    ? new EmployeeDetailDialog(employee, canManage: false, owner) : null,
                _ => null
            };
        }
        catch (UnauthorizedAccessException) { return null; }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("履歴の対象詳細を確認できませんでした: {0}", error);
            return null;
        }
    }
}
