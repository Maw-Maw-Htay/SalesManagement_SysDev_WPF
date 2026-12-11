using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SalesManagement_SysDev;

internal sealed class HiddenHistoryWindow : HistoryReadOnlyWindow
{
    private readonly ComboBox modules = new() { MinWidth = 120, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox search = new() { MinWidth = 160, ToolTip = "番号・名称・非表示理由で検索" };
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly DataGrid grid = new() { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false };
    private readonly TextBlock count = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button previous = new() { Content = "前へ", Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button next = new() { Content = "次へ", Margin = new Thickness(8, 0, 8, 0) };
    private IReadOnlyList<HiddenHistoryRow> rows = [];
    private int page, request;
    private bool loading;

    internal HiddenHistoryWindow(Window owner) : base(owner, "非表示データ一覧", "参照専用です。注文は閲覧のみ。受注の復元には受注管理の「非表示」タブを使ってください。", 1000)
    {
        modules.ItemsSource = new[] { "すべて" }.Concat(HiddenHistoryService.GetModules(AppSession.Role)).ToArray();
        modules.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(modules, "非表示データの業務区分");
        System.Windows.Automation.AutomationProperties.SetName(search, "番号・名称・非表示理由で検索");
        var filters = new DockPanel(); filters.Children.Add(modules);
        var reload = new Button { Content = "検索・再読込", Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(reload, Dock.Right); filters.Children.Add(reload); filters.Children.Add(search);
        Body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Body.RowDefinitions.Add(new() { Height = GridLength.Auto }); Body.RowDefinitions.Add(new());
        Body.Children.Add(filters); Grid.SetRow(message, 1); Body.Children.Add(message); Grid.SetRow(grid, 2); Body.Children.Add(grid);
        foreach (var (header, property) in new[] { ("業務", "Module"), ("番号", "Number"), ("対象名", "Name"), ("非表示理由", "Reason"), ("非表示日時", "Timestamp") })
        {
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
            style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(property)));
            grid.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(property), ElementStyle = style,
                Width = new DataGridLength(property == "Reason" ? 2 : 1, DataGridLengthUnitType.Star) });
        }
        foreach (var button in new[] { next, previous }) { DockPanel.SetDock(button, Dock.Right); Footer.Children.Add(button); }
        Footer.Children.Add(count);
        previous.Click += (_, _) => { page--; UpdatePage(); }; next.Click += (_, _) => { page++; UpdatePage(); };
        reload.Click += async (_, _) => await ReloadAsync();
        search.KeyDown += async (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) await ReloadAsync(); };
        modules.SelectionChanged += async (_, _) => { if (IsLoaded) await ReloadAsync(); };
        Loaded += async (_, _) => await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        var version = ++request;
        var token = WindowToken;
        loading = true; rows = []; page = 0; UpdatePage(); message.Text = "読み込んでいます…";
        try
        {
            var result = await HiddenHistoryService.ReadAsync(modules.SelectedItem as string ?? "", search.Text, token);
            if (token.IsCancellationRequested || version != request) return;
            rows = result;
            message.Text = "現在の非表示フラグで抽出しています。理由・非表示日時が保存されていない場合は「未記録」です。";
        }
        catch (Exception ex) when (!token.IsCancellationRequested && version == request)
        { message.Text = ex is UnauthorizedAccessException ? ex.Message : "非表示データを取得できませんでした。再読込してください。"; }
        catch (Exception) when (token.IsCancellationRequested || version != request) { }
        finally { if (!token.IsCancellationRequested && version == request) { loading = false; UpdatePage(); } }
    }

    private void UpdatePage()
    {
        page = Math.Clamp(page, 0, Math.Max(0, (rows.Count - 1) / 20));
        grid.ItemsSource = rows.Skip(page * 20).Take(20).ToArray();
        previous.IsEnabled = !loading && page > 0; next.IsEnabled = !loading && (page + 1) * 20 < rows.Count;
        count.Text = loading ? "—" : rows.Count == 0 ? "該当する非表示データはありません" : $"{page * 20 + 1}～{Math.Min(rows.Count, (page + 1) * 20)}件 / 全{rows.Count}件";
    }
}
