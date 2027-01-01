using System.Globalization;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public partial class HistoryManagementView : UserControl
{
    private readonly ManagementSelectionPresenter<HistoryEventRow> selection;
    private ManagementSearchState? searchConditions;
    public RelayCommand SortAscendingCommand { get; }
    public RelayCommand SortDescendingCommand { get; }

    private static bool CanReadOperationHistory => HistoryManagementService.GetModules(AppSession.Role).Count > 0;
    private readonly int? employeeScope;
    private readonly Action<int> openOrder;
    private readonly Action? onHistoryViewed;
    private readonly string defaultModule;
    private readonly DispatcherTimer searchTimer;
    private CancellationTokenSource? loadCancellation;
    private int pageIndex;
    private string sortColumn = nameof(HistoryEventRow.Timestamp);
    private ListSortDirection sortDirection = ListSortDirection.Descending;
    private bool initializing = true;
    private bool updatingFilters;
    private readonly HashSet<DatePicker> invalidDates = [];
    private const string EmployeeHistoryPrompt = "対象番号・対象名・担当者・変更内容で検索...";

    public HistoryManagementView(Action<int> openOrder, Action? onHistoryViewed = null,
        bool startInEmployeeHistory = false, int? employeeId = null)
    {
        this.openOrder = openOrder;
        this.onHistoryViewed = onHistoryViewed;
        SortAscendingCommand = new RelayCommand(value => SetHistorySort(value as string, ListSortDirection.Ascending));
        SortDescendingCommand = new RelayCommand(value => SetHistorySort(value as string, ListSortDirection.Descending));
        InitializeComponent();
        selection = new(HistoryGrid, null, () => HistoryGrid.Items.OfType<HistoryEventRow>().ToArray(),
            row => (row.SharedEventId.HasValue, row.Module, row.EventId), _ => true,
            row => { ShowDetails(row); return Task.CompletedTask; }, hasSelectionColumn: false,
            canInteract: () => CanReadOperationHistory, noun: "操作履歴",
            changed: selected => TimelineButton.IsEnabled = selected.Count == 1);
        HiddenPanel.OpenOrder = openOrder;

        var useEmployeeHistory = startInEmployeeHistory && AppSession.IsAdmin;
        employeeScope = useEmployeeHistory ? employeeId : null;
        defaultModule = useEmployeeHistory ? HistoryManagementService.EmployeesModule : "すべて";
        if (CanReadOperationHistory)
        {
            var modules = HistoryManagementService.GetModules(AppSession.Role);
            if (employeeScope.HasValue)
                modules = [new(HistoryManagementService.EmployeesModule, "社員", true)];
            ModuleFilter.ItemsSource = modules.Where(x => x.HasAuditSource)
                .Select(x => x.Key.Length == 0 ? "すべて" : x.Key).ToArray();
            ModuleFilter.SelectedItem = defaultModule;
            PageSizePicker.ItemsSource = new[] { 20, 50, 100 };
            PageSizePicker.SelectedIndex = 0;
            if (useEmployeeHistory && employeeId is { } id)
                SearchBox.Text = $"E-{id:0000}";
            SetOperationOptions();
            OperationFilter.SelectedIndex = 0;
            UpdateSortIndicators();
        }
        initializing = false;

        searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        searchTimer.Tick += async (_, _) =>
        {
            searchTimer.Stop();
            await ReloadAsync();
        };
        Loaded += View_Loaded;
        Unloaded += View_Unloaded;

        searchConditions = HistorySearchConditions.Create(SearchBox, ModuleFilter, OperationFilter, ActorFilter,
            FromDate, ToDate, "操作種別", "操作期間",
            () =>
            {
                FromDate.SelectedDate = ToDate.SelectedDate = null;
                FromDate.Text = ToDate.Text = "";
                invalidDates.Clear();
                HistoryListUi.MarkShortcut(DateShortcuts, null);
            },
            change =>
            {
                updatingFilters = true;
                try { change(); }
                finally { updatingFilters = false; }
                ScheduleReload(resetPage: true, immediate: true);
            });
        ActiveFilterChips.ItemsSource = searchConditions.Chips;
        SetSelectedTab(!CanReadOperationHistory);
        if (CanReadOperationHistory) UpdateSearchPlaceholder();

    }

    private void OperationTab_Click(object sender, RoutedEventArgs e)
    { if (CanReadOperationHistory) SetSelectedTab(false); }
    private void HiddenTab_Click(object sender, RoutedEventArgs e) => SetSelectedTab(true);
    internal void ShowOperationTab()
    {
        if (CanReadOperationHistory) SetSelectedTab(false);
    }

    internal void ShowHiddenOrders(int? orderId)
    {
        HiddenPanel.ShowOrders(orderId);
        SetSelectedTab(true);
    }

    private void SetSelectedTab(bool hidden)
    {
        hidden |= !CanReadOperationHistory;
        OperationTab.Visibility = CanReadOperationHistory ? Visibility.Visible : Visibility.Collapsed;
        TimelineButton.Visibility = CanReadOperationHistory ? Visibility.Visible : Visibility.Collapsed;
        OperationToolbar.Visibility = !hidden && CanReadOperationHistory ? Visibility.Visible : Visibility.Collapsed;
        OperationList.Visibility = !hidden && CanReadOperationHistory ? Visibility.Visible : Visibility.Collapsed;
        HiddenPanel.ClearHistorySelection();
        HiddenPanel.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
        if (hidden)
        {
            AdvancedFilters.Visibility = Visibility.Collapsed;
            UpdateFilterToggle();
        }
        OperationTab.Background = hidden ? (Brush)FindResource("ThemeSurface") : (Brush)FindResource("ThemePrimary");
        OperationTab.Foreground = hidden ? (Brush)FindResource("ThemeText") : Brushes.White;
        OperationTab.BorderBrush = hidden ? (Brush)FindResource("OrderInputBorder") : (Brush)FindResource("ThemePrimary");
        HiddenTab.Background = hidden ? (Brush)FindResource("ThemePrimary") : (Brush)FindResource("ThemeSurface");
        HiddenTab.Foreground = hidden ? Brushes.White : (Brush)FindResource("ThemeText");
        HiddenTab.BorderBrush = hidden ? (Brush)FindResource("ThemePrimary") : (Brush)FindResource("OrderInputBorder");
        if (hidden && IsLoaded) _ = HiddenPanel.ReloadAsync();
    }

    private void View_Loaded(object sender, RoutedEventArgs e)
    {
        if (CanReadOperationHistory) _ = ReloadAsync();
    }

    private void View_Unloaded(object sender, RoutedEventArgs e)
    {
        searchTimer.Stop();
        loadCancellation?.Cancel();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!CanReadOperationHistory) return;
        UpdateSearchPlaceholder();
        if (!initializing && !updatingFilters) ScheduleReload(resetPage: true);
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e) => SearchBox.Clear();

    private void ActorFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (CanReadOperationHistory && !initializing && !updatingFilters) ScheduleReload(resetPage: true);
    }

    private void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!CanReadOperationHistory || initializing || updatingFilters) return;
        if (ReferenceEquals(sender, ModuleFilter))
        {
            var previous = OperationFilter.SelectedItem as string;
            SetOperationOptions();
            if (previous != null && OperationFilter.Items.Contains(previous)) OperationFilter.SelectedItem = previous;
            else OperationFilter.SelectedIndex = 0;
            UpdateSearchPlaceholder();

        }
        ScheduleReload(resetPage: true, immediate: true);
    }

    private void DateFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (sender is DatePicker picker) invalidDates.Remove(picker);
        if (!initializing && !updatingFilters) HistoryListUi.MarkShortcut(DateShortcuts, null);
        if (!initializing && !updatingFilters) ScheduleReload(resetPage: true, immediate: true);
    }

    private void DateFilter_Invalid(object? sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        if (sender is DatePicker picker) invalidDates.Add(picker);
        ClearConditionsButton.Visibility = Visibility.Visible;
        searchTimer.Stop(); loadCancellation?.Cancel();
        ShowError("日付を確認してください（例：2026/11/16）。");
    }

    private void SetOperationOptions()
    {
        var selectedModule = ModuleFilter.SelectedItem as string ?? "すべて";
        var operations = HistoryManagementService.GetOperationOptions(AppSession.Role, selectedModule);
        OperationFilter.ItemsSource = new[] { "すべて" }.Concat(operations).ToArray();
    }

    private void ToggleFilters_Click(object sender, RoutedEventArgs e)
    {
        AdvancedFilters.Visibility = AdvancedFilters.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        UpdateFilterToggle();
    }

    private void UpdateFilterToggle()
    {
        var expanded = AdvancedFilters.Visibility == Visibility.Visible;
        AdvancedChevron.Text = expanded ? "⌃" : "⌄";
        ToggleFiltersButton.Background = (Brush)FindResource(expanded ? "ThemePaleBlue" : "OrderInput");
        ToggleFiltersButton.BorderBrush = (Brush)FindResource(expanded ? "ThemePrimary" : "OrderInputBorder");
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        updatingFilters = true;
        ModuleFilter.SelectedItem = defaultModule;
        SetOperationOptions();
        OperationFilter.SelectedIndex = 0;
        FromDate.SelectedDate = null;
        ToDate.SelectedDate = null;
        FromDate.Text = ToDate.Text = "";
        invalidDates.Clear();
        ActorFilter.Clear();


        HistoryListUi.MarkShortcut(DateShortcuts, null);
        SearchBox.Clear();
        updatingFilters = false;
        UpdateSearchPlaceholder();
        AdvancedFilters.Visibility = Visibility.Collapsed;
        UpdateFilterToggle();
        ScheduleReload(resetPage: true, immediate: true);
    }

    private void Reload_Click(object sender, RoutedEventArgs e) => _ = ReloadAsync();

    private void PreviousPage_Click(object sender, RoutedEventArgs e)
    {
        if (pageIndex == 0) return;
        pageIndex--;
        _ = ReloadAsync();
    }

    private void NextPage_Click(object sender, RoutedEventArgs e)
    {
        pageIndex++;
        _ = ReloadAsync();
    }

    private void PageSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!initializing) ScheduleReload(resetPage: true, immediate: true);
    }

    private string SelectedModule => ModuleFilter.SelectedItem is string value && value != "すべて" ? value : "";

    private void SetHistorySort(string? column, ListSortDirection direction)
    {
        if (string.IsNullOrEmpty(column) || !HistoryGrid.Columns.Any(item => item.CanUserSort && item.SortMemberPath == column)) return;
        sortColumn = column;
        sortDirection = direction;
        UpdateSortIndicators();
        ScheduleReload(resetPage: true, immediate: true);
    }

    private void HistoryGridSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        sortDirection = sortColumn == e.Column.SortMemberPath && sortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending : ListSortDirection.Ascending;
        sortColumn = e.Column.SortMemberPath;
        UpdateSortIndicators();
        ScheduleReload(resetPage: true, immediate: true);
    }

    private void UpdateSortIndicators()
    {
        foreach (var column in HistoryGrid.Columns)
            column.SortDirection = column.SortMemberPath == sortColumn ? sortDirection : null;
    }

    private void DateShortcutClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton button) return;
        updatingFilters = true;
        (FromDate.SelectedDate, ToDate.SelectedDate) = HistoryListUi.DateRange(button.Tag as string, DateTime.Today);
        FromDate.Text = FromDate.SelectedDate?.ToShortDateString() ?? "";
        ToDate.Text = ToDate.SelectedDate?.ToShortDateString() ?? "";
        invalidDates.Clear();
        updatingFilters = false;
        HistoryListUi.MarkShortcut(DateShortcuts, button);
        ScheduleReload(resetPage: true, immediate: true);
    }

    private void ScheduleReload(bool resetPage, bool immediate = false)
    {
        searchConditions?.Refresh();
        if (resetPage) pageIndex = 0;
        loadCancellation?.Cancel();
        searchTimer.Stop();
        invalidDates.RemoveWhere(picker => string.IsNullOrWhiteSpace(picker.Text)
            || DateTime.TryParse(picker.Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out _));
        if (invalidDates.Count > 0) { ShowError("操作日時を正しい日付で入力するか、条件をクリアしてください。"); return; }
        if (immediate) _ = ReloadAsync();
        else searchTimer.Start();
    }

    private async Task ReloadAsync()
    {
        if (!CanReadOperationHistory) return;
        searchConditions?.Refresh();
        searchTimer.Stop();
        if (invalidDates.Count > 0)
        {
            ShowError("操作日時を正しい日付で入力するか、条件をクリアしてください。");
            return;
        }
        if (FromDate.SelectedDate.HasValue && ToDate.SelectedDate.HasValue
            && FromDate.SelectedDate.Value.Date > ToDate.SelectedDate.Value.Date)
        {
            ClearConditionsButton.Visibility = Visibility.Visible;
            ShowError("開始日は終了日以前の日付を指定してください。");
            return;
        }

        loadCancellation?.Cancel();
        loadCancellation?.Dispose();
        loadCancellation = new CancellationTokenSource();
        var token = loadCancellation.Token;
        var selectedOperation = OperationFilter.SelectedItem as string;
        var filter = new HistoryManagementFilter
        {
            Module = SelectedModule,
            Operation = string.IsNullOrWhiteSpace(selectedOperation) || selectedOperation == "すべて" ? "" : selectedOperation,
            From = FromDate.SelectedDate,
            To = ToDate.SelectedDate,
            Actor = ActorFilter.Text,
            SortColumn = sortColumn,
            SortDescending = sortDirection == ListSortDirection.Descending,
            Keyword = SearchBox.Text,
            EmployeeId = employeeScope,
            PageIndex = pageIndex,
            PageSize = PageSizePicker.SelectedItem is int size ? size : 20
        };
        AdvancedCaption.Text = filter.Operation.Length > 0 || filter.Actor.Trim().Length > 0 || filter.From.HasValue || filter.To.HasValue
            || filter.TargetNumber.Trim().Length > 0 || filter.TargetName.Trim().Length > 0 ? "詳細条件（適用中）" : "詳細条件";

        ClearConditionsButton.Visibility = AdvancedCaption.Text != "詳細条件" || !string.IsNullOrWhiteSpace(SearchBox.Text) || SelectedModule.Length > 0
            ? Visibility.Visible : Visibility.Collapsed;
        LoadingOverlay.Visibility = Visibility.Visible;
        EmptyState.Visibility = Visibility.Collapsed;
        ErrorOverlay.Visibility = Visibility.Collapsed;
        PreviousPageButton.IsEnabled = false;
        NextPageButton.IsEnabled = false;
        PageButtons.Children.Clear(); HistoryGrid.ItemsSource = null;
        try
        {
            using var db = new SalesManagementContext();
            var result = await HistoryManagementService.ReadAsync(db, filter, token);
            if (token.IsCancellationRequested) return;

            pageIndex = result.PageIndex;
            HistoryGrid.ItemsSource = result.Rows;
            LoadingOverlay.Visibility = Visibility.Collapsed;
            var hasSource = result.Counts.ContainsKey(filter.Module);
            EmptyTitle.Text = hasSource ? "該当する操作履歴がありません" : "この業務の操作履歴は記録されていません";
            EmptyHint.Text = filter.Module == HistoryManagementService.MasterModule && !hasSource ? "顧客・商品の過去の変更は記録されていません。"
                : hasSource ? "検索条件を変更してお試しください。" : "対象データは各管理画面で確認できます。";
            EmptyState.Visibility = result.Total == 0 ? Visibility.Visible : Visibility.Collapsed;
            ErrorOverlay.Visibility = Visibility.Collapsed;

            ResultCount.Text = $"（{result.Total:N0}件）";
            RangeText.Text = HistoryListUi.Range(result.Total, result.PageIndex, result.PageSize);
            HistoryListUi.SetPages(PageButtons, result.PageIndex, result.Total == 0 ? 0 : (result.Total - 1) / result.PageSize + 1,
                target => { pageIndex = target; _ = ReloadAsync(); });
            PreviousPageButton.IsEnabled = result.PageIndex > 0;
            NextPageButton.IsEnabled = (result.PageIndex + 1) * result.PageSize < result.Total;
            if (hasSource) onHistoryViewed?.Invoke();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            ShowError(ex is UnauthorizedAccessException ? ex.Message : "履歴を取得できませんでした。接続状態を確認して再読込してください。");
        }
    }

    private void ShowError(string message)
    {
        LoadingOverlay.Visibility = Visibility.Collapsed;
        EmptyState.Visibility = Visibility.Collapsed;
        ErrorText.Text = message;
        ErrorOverlay.Visibility = Visibility.Visible;
        PreviousPageButton.IsEnabled = false;
        NextPageButton.IsEnabled = false;
        PageButtons.Children.Clear(); HistoryGrid.ItemsSource = null; ResultCount.Text = "—"; RangeText.Text = "";
    }

    private void UpdateSearchPlaceholder()
    {
        var prompt = Equals(ModuleFilter?.SelectedItem, HistoryManagementService.EmployeesModule)
            ? EmployeeHistoryPrompt
            : "対象番号・対象名・担当者・変更内容で検索...";
        if (SearchPlaceholder == null || SearchBox == null) return;
        SearchPlaceholder.Text = prompt;
        AutomationProperties.SetName(SearchBox, prompt);
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (ClearSearchButton != null) ClearSearchButton.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OpenDetails_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is HistoryEventRow row) ShowDetails(row);
        e.Handled = true;
    }

    private void HistoryGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (TimelineButton != null) TimelineButton.IsEnabled = HistoryGrid.SelectedItems.Count == 1; }

    private void Timeline_Click(object sender, RoutedEventArgs e)
    {
        if (CanReadOperationHistory && HistoryGrid.SelectedItems.Count == 1 && HistoryGrid.SelectedItem is HistoryEventRow row && Window.GetWindow(this) is { } owner)
            new HistoryTimelineWindow(owner, row, ShowDetails).ShowDialog();
    }

    private void ShowDetails(HistoryEventRow row) => ShowDetails(row, Window.GetWindow(this) ?? Application.Current.MainWindow);

    private async void ShowDetails(HistoryEventRow row, Window? owner)
    {
        if (owner == null || !owner.IsVisible
            || !HistoryManagementService.GetModules(AppSession.Role).Any(module => module.Key == row.Module)) return;
        var canOpen = false;
        try
        {
            using var db = new SalesManagementContext();
            if (row.SharedEventId is long sharedId)
            {
                var current = await HistoryManagementService.ReadSharedDetailsAsync(db, sharedId, default);
                if (current == null) return;
                row = current;
            }
            var actor = await HistoryManagementService.GetAuthorizedViewerAsync(db, default, allowLogistics: row.SharedEventId.HasValue);
            var admin = actor.Po.PoName == "管理者";
            if (row.OrderId is int orderId)
            {
                if (!admin && row.OrderEntry?.OfficeId != actor.SoId) return;
                canOpen = await db.TOrders.AsNoTracking().AnyAsync(x => x.OrId == orderId && (admin || x.SoId == actor.SoId));
            }
            else if (row.EmployeeId is int employeeId)
            {
                if (!admin) return;
                canOpen = await db.MEmployees.AsNoTracking().AnyAsync(x => x.EmId == employeeId);
            }
        }
        catch (UnauthorizedAccessException) { return; }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("履歴の関連データを確認できませんでした: {0}", error);
            if (row.SharedEventId.HasValue) return;
        }
        if (!owner.IsVisible) return;
        if (row.OrderEntry is { } orderEntry)
        {
            new F_OrderHistoryDetail(orderEntry, owner, () => openOrder(row.OrderId!.Value), canOpen).ShowDialog();
            return;
        }
        if (row.EmployeeEntry is { } employeeEntry) new EmployeeHistoryDetailWindow(row, employeeEntry, owner, canOpen).ShowDialog();
        else if (row.SharedEventId.HasValue) new SharedHistoryDetailWindow(owner, row, await HistoryOriginalDetails.LoadAsync(row, owner)).ShowDialog();
    }

    private static bool IsInside<TElement>(DependencyObject source) where TElement : DependencyObject
    {
        for (DependencyObject? current = source; current != null;
             current = current is FrameworkContentElement content ? content.Parent : VisualTreeHelper.GetParent(current))
            if (current is TElement) return true;
        return false;
    }
}

