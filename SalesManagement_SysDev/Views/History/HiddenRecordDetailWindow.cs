using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace SalesManagement_SysDev;

internal sealed class HiddenRecordDetailWindow : HistoryReadOnlyWindow
{
    internal bool RestoreRequested { get; private set; }

    internal HiddenRecordDetailWindow(Window owner, HiddenHistoryRow row, bool canRestore,
        IReadOnlyList<(string Label, string Value)> related, bool canOpen)
        : base(owner, $"非表示データ詳細 — {row.Module}", $"{row.Number}　{row.Name}", 760, customTitleBar: true)
    {
        var fields = new List<(string Label, string Value)>
        {
            ("管理種別", row.Module), ("対象番号", row.Number), ("対象名", row.Name),
            ("非表示日時", row.Timestamp), ("非表示理由", row.Reason), ("操作社員", row.ActorName),
            ("営業所", row.OfficeName), ("復元可否", canRestore ? "復元可能" : "復元不可")
        };
        if (!canRestore) fields.Add(("復元不可理由", "この管理種別・状態または現在の権限では復元できません。"));
        var content = new StackPanel();
        AddSection(content, "非表示情報", fields);
        AddSection(content, "関連情報", related);
        Body.Children.Add(new ScrollViewer
        {
            Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        });

        var restore = new Button { Content = "復元する", Visibility = canRestore ? Visibility.Visible : Visibility.Collapsed, MinWidth = 96,
            Margin = new(0, 0, 8, 0), Style = (Style)FindResource("ThemePrimaryButton") };
        restore.Click += (_, _) => { RestoreRequested = true; DialogResult = true; };
        DockPanel.SetDock(restore, Dock.Right); Footer.Children.Add(restore);
        var open = new Button { Content = "対象データの詳細を開く", Visibility = canOpen ? Visibility.Visible : Visibility.Collapsed, Margin = new(0, 0, 8, 0) };
        open.Click += (_, _) => DialogResult = true;
        DockPanel.SetDock(open, Dock.Right); Footer.Children.Add(open);
    }

    private void AddSection(Panel parent, string heading, IReadOnlyList<(string Label, string Value)> fields)
    {
        parent.Children.Add(new TextBlock { Text = heading, FontSize = 16, FontWeight = FontWeights.SemiBold,
            Foreground = AppTheme.Text, Margin = new(0, 0, 0, 6) });
        var card = new Border { Style = (Style)FindResource("ThemeCard"), Padding = new(12), Margin = new(0, 0, 0, 12) };
        if (fields.Count == 0)
        {
            card.Child = new TextBlock { Text = "表示できる関連情報がありません。", Foreground = AppTheme.SecondaryText };
        }
        else
        {
            var layout = new UniformGrid { Columns = 2 };
            foreach (var (label, value) in fields)
            {
                var field = new DockPanel { Margin = new(0, 3, 12, 3) };
                var caption = new TextBlock { Text = label, Width = 96, FontSize = 13, Foreground = AppTheme.SecondaryText };
                DockPanel.SetDock(caption, Dock.Left); field.Children.Add(caption);
                field.Children.Add(new TextBlock { Text = value, FontSize = 14, Foreground = AppTheme.Text, TextWrapping = TextWrapping.Wrap });
                layout.Children.Add(field);
            }
            card.Child = layout;
        }
        parent.Children.Add(card);
    }
}

internal sealed class HiddenStockDetailWindow : HistoryReadOnlyWindow
{
    internal HiddenStockDetailWindow(Window owner, string number, string product, int productId, int quantity)
        : base(owner, "在庫詳細", $"{number}　{product}", 620, customTitleBar: true)
    {
        var fields = new StackPanel();
        foreach (var (label, value) in new[] { ("在庫番号", number), ("商品ID", productId.ToString()),
                     ("商品名", product), ("現在庫数", quantity.ToString("N0")), ("管理状態", "非表示") })
        {
            fields.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = AppTheme.SecondaryText });
            fields.Children.Add(new TextBlock { Text = value, FontSize = 14, Foreground = AppTheme.Text,
                TextWrapping = TextWrapping.Wrap, Margin = new(0, 2, 0, 8) });
        }
        Body.Children.Add(new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }
}
