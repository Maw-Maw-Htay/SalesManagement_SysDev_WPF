namespace SalesManagement_SysDev;

public partial class OrderManagementView
{
    private ManagementGridSelection<OrderManagementRow>? gridSelection;
    private ManagementGridSelection<OrderManagementRow> GridSelection => gridSelection ??= new(
        OrdersGrid, () => ViewModel.Rows, row => row.OrderId, () => ViewModel.SelectedRows, ViewModel.ApplyPageSelection,
        row => row.CanSelect, row => row.IsSelected, (row, value) => row.IsSelected = value,
        () => true, OpenDetailsAsync, () => ViewModel.CanSelectAll);

    private void UpdateGridSelection() => GridSelection.Synchronize();
    private void EndSelectionDrag() => GridSelection.EndDrag();
}
