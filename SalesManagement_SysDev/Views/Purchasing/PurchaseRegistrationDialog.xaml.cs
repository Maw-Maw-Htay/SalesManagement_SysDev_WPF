using System.Globalization;
using System.Windows;

namespace SalesManagement_SysDev;

internal sealed record PurchaseRegistrationSummary(string Supplier, DateTime Date, string Employee,
    string Office, int ItemCount, long Quantity);

public partial class PurchaseRegistrationDialog : Window
{
    private readonly int? orderId;

    internal PurchaseRegistrationDialog(Window? owner, PurchaseRegistrationSummary summary, int? orderId = null)
    {
        this.orderId = orderId;
        var fields = new List<KeyValuePair<string, string>> { new("仕入先（メーカー）", summary.Supplier) };
        if (IsConfirmation)
        {
            fields.Add(new("発注日", summary.Date.ToString("yyyy/MM/dd", CultureInfo.GetCultureInfo("ja-JP"))));
            fields.Add(new("発注担当者", summary.Employee));
            fields.Add(new("営業所", summary.Office));
        }
        fields.Add(new("合計品目数", $"{summary.ItemCount:N0} 品目"));
        fields.Add(new("合計数量", $"{summary.Quantity:N0} 点"));
        Fields = fields;

        InitializeComponent();
        DataContext = this;
        if (owner != null) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    public bool IsCompletion => orderId.HasValue;
    public bool IsConfirmation => !IsCompletion;
    public string Heading => IsCompletion ? "発注登録完了" : "発注の登録確認";
    public string Message => IsCompletion
        ? "発注の登録が完了しました。" : "以下の内容で発注データを登録します。よろしいですか？";
    public string OrderNumber => orderId is { } id ? PurchaseOrderService.FormatCode(id) : "";
    public IReadOnlyList<KeyValuePair<string, string>> Fields { get; }

    private void Accept_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private async void Print_Click(object sender, RoutedEventArgs e)
    {
        if (orderId is not { } id || !PrintButton.IsEnabled) return;

        PrintButton.IsEnabled = false;
        PrintError.Visibility = Visibility.Collapsed;
        try
        {
            var detail = await Task.Run(() => PurchaseOrderService.LoadDetail(id));
            if (!IsVisible) return;
            if (detail == null)
            {
                ShowPrintError("対象の発注を表示できません。");
                return;
            }
            new PurchaseOrderPrintPreview(detail) { Owner = this }.ShowDialog();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (IsVisible) ShowPrintError("発注書のプレビューを表示できませんでした。");
        }
        finally { PrintButton.IsEnabled = true; }
    }

    private void ShowPrintError(string message)
    {
        PrintError.Text = message;
        PrintError.Visibility = Visibility.Visible;
    }
}
