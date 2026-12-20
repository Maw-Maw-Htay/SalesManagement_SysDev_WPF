using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SalesManagement_SysDev;

internal sealed partial class ChumonConfirmationDialog : Window
{
    internal ChumonConfirmationDialog(ChumonConfirmationPreview preview, Window? owner)
    {
        InitializeComponent();
        Owner = owner;
        WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        var area = SystemParameters.WorkArea;
        MaxWidth = area.Width * .96;
        MaxHeight = area.Height * .94;
        Width = Math.Min(MaxWidth, owner is { ActualWidth: > 0 } ? Math.Clamp(owner.ActualWidth * .95, 850, 920) : 900);
        Height = Math.Min(MaxHeight, owner is { ActualHeight: > 0 } ? Math.Clamp(owner.ActualHeight * .88, 400, 710) : 650);
        MinWidth = Math.Min(720, Width);
        MinHeight = Math.Min(340, Height);
        DataContext = preview;
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ChumonConfirmationPreview { CanConfirm: true }) return;
        ((UIElement)sender).IsEnabled = false;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Title_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void PreviewScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        ((ScrollViewer)sender).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    private void DetailsToggle_Changed(object sender, RoutedEventArgs e)
    {
        var button = (System.Windows.Controls.Primitives.ToggleButton)sender;
        for (DependencyObject? parent = button; parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not DataGridRow row) continue;
            row.DetailsVisibility = button.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            break;
        }
    }
}

internal sealed record ChumonStockIssue(string ProductCode, string ProductName, long Required, string Current,
    long? Shortage, string Reason);

internal sealed record ChumonBlockedOrder(string OrderNumber, string CustomerName, string Reason, IReadOnlyList<ChumonStockIssue> Issues)
{
    public string ProductCount => Issues.Count == 0 ? "—" : Issues.Count.ToString("N0");
    public bool HasIssues => Issues.Count > 0;
}

internal sealed class ChumonConfirmationPreview
{
    private readonly Dictionary<int, long> allocated = [];
    private readonly List<OrderDetailView> eligible = [];
    private readonly List<ChumonBlockedOrder> blocked = [];

    public IReadOnlyList<OrderDetailView> Eligible => eligible;
    public IReadOnlyList<ChumonBlockedOrder> Blocked => blocked;
    public int SelectedCount => Eligible.Count + Blocked.Count;
    public int EligibleCount => Eligible.Count;
    public int BlockedCount => Blocked.Count;
    public bool CanConfirm => EligibleCount > 0;
    public bool HasBlocked => BlockedCount > 0;
    public string BlockedNotice => Blocked.All(order => order.HasIssues)
        ? "以下の注文は在庫情報に問題があるため、確定対象から除外されます。"
        : "以下の注文は在庫や注文状態などの確認結果により、確定対象から除外されます。";
    public string EligibleTotal => Eligible.Any(order => order.Total.HasValue)
        ? Eligible.Sum(order => order.Total).GetValueOrDefault().ToString("¥#,##0")
            + (Eligible.Any(order => !order.Total.HasValue) ? "（記録のある注文分）" : "")
        : "—";
    public string Footer => CanConfirm
        ? $"確定可能な{EligibleCount:N0}件のみ処理します。" + (Blocked.All(order => order.HasIssues)
            ? "確定不可の注文は未確定のまま残ります。" : "確定不可の注文は処理対象外です。")
        : "確定可能な注文がありません。在庫情報を確認してください。";

    internal bool Evaluate(OrderManagementRow row, OrderDetailView? order)
    {
        var reason = (row.State, order) switch
        {
            ("確定済み", _) or (_, { State: "確定済み" }) => "すでに確定済みです。",
            (_, null) => "注文詳細を取得できませんでした。再読込してください。",
            (_, { ManagementState: not "通常表示" }) => "通常表示の注文のみ確定できます。",
            _ when order.Lines.Count == 0 || order.Lines.Any(line => line.Quantity <= 0) => "有効な明細がありません。",
            _ => null
        };
        if (reason != null || order == null)
        {
            blocked.Add(new(row.OrderNumber, order?.CustomerName ?? row.Customer, reason!, []));
            return false;
        }

        var products = order.Lines.GroupBy(line => line.ProductId).ToArray();
        var issues = new List<ChumonStockIssue>();
        foreach (var product in products)
        {
            var line = product.First();
            var required = product.Sum(item => (long)item.Quantity);
            var reserved = allocated.GetValueOrDefault(line.ProductId);
            long? remaining = line.Stock.State == InventoryStockState.Available && line.Stock.Quantity is >= 0
                ? Math.Max(0, line.Stock.Quantity.Value - reserved) : null;
            if (remaining >= required) continue;
            var stockReason = remaining.HasValue ? (line.Stock.Quantity == 0 ? "在庫切れ"
                : reserved > 0 ? "在庫不足（先行する確定対象分を考慮）" : "在庫不足")
                : line.Stock.State == InventoryStockState.MissingRecord ? "在庫未登録" : $"在庫確認不可（{line.Availability}）";
            issues.Add(new(line.ProductCode, line.ProductName, required, line.CurrentStockText,
                remaining.HasValue ? required - remaining.Value : null, stockReason));
        }
        if (issues.Count > 0)
        {
            blocked.Add(new(order.OrderNumber, order.CustomerName, string.Join("、", issues.Select(issue => issue.Reason).Distinct()), issues));
            return false;
        }
        foreach (var product in products)
            allocated[product.Key] = allocated.GetValueOrDefault(product.Key) + product.Sum(line => (long)line.Quantity);
        eligible.Add(order);
        return true;
    }
}

internal static class ChumonConfirmation
{
    internal static async Task<bool?> ShowAsync(Window? owner, ChumonManagementViewModel viewModel,
        IReadOnlyCollection<OrderManagementRow> rows)
    {
        var preview = new ChumonConfirmationPreview();
        var ready = new List<OrderManagementRow>();
        foreach (var row in rows.DistinctBy(row => row.OrderId))
        {
            var detail = row.State == "確定済み" ? null : await viewModel.GetDetailsAsync(row.OrderId);
            if (preview.Evaluate(row, detail)) ready.Add(row);
        }
        if (new ChumonConfirmationDialog(preview, owner).ShowDialog() != true) return null;

        var result = await viewModel.ConfirmRowsAsync(ready);
        var kind = result.Success == 0 ? OrderNoticeKind.Error
            : result.Failure > 0 || preview.HasBlocked ? OrderNoticeKind.Warning : OrderNoticeKind.Success;
        var summary = result.Result;
        if (preview.HasBlocked)
            summary += "\n\n事前確認で対象外になった注文\n" +
                string.Join("\n", preview.Blocked.Select(order => $"{order.OrderNumber}　{order.Reason}"));
        F_OrderNotice.ShowScrollable(owner, "注文確定の結果", summary, kind);
        return result.Success > 0;
    }
}
