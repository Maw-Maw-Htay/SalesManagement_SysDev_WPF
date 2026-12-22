using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

internal sealed class HistoryTimelineWindow : HistoryReadOnlyWindow
{
    private readonly StackPanel entries = new();
    private readonly ScrollViewer scroll;
    private readonly TextBlock count = new() { Text = "操作履歴", FontSize = 16, FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox sort;
    private IReadOnlyList<HistoryEventRow> records = [];
    private readonly Action<HistoryEventRow, Window?> showDetail;
    private bool loaded;

    internal HistoryTimelineWindow(Window owner, HistoryEventRow target, Action<HistoryEventRow, Window?> showDetail,
        Func<CancellationToken, Task<IReadOnlyList<HistoryEventRow>>>? read = null)
        : base(owner, "履歴タイムライン", $"{target.Module}　｜　{target.TargetNumber}　｜　{target.TargetName}",
            800, customTitleBar: true)
    {
        this.showDetail = showDetail;
        Height = Math.Min(500, SystemParameters.WorkArea.Height * .88);
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/SalesManagement_SysDev;component/Resources/HistoryPresentation.xaml", UriKind.Relative)
        });
        Body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Body.RowDefinitions.Add(new());
        var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        sort = new ComboBox { ItemsSource = new[] { "新しい順", "古い順" }, SelectedIndex = 0,
            Width = 120, Height = 36, Style = (Style)FindResource("FilterCombo") };
        System.Windows.Automation.AutomationProperties.SetName(sort, "タイムラインの並び順");
        DockPanel.SetDock(sort, Dock.Right);
        toolbar.Children.Add(sort); toolbar.Children.Add(count); Body.Children.Add(toolbar);
        scroll = new ScrollViewer { Content = entries, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1); Body.Children.Add(scroll);
        entries.Children.Add(Message("履歴を読み込んでいます…"));
        sort.IsEnabled = false;
        sort.SelectionChanged += (_, _) => { if (loaded) Render(); };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { Close(); e.Handled = true; } };
        Loaded += async (_, _) =>
        {
            if (loaded) return;
            var token = WindowToken;
            try
            {
                records = read == null ? await ReadAsync(target, token) : await read(token);
                if (token.IsCancellationRequested) return;
                loaded = true;
                sort.IsEnabled = records.Count > 1;
                Render();
                entries.Measure(new Size(Math.Max(300, Width - 64), double.PositiveInfinity));
                Height = Math.Clamp(entries.DesiredSize.Height + 205, MinHeight,
                    Math.Max(MinHeight, Math.Min(500, SystemParameters.WorkArea.Height * .88)));
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                entries.Children.Clear();
                entries.Children.Add(Message(error is UnauthorizedAccessException
                    ? "この履歴を参照する権限がありません。" : "履歴を取得できませんでした。"));
            }
            catch (Exception) when (token.IsCancellationRequested) { }
        };
    }

    private static async Task<IReadOnlyList<HistoryEventRow>> ReadAsync(HistoryEventRow target, CancellationToken token)
    {
        using var db = new SalesManagementContext();
        return await HistoryManagementService.ReadTimelineAsync(db, target, token);
    }

    private void Render()
    {
        count.Text = $"操作履歴（{records.Count:N0}件）";
        entries.Children.Clear();
        var ordered = sort.SelectedIndex == 0
            ? records.OrderByDescending(x => x.RecordedAt).ThenByDescending(x => x.EventId)
            : records.OrderBy(x => x.RecordedAt).ThenBy(x => x.EventId);
        foreach (var entry in ordered) entries.Children.Add(Card(entry));
        if (records.Count == 0) entries.Children.Add(Message("操作履歴がありません"));
        entries.Children.Add(Message("記録されている操作履歴は以上です。"));
        scroll.ScrollToTop();
    }

    private Grid Card(HistoryEventRow entry)
    {
        var color = HistoryTimelinePresentation.Color(entry.Operation);
        var row = new Grid { Tag = entry };
        row.ColumnDefinitions.Add(new() { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new());
        var rail = new Grid();
        rail.Children.Add(new Border { Width = 2, Background = AppTheme.Border, Margin = new Thickness(0, 12, 0, 0) });
        rail.Children.Add(new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14),
            Background = AppTheme.Surface, BorderBrush = color, BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top, Child = new LucideIcon
            {
                Width = 16, Height = 16, Stroke = color,
                Data = (Geometry)FindResource(HistoryTimelinePresentation.Icon(entry.Operation))
            } });
        row.Children.Add(rail);
        var body = new StackPanel();
        var heading = new DockPanel();
        var detail = new Button { Content = "詳細", Style = (Style)FindResource("OrderToolbarButton"),
            Height = 28, MinWidth = 54, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(8, 0, 0, 0) };
        detail.Click += (_, e) =>
        {
            e.Handled = true;
            var offset = scroll.VerticalOffset;
            showDetail(entry, this);
            // The caller may load detail asynchronously. Opening it leaves this visual tree intact.
            _ = Dispatcher.InvokeAsync(() => scroll.ScrollToVerticalOffset(offset), DispatcherPriority.Loaded);
        };
        DockPanel.SetDock(detail, Dock.Right); heading.Children.Add(detail);
        heading.Children.Add(new TextBlock { Text = entry.Operation, Foreground = color,
            FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(heading);
        body.Children.Add(new TextBlock { Text = $"操作日時　{entry.Timestamp}", Foreground = AppTheme.SecondaryText,
            FontSize = 12, Margin = new Thickness(0, 4, 0, 3), TextWrapping = TextWrapping.Wrap });
        var office = entry.ActorOffice ?? entry.OrderEntry?.ActorOfficeName;
        body.Children.Add(new TextBlock { Text = $"操作担当者　{entry.ActorName}"
            + (string.IsNullOrWhiteSpace(office) ? "" : $"　｜　営業所　{office}"),
            Foreground = AppTheme.Text, FontSize = 13, TextWrapping = TextWrapping.Wrap });
        var changes = HistoryTimelinePresentation.Changes(entry);
        if (changes.Count > 0)
            body.Children.Add(new TextBlock { Text = "変更内容", Foreground = AppTheme.SecondaryText,
                FontSize = 12, Margin = new Thickness(0, 8, 0, 0) });
        if (changes.Count == 0)
            body.Children.Add(new TextBlock { Text = "比較できる変更内容は記録されていません。",
                Foreground = AppTheme.SecondaryText, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) });
        foreach (var change in changes)
            body.Children.Add(new TextBlock { Text = $"{change.Field}：{change.Before} → {change.After}",
                Foreground = AppTheme.Text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
        var card = new Border { Background = AppTheme.Surface, BorderBrush = AppTheme.Border,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12),
            Margin = new Thickness(4, 0, 0, 10), Child = body };
        Grid.SetColumn(card, 1); row.Children.Add(card);
        return row;
    }

    private static TextBlock Message(string text) => new() { Text = text, Foreground = AppTheme.SecondaryText,
        FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 8, 4, 8) };
}