internal sealed class EmployeeHistoryDetailWindow : Window
{
    public EmployeeHistoryDetailWindow(HistoryEventRow row, EmployeeAssignmentHistory entry, Window? owner, bool canOpen = true)
    {
        Owner = owner;
        Title = "履歴詳細 — 社員操作履歴";
        Width = Math.Min(720, Math.Max(440, SystemParameters.WorkArea.Width * .9));
        MinWidth = Math.Min(440, Width);
        Height = Math.Min(570, Math.Max(360, SystemParameters.WorkArea.Height * .8));
        MinHeight = Math.Min(360, Height);
        WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;

        var frame = new Border { Background = AppTheme.Surface, BorderBrush = AppTheme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), ClipToBounds = true };
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });

        var header = new Border { Background = AppTheme.Primary, Padding = new Thickness(20, 0, 12, 0) };
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock { Text = Title, Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.SemiBold });
        titleStack.Children.Add(new TextBlock { Text = $"{row.TargetNumber}  |  {row.TargetName}", Foreground = Brushes.White, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
        headerGrid.Children.Add(titleStack);
        var closeHeader = new Button { Content = "×", Width = 36, Height = 36, FontSize = 24, Background = Brushes.Transparent, Foreground = Brushes.White, BorderThickness = new Thickness(0), ToolTip = "閉じる" };
        closeHeader.Click += (_, _) => Close();
        Grid.SetColumn(closeHeader, 1); headerGrid.Children.Add(closeHeader); header.Child = headerGrid;
        root.Children.Add(header);

        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = "操作情報", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = AppTheme.Text, Margin = new Thickness(0, 0, 0, 8) });
        body.Children.Add(CreateInfoCard(new[]
        {
            ("操作種別", row.Operation), ("操作日時", row.Timestamp), ("実行担当者", row.ActorName),
            ("営業所", "未記録"), ("対象番号", row.TargetNumber), ("履歴イベントID", entry.Id.ToString(CultureInfo.InvariantCulture))
        }));
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/SalesManagement_SysDev;component/Resources/HistoryPresentation.xaml", UriKind.Relative)
        });
        var tabs = new TabControl { Margin = new Thickness(0,12,0,0), BorderThickness = new(0),
            Background = Brushes.Transparent, ItemContainerStyle = (Style)FindResource("HistoryDetailTab") };
        tabs.Items.Add(new TabItem { Header = "変更内容", Content = CreateChangesCard(entry) });
        tabs.Items.Add(new TabItem { Header = "関連情報", Content = CreateInfoCard(new[] { ("対象社員", $"{row.TargetNumber}　{row.TargetName}") }) });
        body.Children.Add(tabs);
        var scroll = new ScrollViewer { Content = body, Padding = new Thickness(20), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1); root.Children.Add(scroll);

        var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(20, 8, 20, 8) };
        footer.Children.Add(new TextBlock { Text = $"対象番号：{row.TargetNumber}", Foreground = AppTheme.Secondary, VerticalAlignment = VerticalAlignment.Center });
        var close = new Button { Content = "閉じる", MinWidth = 88, Padding = new Thickness(14, 7, 14, 7), IsCancel = true, Background = AppTheme.Surface, BorderBrush = AppTheme.Border };
        DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close);
        if (row.EmployeeId is int employeeId)
        {
            var open = new Button { Content = "対象データの詳細を開く", IsEnabled = canOpen && EmployeeService.CanManage,
                Margin = new Thickness(0,0,8,0), MinWidth = 125 };
            DockPanel.SetDock(open, Dock.Right); footer.Children.Add(open);
            open.Click += async (_, _) =>
            {
                open.IsEnabled = false;
                try
                {
                    var detail = await Task.Run(() => EmployeeService.GetDetail(employeeId));
                    if (IsVisible && detail != null) new EmployeeDetailDialog(detail, canManage: false, this).ShowDialog();
                    else if (IsVisible) F_OrderNotice.Show(this, "社員詳細", "対象の社員を参照できません。", OrderNoticeKind.Warning);
                }
                catch { if (IsVisible) F_OrderNotice.Show(this, "社員詳細", "対象の社員を参照できません。", OrderNoticeKind.Warning); }
                finally { open.IsEnabled = true; }
            };
        }
        var footerBorder = new Border { BorderBrush = AppTheme.Border, BorderThickness = new Thickness(0, 1, 0, 0), Child = footer };
        Grid.SetRow(footerBorder, 2); root.Children.Add(footerBorder);
        frame.Child = root; Content = frame;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
    }

    private static Border CreateInfoCard(IReadOnlyList<(string Label, string Value)> fields)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(126) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var index = 0; index < fields.Count; index++)
        {
            if (index % 2 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = fields[index].Label, Foreground = AppTheme.SecondaryText, Margin = new Thickness(0, 4, 12, 4) };
            var value = new TextBlock { Text = fields[index].Value, Foreground = AppTheme.Text, Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(label, index / 2); Grid.SetRow(value, index / 2);
            Grid.SetColumn(label, index % 2 * 2); Grid.SetColumn(value, index % 2 * 2 + 1);
            grid.Children.Add(label); grid.Children.Add(value);
        }
        return new Border { Background = AppTheme.Canvas, BorderBrush = AppTheme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(14), Child = grid };
    }

    private static Border CreateChangesCard(EmployeeAssignmentHistory entry)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AddCell(grid, "項目", 0, 0, true); AddCell(grid, "変更前", 0, 1, true); AddCell(grid, "変更後", 0, 2, true);
        var row = 1;
        void Compare(string label, string? before, string after)
        {
            if (before == after) return;
            AddCell(grid, label, row, 0); AddCell(grid, before ?? "未記録", row, 1);
            AddCell(grid, string.IsNullOrWhiteSpace(after) ? "未記録" : after, row++, 2, highlight: before != null);
        }
        Compare("営業所", entry.BeforeOfficeName, entry.AfterOfficeName);
        Compare("役割", entry.BeforeRoleName, entry.AfterRoleName);
        var note = new TextBlock
        {
            Text = entry.Operation == "社員登録" ? "登録時点の所属・役割を記録しています。変更前の値は未記録です。" : "記録済みの所属・役割変更を表示しています。",
            Foreground = AppTheme.Secondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0)
        };
        var panel = new StackPanel(); panel.Children.Add(grid); panel.Children.Add(note);
        return new Border { Background = AppTheme.Surface, BorderBrush = AppTheme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12), Child = panel };
    }

    private static void AddCell(Grid grid, string text, int row, int column, bool header = false, bool highlight = false)
    {
        while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var block = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 7, 8, 7),
            Foreground = header ? AppTheme.Primary : AppTheme.Text, FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal
        };
        if (header || highlight) block.Background = AppTheme.PaleBlue;
        Grid.SetRow(block, row); Grid.SetColumn(block, column); grid.Children.Add(block);
    }
}
