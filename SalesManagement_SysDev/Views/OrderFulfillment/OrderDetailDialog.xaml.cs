using System.Windows;
using System.Windows.Data;

namespace SalesManagement_SysDev;

internal sealed partial class OrderDetailDialog : Window
{
    private readonly ChumonManagementViewModel viewModel;
    private readonly OrderManagementRow row;
    private readonly bool readOnly;
    private OrderDetailView detail;
    private bool processing;

    internal OrderDetailDialog(OrderDetailView detail, ChumonManagementViewModel viewModel, OrderManagementRow row, Window? owner, bool readOnly = false)
    {
        this.detail = detail;
        this.viewModel = viewModel;
        this.row = row;
        this.readOnly = readOnly;
        InitializeComponent();
        Owner = owner;
        WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        var workArea = SystemParameters.WorkArea;
        MaxWidth = workArea.Width * .96;
        MaxHeight = workArea.Height * .95;
        Width = Math.Min(900, MaxWidth);
        Height = Math.Min(640, MaxHeight);
        MinWidth = Math.Min(800, MaxWidth);
        MinHeight = Math.Min(500, MaxHeight);
        ApplyDetail(detail);

        ProductSearch.TextChanged += (_, _) => ((ListCollectionView)LinesGrid.ItemsSource).Refresh();
        SizeChanged += (_, e) => InformationScroll.MaxHeight = Math.Max(100, e.NewSize.Height * .34);
        Closing += (_, e) => e.Cancel = processing;
    }

    private void ApplyDetail(OrderDetailView updated)
    {
        detail = updated;
        DataContext = detail;
        CustomerFields.ItemsSource = new DetailField[]
        {
            new("顧客ID", detail.CustomerCode),
            new("顧客名", detail.CustomerName),
            new("電話番号", Display(detail.CustomerPhone)),
            new("住所", Display(detail.CustomerAddress))
        };
        var orderFields = new List<DetailField>
        {
            new("注文番号", detail.OrderNumber),
            new("関連受注番号", detail.RelatedOrderNumber),
            new("注文日", FormatDate(detail.OrderDate)),
            new("納期", FormatDate(detail.DeliveryDate) + (detail.IsOverdue ? "（超過）" : ""), detail.IsOverdue),
            new("受付営業所", detail.OfficeName),
            new("注文状態", detail.State)
        };
        if (detail.ManagementState == "非表示") orderFields.Add(new("管理状態", detail.ManagementState));
        OrderFields.ItemsSource = orderFields;

        LinesGrid.ItemsSource = new ListCollectionView(detail.Lines.ToList())
        {
            Filter = item => item is OrderLineView line && MatchesSearch(line, ProductSearch.Text.Trim())
        };
        // Search is applied to the grid's view. All figures and validation use the full order.
        StockWarning.Visibility = detail.HasStockProblems ? Visibility.Visible : Visibility.Collapsed;
        HideButton.Visibility = CanHide ? Visibility.Visible : Visibility.Collapsed;
        ConfirmButton.Visibility = CanHide && detail.State == "未確定" ? Visibility.Visible : Visibility.Collapsed;
        ConfirmButton.IsEnabled = !detail.HasStockProblems && detail.Lines.Count > 0
            && detail.Lines.All(line => line.Quantity > 0);
        ConfirmButton.ToolTip = detail.HasStockProblems ? "在庫情報を確認してください。" : null;
        FooterMessage.Text = detail.State == "確定済み" || !CanHide
            ? "在庫は表示時点の数量です。"
            : "注文確定時に在庫を再確認し、在庫を減算して出庫データを作成します。";
    }

    private bool CanHide => !readOnly && AppSession.CanManageOrders && detail.ManagementState == "通常表示";

    private static bool MatchesSearch(OrderLineView line, string search) =>
        line.ProductCode.Contains(search, StringComparison.OrdinalIgnoreCase)
        || line.ProductName.Contains(search, StringComparison.CurrentCultureIgnoreCase);

    private static string Display(string value) => string.IsNullOrWhiteSpace(value) ? "未登録" : value;
    private static string FormatDate(DateTime? value) => value?.ToString("yyyy/MM/dd") ?? "未設定";

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (processing || viewModel.IsBusy || !CanHide || detail.State != "未確定" || !ConfirmButton.IsEnabled) return;
        processing = true;
        Actions.IsEnabled = false;
        bool? completed;
        try
        {
            completed = await ChumonConfirmation.ShowAsync(this, viewModel, [row]);
            if (completed == false && await viewModel.GetDetailsAsync(row.OrderId) is { } refreshed)
                ApplyDetail(refreshed);
        }
        finally
        {
            Actions.IsEnabled = true;
            processing = false;
        }
        if (completed == true) Close();
    }

    private async void Hide_Click(object sender, RoutedEventArgs e)
    {
        if (processing || viewModel.IsBusy || !CanHide) return;
        var dialog = new OrderHideConfirmationDialog([row], this);
        if (dialog.ShowDialog() != true) return;
        processing = true;
        Actions.IsEnabled = false;
        (int Success, int Failure, string Result) result;
        try
        {
            result = await viewModel.HideSingleAsync(row, dialog.Reason);
            F_OrderNotice.Show(this, result.Success > 0 ? "注文を非表示にしました" : "注文非表示の結果", result.Result,
                result.Success > 0 ? OrderNoticeKind.Success : OrderNoticeKind.Error);
        }
        finally
        {
            Actions.IsEnabled = true;
            processing = false;
        }
        if (result.Success > 0) Close();
    }

    private sealed record DetailField(string Label, string Value, bool Highlight = false);
}