internal static class HistoryTimelinePresentation
{
    internal static Brush Color(string operation) => operation.Contains("非表示") ? AppTheme.DangerText
        : operation.Contains("復帰") || operation.Contains("復元") || operation.Contains("登録") || operation.Contains("確定")
            ? AppTheme.SuccessText : AppTheme.Accent;

    internal static string Icon(string operation) => operation.Contains("非表示") ? "IconEyeOff"
        : operation.Contains("復帰") || operation.Contains("復元") ? "IconRefresh"
        : operation.Contains("確定") ? "IconCheckCircle" : operation.Contains("登録") ? "IconPlus" : "IconHistory";

    internal static IReadOnlyList<HistoryComparison> Changes(HistoryEventRow entry)
    {
        if (entry.OrderEntry is { } order)
            return OrderHistoryAuditParser.Comparisons(order).Where(x => x.Changed)
                .Select(x => new HistoryComparison(x.Field, x.Before, x.After)).ToArray();
        if (entry.EmployeeEntry is { } employee)
        {
            var changes = new List<HistoryComparison>();
            if (employee.BeforeOfficeName != employee.AfterOfficeName)
                changes.Add(new("営業所", employee.BeforeOfficeName ?? "未記録", employee.AfterOfficeName));
            if (employee.BeforeRoleName != employee.AfterRoleName)
                changes.Add(new("役職", employee.BeforeRoleName ?? "未記録", employee.AfterRoleName));
            return changes;
        }
        return HistoryPresentation.Compare(entry.Module, entry.BeforeJson, entry.AfterJson);
    }
}
