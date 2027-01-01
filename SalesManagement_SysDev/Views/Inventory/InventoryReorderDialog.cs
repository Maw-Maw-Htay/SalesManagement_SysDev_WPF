using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

internal sealed partial class InventoryReorderDialog : Window
{
    private readonly InventoryRowData product;
    private readonly InventoryReorderSnapshot snapshot;
    private readonly RelayCommand closeCommand;
    private bool busy;

    internal InventoryReorderDialog(InventoryRowData product, InventoryReorderSnapshot snapshot, Window? owner)
    {
        this.product = product;
        this.snapshot = snapshot;
        closeCommand = new RelayCommand(Close, () => !busy);
        InitializeComponent();
        ManagementDialogFrame.Configure(this, owner, 600, 490);
        DataContext = product;
        DialogFrame.Subtitle = product.DisplayCode;
        DialogFrame.CloseCommand = CancelButton.Command = closeCommand;
        StockSummary.Text = $"現在庫数：{product.QuantityText} 個　安全在庫数：{product.SafetyStockText} 個　未入庫数量：{snapshot.OutstandingQuantity:N0} 個";
        var policy = snapshot.Policy;
        fixedMode.IsChecked = policy?.Mode != InventoryReorderMode.Periodic;
        periodicMode.IsChecked = policy?.Mode == InventoryReorderMode.Periodic;
        reorderPoint.Text = (policy?.ReorderPoint ?? product.SafetyStock ?? 0).ToString();
        orderQuantity.Text = (policy?.OrderQuantity ?? 1).ToString();
        intervalDays.Text = (policy?.IntervalDays ?? 30).ToString();
        targetQuantity.Text = (policy?.TargetQuantity ?? 1).ToString();
        nextOrderDate.SelectedDate = policy?.NextOrderDate ?? DateTime.Today;
        Closing += (_, e) => e.Cancel = busy;
        UpdateMode();
    }

    private void ModeChanged(object sender, RoutedEventArgs e) => UpdateMode();

    private void UpdateMode()
    {
        if (fixedFields == null || periodicFields == null) return;
        fixedFields.Visibility = fixedMode.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        periodicFields.Visibility = fixedMode.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
    }

    internal bool TryReadPolicy(out InventoryReorderPolicy? policy, out string message)
    {
        policy = null;
        message = "";
        if (fixedMode.IsChecked == true)
        {
            if (!TryNumber(reorderPoint, out var point, allowZero: true) || !TryNumber(orderQuantity, out var quantity))
            { message = "発注点は0以上、発注数量は1以上の整数で入力してください。"; return false; }
            policy = new(InventoryReorderMode.FixedQuantity, point, quantity, null, null, null);
        }
        else
        {
            if (!TryNumber(intervalDays, out var days) || !TryNumber(targetQuantity, out var target) || nextOrderDate.SelectedDate is not { } date)
            { message = "発注間隔・目標在庫数は1以上の整数、次回発注予定日は有効な日付で入力してください。"; return false; }
            policy = new(InventoryReorderMode.Periodic, null, null, days, target, date.Date);
        }
        return true;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (!TryReadPolicy(out var policy, out var message))
        { Feedback.Text = message; return; }
        busy = true;
        Body.IsEnabled = saveButton.IsEnabled = false;
        closeCommand.Refresh();
        try
        {
            var result = await InventoryService.SaveReorderAsync(product.ProductId, snapshot.Version, policy!);
            if (!result.Succeeded) { Feedback.Text = result.Message; return; }
            busy = false;
            DialogResult = true;
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("発注方式の保存に失敗しました: {0}", error.GetType().Name);
            Feedback.Text = "発注方式を保存できませんでした。接続を確認して再試行してください。";
        }
        finally
        {
            busy = false;
            Body.IsEnabled = saveButton.IsEnabled = true;
            closeCommand.Refresh();
        }
    }

    private static bool TryNumber(TextBox field, out int value, bool allowZero = false) =>
        int.TryParse(field.Text, out value) && value >= (allowZero ? 0 : 1);
}
