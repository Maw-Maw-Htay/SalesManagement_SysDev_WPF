using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

internal sealed class InventoryReorderDialog : Window
{
    private readonly InventoryRowData product;
    private readonly InventoryReorderSnapshot snapshot;
    private readonly RadioButton fixedMode = new() { Content = "定量発注方式", Margin = new Thickness(0, 0, 18, 0) };
    private readonly RadioButton periodicMode = new() { Content = "定期発注方式" };
    private readonly TextBox reorderPoint = Field();
    private readonly TextBox orderQuantity = Field();
    private readonly TextBox intervalDays = Field();
    private readonly TextBox targetQuantity = Field();
    private readonly DatePicker nextOrderDate = new() { Height = 34 };
    private readonly StackPanel fixedFields = new();
    private readonly StackPanel periodicFields = new();
    private readonly Button saveButton = new() { Content = "保存", MinWidth = 100, IsDefault = true };

    internal InventoryReorderDialog(InventoryRowData product, InventoryReorderSnapshot snapshot, Window? owner)
    {
        this.product = product;
        this.snapshot = snapshot;
        Title = "発注方式設定";
        Width = 540;
        SizeToContent = SizeToContent.Height;
        MinWidth = 480;
        WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        Owner = owner;
        ShowInTaskbar = false;
        Background = AppTheme.Canvas;

        var root = new DockPanel { Margin = new Thickness(20) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = new Button { Content = "キャンセル", MinWidth = 100, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        actions.Children.Add(cancel);
        actions.Children.Add(saveButton);
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);

        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = $"{product.DisplayCode}  {product.ProductName}", FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = $"現在庫数：{product.QuantityText}　安全在庫数：{product.SafetyStockText}", Margin = new Thickness(0, 5, 0, 14), Foreground = AppTheme.SecondaryText });
        content.Children.Add(new TextBlock { Text = $"未入庫の発注明細：{snapshot.OutstandingQuantity:N0} 個", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        var modes = new StackPanel { Orientation = Orientation.Horizontal };
        modes.Children.Add(fixedMode);
        modes.Children.Add(periodicMode);
        content.Children.Add(modes);
        fixedFields.Orientation = Orientation.Horizontal;
        fixedFields.Children.Add(FieldGroup("発注点（個）", reorderPoint));
        fixedFields.Children.Add(FieldGroup("発注数量（個）", orderQuantity));
        content.Children.Add(fixedFields);
        periodicFields.Orientation = Orientation.Horizontal;
        periodicFields.Children.Add(FieldGroup("発注間隔（日）", intervalDays));
        periodicFields.Children.Add(FieldGroup("目標在庫数（個）", targetQuantity));
        periodicFields.Children.Add(FieldGroup("次回発注予定日", nextOrderDate));
        content.Children.Add(periodicFields);
        content.Children.Add(new TextBlock { Text = "この画面は目安を表示します。自動発注は行いません。", Margin = new Thickness(0, 12, 0, 0), Foreground = AppTheme.SecondaryText, TextWrapping = TextWrapping.Wrap });
        root.Children.Add(content);
        Content = root;

        var policy = snapshot.Policy;
        fixedMode.IsChecked = policy?.Mode != InventoryReorderMode.Periodic;
        periodicMode.IsChecked = policy?.Mode == InventoryReorderMode.Periodic;
        reorderPoint.Text = (policy?.ReorderPoint ?? product.SafetyStock ?? 0).ToString();
        orderQuantity.Text = (policy?.OrderQuantity ?? 1).ToString();
        intervalDays.Text = (policy?.IntervalDays ?? 30).ToString();
        targetQuantity.Text = (policy?.TargetQuantity ?? 1).ToString();
        nextOrderDate.SelectedDate = policy?.NextOrderDate ?? DateTime.Today;
        fixedMode.Checked += (_, _) => UpdateMode();
        periodicMode.Checked += (_, _) => UpdateMode();
        saveButton.Click += Save_Click;
        UpdateMode();
    }

    private void UpdateMode()
    {
        fixedFields.Visibility = fixedMode.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        periodicFields.Visibility = fixedMode.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var isFixed = fixedMode.IsChecked == true;
        InventoryReorderPolicy policy;
        if (isFixed)
        {
            if (!TryNumber(reorderPoint, out var point, allowZero: true) || !TryNumber(orderQuantity, out var quantity))
            { MessageBox.Show(this, "発注点は0以上、発注数量は1以上の整数で入力してください。", Title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            policy = new(InventoryReorderMode.FixedQuantity, point, quantity, null, null, null);
        }
        else
        {
            if (!TryNumber(intervalDays, out var days) || !TryNumber(targetQuantity, out var target) || nextOrderDate.SelectedDate is not { } date)
            { MessageBox.Show(this, "発注間隔・目標在庫数は1以上の整数、次回発注予定日は有効な日付で入力してください。", Title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            policy = new(InventoryReorderMode.Periodic, null, null, days, target, date.Date);
        }
        saveButton.IsEnabled = false;
        try
        {
            var result = await InventoryService.SaveReorderAsync(product.ProductId, snapshot.Version, policy);
            if (!result.Succeeded)
            { MessageBox.Show(this, result.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            DialogResult = true;
        }
        finally { saveButton.IsEnabled = true; }
    }

    private static bool TryNumber(TextBox field, out int value, bool allowZero = false) =>
        int.TryParse(field.Text, out value) && value >= (allowZero ? 0 : 1);

    private static TextBox Field() => new() { Width = 135, Height = 34, Margin = new Thickness(0, 3, 12, 10), VerticalContentAlignment = VerticalAlignment.Center };

    private static StackPanel FieldGroup(string label, Control field)
    {
        var group = new StackPanel { Margin = new Thickness(0, 8, 8, 0) };
        group.Children.Add(new TextBlock { Text = label, Foreground = AppTheme.SecondaryText, Margin = new Thickness(0, 0, 0, 4) });
        group.Children.Add(field);
        return group;
    }
}
