using System.Windows;

namespace SalesManagement_SysDev;

public partial class F_WarehouseMovementDetail : Window
{
    private readonly WarehouseMovementDetail detail;
    private readonly WarehouseMovementDetailViewModel viewModel;
    private bool processing;

    public F_WarehouseMovementDetail(WarehouseMovementDetail detail, bool readOnly = false)
    {
        InitializeComponent();
        this.detail = detail;
        viewModel = new WarehouseMovementDetailViewModel(detail, readOnly);
        DataContext = viewModel;
        QuantityColumn.Header = viewModel.QuantityLabel;
        if (!viewModel.HasRelatedPurchase) OrderedColumn.Visibility = Visibility.Collapsed;
        if (!viewModel.ShowReceiptDifferences) DifferenceColumn.Visibility = Visibility.Collapsed;
        Closing += (_, e) => { if (processing) e.Cancel = true; };
    }

    private void Close_Click(object sender, RoutedEventArgs e) { if (!processing) DialogResult = false; }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (processing || !viewModel.CanConfirm) return;
        var dialog = new F_WarehouseMovementConfirm(detail) { Owner = this };
        if (dialog.ShowDialog() == true) DialogResult = true;
    }

    private void Hide_Click(object sender, RoutedEventArgs e)
    {
        if (processing || !viewModel.CanHide) return;
        var dialog = new F_WarehouseMovementHide(detail.Record, detail.Lines) { Owner = this };
        if (dialog.ShowDialog() == true) DialogResult = true;
    }

    private async void Purchase_Click(object sender, RoutedEventArgs e)
    {
        if (processing || !viewModel.HasRelatedPurchase) return;
        processing = true;
        try
        {
            var purchase = await Task.Run(() => PurchaseOrderService.LoadDetail(detail.Record.ReferenceId));
            if (purchase == null)
                F_OrderNotice.Show(this, "発注詳細", "関連する発注が見つからないか、参照範囲外です。", OrderNoticeKind.Warning);
            else
                new F_HattyuDetail(purchase, readOnly: true) { Owner = this }.ShowDialog();
        }
        catch (Exception ex)
        {
            F_OrderNotice.Show(this, "発注詳細", ex is UnauthorizedAccessException ? ex.Message : "関連する発注を取得できませんでした。", OrderNoticeKind.Warning);
        }
        finally { processing = false; }
    }

}
