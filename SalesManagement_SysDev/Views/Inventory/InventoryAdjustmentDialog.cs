using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

internal sealed partial class InventoryAdjustmentDialog : Window
{
    private readonly InventoryRowData row;
    private readonly RelayCommand closeCommand;
    private bool busy, saved;

    internal InventoryAdjustmentDialog(InventoryRowData row, Window? owner)
    {
        this.row = row;
        closeCommand = new RelayCommand(Close, () => !busy);
        InitializeComponent();
        ManagementDialogFrame.Configure(this, owner, 560, 540);
        DataContext = row;
        DialogFrame.Subtitle = row.DisplayCode;
        DialogFrame.CloseCommand = CancelButton.Command = closeCommand;
        ReasonInput.MaxLength = InventoryService.MaximumAdjustmentReasonLength;
        QuantityInput.Text = row.Quantity?.ToString(CultureInfo.InvariantCulture) ?? "";
        BeforeQuantity.Text = row.QuantityText + " 個";
        Closing += (_, e) => e.Cancel = busy;
        Loaded += (_, _) => { Validate(); QuantityInput.Focus(); };
    }

    private void InputChanged(object sender, TextChangedEventArgs e) => Validate();
    private void PasswordChanged(object sender, RoutedEventArgs e) => Validate();

    private void Validate()
    {
        if (QuantityInput == null || ApproverPassword == null || row == null) return;
        var valid = int.TryParse(QuantityInput.Text, out var quantity) && quantity >= 0;
        DeltaQuantity.Text = valid && row.Quantity is long before
            ? (quantity - before).ToString("+#,##0;-#,##0;0", CultureInfo.CurrentCulture) + " 個" : "—";
        ConfirmButton.IsEnabled = !busy && !saved && valid && quantity != row.Quantity
            && !string.IsNullOrWhiteSpace(ReasonInput.Text)
            && int.TryParse(ApproverInput.Text, out var approver) && approver > 0 && ApproverPassword.Password.Length > 0;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        Validate();
        if (!ConfirmButton.IsEnabled || !int.TryParse(QuantityInput.Text, out var quantity)
            || !int.TryParse(ApproverInput.Text, out var approver)) return;
        var reason = ReasonInput.Text.Trim();
        var password = ApproverPassword.Password;
        SetBusy(true);
        try
        {
            var result = await Task.Run(() => InventoryService.UpdateQuantity(row, quantity, reason, approver, password));
            saved = result.Succeeded;
            SetBusy(false);
            if (saved)
            {
                F_OrderNotice.Show(this, "在庫管理", result.Message, OrderNoticeKind.Success);
                DialogResult = true;
            }
            else Feedback.Text = result.Message;
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("在庫調整に失敗しました: {0}", error.GetType().Name);
            Feedback.Text = "在庫数を更新できませんでした。接続を確認して再試行してください。";
        }
        finally { SetBusy(false); }
    }

    private void SetBusy(bool value)
    {
        busy = value; Body.IsEnabled = !value; closeCommand.Refresh(); Validate();
    }
}
