using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

public sealed class HiddenSelectionRow(HiddenHistoryRow record, bool canSelect) : INotifyPropertyChanged
{
    private bool selected;
    public HiddenHistoryRow Record { get; } = record;
    public bool CanSelect { get; } = canSelect;
    public string SelectionHint => CanSelect ? "復元対象に選択" : "この管理種別または状態は既存機能で復元できません";
    public bool IsSelected
    {
        get => selected;
        set { if (selected == value) return; selected = value; PropertyChanged?.Invoke(this, new(nameof(IsSelected))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class HiddenDataPanel : UserControl
{
    private readonly DispatcherTimer searchTimer = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private IReadOnlyList<HiddenSelectionRow> allRows = [];
    private IReadOnlyList<HiddenSelectionRow> rows = [];
    private int page;
    private int version;
    private bool busy;
    private bool initialized;

    public HiddenDataPanel()
    {
        InitializeComponent();
        ModuleBox.ItemsSource = new[] { "すべて" }.Concat(HiddenHistoryService.GetModules(AppSession.Role)).ToArray();
        ModuleBox.SelectedIndex = 0;
        PageSizeBox.ItemsSource = new[] { 20, 50, 100 };
        PageSizeBox.SelectedIndex = 0;
        EligibilityBox.SelectedIndex = 0;
        initialized = true;
        searchTimer.Tick += async (_, _) => { searchTimer.Stop(); await ReloadAsync(); };
        Loaded += async (_, _) => { if (IsVisible) await ReloadAsync(); };
        Unloaded += (_, _) => { version++; searchTimer.Stop(); };
    }

    internal void ShowOrders(int? orderId)
    {
        initialized = false;
        ModuleBox.SelectedItem = "受注管理";
        SearchBox.Text = orderId is int id ? $"ORD-{id:000000}" : "";
        page = 0;
        initialized = true;
        if (IsLoaded) _ = ReloadAsync();
    }

    private int PageSize => PageSizeBox.SelectedItem is int count ? count : 20;
    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!initialized) return;
        page = 0;
        searchTimer.Stop(); searchTimer.Start();
    }
    private void ClearSearchClick(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }
    private void ModuleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized) return;
        page = 0;
        _ = ReloadAsync();
    }
    private void PageSizeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized) return;
        page = 0;
        UpdatePage();
    }
    private void ReloadClick(object sender, RoutedEventArgs e) => _ = ReloadAsync();

    public async Task ReloadAsync()
    {
        if (!initialized) return;
        searchTimer.Stop();
        var request = ++version;
        busy = true;
        RestoreButton.IsEnabled = false;
        SelectedText.Text = "読み込んでいます…";
        FeedbackText.Text = "";
        try
        {
            var module = ModuleBox.SelectedItem as string ?? "すべて";
            var keyword = SearchBox.Text;
            var records = await HiddenHistoryService.ReadAsync(module, keyword);
            if (request != version) return;
            // Existing module services own the final permission and state checks.
            var allowed = await Task.Run(() => HiddenHistoryService.RestorableRows(records));
            if (request != version) return;
            allRows = records.Select(x => new HiddenSelectionRow(x, allowed.Contains((x.Module, x.Id)))).ToArray();
            ApplyFilters(resetPage: false);
            SelectedText.Text = "0件選択中";
        }
        catch (Exception error)
        {
            if (request != version) return;
            System.Diagnostics.Trace.TraceError("非表示データを取得できませんでした: {0}", error);
            allRows = rows = [];
            FeedbackText.Text = error is UnauthorizedAccessException ? error.Message : "非表示データを取得できませんでした。再読込してください。";
        }
        finally
        {
            if (request == version) { busy = false; UpdatePage(); }
        }
    }

    private void UpdatePage()
    {
        if (!initialized) return;
        page = Math.Clamp(page, 0, Math.Max(0, (rows.Count - 1) / PageSize));
        HiddenGrid.ItemsSource = rows.Skip(page * PageSize).Take(PageSize).ToArray();
        TotalText.Text = $"（{rows.Count:N0}件）";
        RangeText.Text = rows.Count == 0 ? "0件" : $"{rows.Count:N0}件中 {page * PageSize + 1:N0}～{Math.Min(rows.Count, (page + 1) * PageSize):N0}件を表示";
        PageText.Text = $"{page + 1} / {Math.Max(1, (rows.Count - 1) / PageSize + 1)}";
        PreviousButton.IsEnabled = !busy && page > 0;
        NextButton.IsEnabled = !busy && (page + 1) * PageSize < rows.Count;
        UpdateSelection();
    }

    private void ToggleFiltersClick(object sender, RoutedEventArgs e)
    {
        AdvancedFilters.Visibility = AdvancedFilters.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        UpdateFilterToggle();
    }

    private void UpdateFilterToggle()
    {
        var expanded = AdvancedFilters.Visibility == Visibility.Visible;
        FilterChevron.Text = expanded ? "⌃" : "⌄";
        ToggleFiltersButton.Background = (Brush)FindResource(expanded ? "ThemePaleBlue" : "OrderInput");
        ToggleFiltersButton.BorderBrush = (Brush)FindResource(expanded ? "ThemePrimary" : "OrderInputBorder");
    }

    private void FilterTextChanged(object sender, TextChangedEventArgs e)
    {
        if (initialized) ApplyFilters(resetPage: true);
    }

    private void FilterDateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized) ApplyFilters(resetPage: true);
    }

    private void EligibilityChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized) ApplyFilters(resetPage: true);
    }

    private void ClearFiltersClick(object sender, RoutedEventArgs e)
    {
        ActorFilter.Clear();
        FromDate.SelectedDate = null;
        ToDate.SelectedDate = null;
        EligibilityBox.SelectedIndex = 0;
        AdvancedFilters.Visibility = Visibility.Collapsed;
        UpdateFilterToggle();
        ApplyFilters(resetPage: true);
    }

    private void ApplyFilters(bool resetPage)
    {
        var actor = ActorFilter.Text.Trim();
        var from = FromDate.SelectedDate?.Date;
        var to = ToDate.SelectedDate?.Date;
        var eligibility = EligibilityBox.SelectedIndex;
        var invalidRange = from.HasValue && to.HasValue && from.Value > to.Value;
        FeedbackText.Text = invalidRange ? "開始日は終了日以前の日付を指定してください。" : "";
        rows = invalidRange ? [] : allRows.Where(row =>
        {
            var record = row.Record;
            if (actor.Length > 0 && !record.ActorName.Contains(actor, StringComparison.CurrentCultureIgnoreCase)) return false;
            var hiddenDate = record.HiddenAt?.ToOffset(TimeSpan.FromHours(9)).Date;
            if (from.HasValue && (!hiddenDate.HasValue || hiddenDate.Value < from.Value)) return false;
            if (to.HasValue && (!hiddenDate.HasValue || hiddenDate.Value > to.Value)) return false;
            if (eligibility == 1 && !row.CanSelect) return false;
            if (eligibility == 2 && row.CanSelect) return false;
            return true;
        }).ToArray();
        if (resetPage) page = 0;
        UpdatePage();
    }
    private void PreviousClick(object sender, RoutedEventArgs e) { page--; UpdatePage(); }
    private void NextClick(object sender, RoutedEventArgs e) { page++; UpdatePage(); }
    private void RowSelectionClick(object sender, RoutedEventArgs e) => UpdateSelection();
    private void SelectPageClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectPageBox.IsChecked == true;
        foreach (var row in rows.Skip(page * PageSize).Take(PageSize).Where(x => x.CanSelect)) row.IsSelected = selected;
        UpdateSelection();
    }
    private void UpdateSelection()
    {
        if (!initialized) return;
        var count = rows.Count(x => x.IsSelected);
        SelectedText.Text = $"{count:N0}件選択中";
        RestoreButton.IsEnabled = !busy && count > 0;
        var onPage = rows.Skip(page * PageSize).Take(PageSize).Where(x => x.CanSelect).ToArray();
        SelectPageBox.IsEnabled = onPage.Length > 0;
        SelectPageBox.IsChecked = onPage.Length > 0 && onPage.All(x => x.IsSelected);
    }

    private async void RestoreClick(object sender, RoutedEventArgs e)
    {
        var selected = rows.Where(x => x.IsSelected).Select(x => x.Record).ToArray();
        if (selected.Length == 0 || busy) return;
        if (!F_OrderNotice.Confirm(Window.GetWindow(this), "選択したデータを復元しますか？",
                $"選択した{selected.Length:N0}件を復元しますか？", "復元する", "キャンセル")) return;
        busy = true; RestoreButton.IsEnabled = false;
        var succeeded = 0;
        var failures = new List<string>();
        var orderIds = selected.Where(x => x.Module == "受注管理").Select(x => x.Id).ToArray();
        if (orderIds.Length > 0)
        {
            // Reuse the existing reason-required bulk order restore dialog and its transaction handling.
            var dialog = new F_OrderHide(orderIds, restore: true) { Owner = Window.GetWindow(this) };
            dialog.ShowDialog();
            if (!dialog.HasAttempted) { busy = false; UpdateSelection(); return; }
            succeeded += dialog.SuccessfulOrderIds.Count;
            if (succeeded < orderIds.Length) failures.Add($"受注 {orderIds.Length - succeeded:N0}件を復元できませんでした。");
        }
        foreach (var record in selected.Where(x => x.Module != "受注管理"))
        {
            var result = await Task.Run(() => HiddenHistoryService.Restore(record));
            if (result.Succeeded) succeeded++;
            else failures.Add($"{record.Number}: {result.Message}");
        }
        busy = false;
        await ReloadAsync();
        FeedbackText.Foreground = (System.Windows.Media.Brush)FindResource(
            failures.Count == 0 ? "ThemePrimary" : "ThemeDangerText");
        FeedbackText.Text = failures.Count == 0 ? $"{succeeded:N0}件を復元しました。" :
            $"{succeeded:N0}件を復元しました。{failures.Count:N0}件は復元できませんでした。\n{string.Join("\n", failures.Take(5))}";
    }

    private void DetailClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not HiddenSelectionRow row) return;
        F_OrderNotice.Show(Window.GetWindow(this), $"{row.Record.Module}の非表示データ",
            $"対象番号：{row.Record.Number}\n対象名：{row.Record.Name}\n非表示日時：{row.Record.Timestamp}\n非表示理由：{row.Record.Reason}");
    }
}
