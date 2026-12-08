using System.Globalization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

public partial class HistoryManagementView : UserControl, System.ComponentModel.INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private ManagementSearchState? searchUi;
    public ObservableCollection<SearchFilterChip> ActiveHistoryFilterChips => SearchUi.Chips;
    public bool IsFiltersExpanded => AdvancedFilters.Visibility == Visibility.Visible;
    public ManagementSearchState SearchUi => searchUi ??= new(
        () => SearchBox.Text, ClearFiltersCore, EditSearch,
        SearchCondition.Text("実行担当者", () => ActorFilter.Text, ActorFilter.Clear),
        SearchCondition.Dates("操作期間", () => FromDate.SelectedDate, () => ToDate.SelectedDate,
            () => { FromDate.SelectedDate = ToDate.SelectedDate = null; }));

    private void EditSearch(Action edit)
    {
        updatingFilters = true;
        try
        {
            edit();
            SyncPeriodSelection();
        }
        finally { updatingFilters = false; }
        UpdateSearchPlaceholder();
        ScheduleReload(resetPage: true, immediate: true);
    }
    private readonly int? employeeScope;
    private readonly bool canReadAudit;
    private readonly Action<int> openOrder;
    private readonly Action? onHistoryViewed;
    private readonly string defaultModule;
    private readonly DispatcherTimer searchTimer;
    private CancellationTokenSource? loadCancellation;
    private CancellationTokenSource? hiddenTotalCancellation;
    private int pageIndex;
    private bool newestFirst = true;
    private bool openingDetail;
    private bool initializing = true;
    private bool updatingFilters;
    private DatePicker? invalidDate;
    private const string EmployeeHistoryPrompt = "社員番号・社員名・変更内容で検索...";
    private enum PeriodPreset { All, Today, LastSevenDays, ThisMonth, Custom }

    public HistoryManagementView(Action<int> openOrder, Action? onHistoryViewed = null,
        bool startInEmployeeHistory = false, int? employeeId = null)
    {
        this.openOrder = openOrder;
        this.onHistoryViewed = onHistoryViewed;
        InitializeComponent();

        var useEmployeeHistory = startInEmployeeHistory && AppSession.IsAdmin;
        employeeScope = useEmployeeHistory ? employeeId : null;
        defaultModule = useEmployeeHistory ? HistoryManagementService.EmployeesModule : "すべて";
        var modules = HistoryManagementService.GetModules(AppSession.Role);
        canReadAudit = modules.Count > 0;
        if (!canReadAudit)
            AuditSearch.Visibility = AuditResults.Visibility = AuditPagination.Visibility = Visibility.Collapsed;
        HiddenDataTab.Visibility = AppSession.IsAdmin || AppSession.IsSales ? Visibility.Visible : Visibility.Collapsed;
        if (employeeScope.HasValue)
            modules = [new(HistoryManagementService.EmployeesModule, "社員", true)];
        ModuleFilter.ItemsSource = modules.Select(x => x.Key.Length == 0 ? "すべて" : x.Key).ToArray();
        ModuleFilter.SelectedItem = defaultModule;
        PageSizePicker.ItemsSource = new[] { 10, 20, 50, 100 };
        PageSizePicker.SelectedItem = 20;
        WorkspaceTabs.SelectedIndex = 0;
        if (useEmployeeHistory && employeeId is { } id)
            SearchBox.Text = $"E-{id:0000}";
        SetOperationOptions();
        OperationFilter.SelectedIndex = 0;
        PeriodFilter.SelectedIndex = (int)PeriodPreset.All;
        initializing = false;

        searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        searchTimer.Tick += async (_, _) =>
        {
            searchTimer.Stop();
            await ReloadAsync();
        };
        Loaded += View_Loaded;
        Unloaded += View_Unloaded;
        DataContext = this;
        UpdateSearchPlaceholder();
        UpdateClearFiltersButton();
    }

    private void View_Loaded(object sender, RoutedEventArgs e)
    {
        ActivateWorkspace();
        if (HiddenDataTab.Visibility == Visibility.Visible && WorkspaceTabs.SelectedItem == OperationHistoryTab)
            _ = LoadHiddenTabCountAsync();
    }

    private void View_Unloaded(object sender, RoutedEventArgs e)
    {
        searchTimer.Stop();
        loadCancellation?.Cancel();
        hiddenTotalCancellation?.Cancel();
    }

    private void WorkspaceTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initializing && IsLoaded && ReferenceEquals(e.Source, WorkspaceTabs)) ActivateWorkspace();
    }

    private void ActivateWorkspace()
    {
        searchTimer.Stop();
        loadCancellation?.Cancel();
        if (WorkspaceTabs.SelectedItem == HiddenDataTab && HiddenDataTab.Visibility == Visibility.Visible)
        {
            hiddenTotalCancellation?.Cancel();
            if (HiddenDataTab.Content == null)
            {
                var model = new HiddenDataViewModel();
                model.ResultsLoaded += total => SetTabCount(HiddenTabBadge, HiddenTabCount, total);
                HiddenDataTab.Content = new HiddenDataView(model);
            }
        }
        else if (WorkspaceTabs.SelectedItem == OperationHistoryTab && canReadAudit)
            _ = ReloadAsync();
    }

    private async Task LoadHiddenTabCountAsync()
    {
        hiddenTotalCancellation?.Cancel();
        using var request = new CancellationTokenSource();
        hiddenTotalCancellation = request;
        try
        {
            var total = await HiddenDataService.ReadTotalAsync(request.Token);
            if (!request.IsCancellationRequested) SetTabCount(HiddenTabBadge, HiddenTabCount, total);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                SetTabCount(HiddenTabBadge, HiddenTabCount, null);
            }
        }
        finally
        {
            if (ReferenceEquals(hiddenTotalCancellation, request)) hiddenTotalCancellation = null;
        }
    }

    private static void SetTabCount(Border badge, TextBlock label, int? total)
    {
        label.Text = total?.ToString("N0", CultureInfo.CurrentCulture) ?? "";
        badge.Visibility = total.HasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateSearchPlaceholder();
        if (!initializing && !updatingFilters) ScheduleReload(resetPage: true);
    }

    private void ActorFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!initializing && !updatingFilters) ScheduleReload(resetPage: true);
    }

    private void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || updatingFilters) return;
        if (ReferenceEquals(sender, ModuleFilter)) UpdateSearchPlaceholder();
        ScheduleReload(resetPage: true, immediate: true);
    }

    private void DateFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, invalidDate)) invalidDate = null;
        if (initializing || updatingFilters) return;
        SyncPeriodSelection();
        ScheduleReload(resetPage: true, immediate: true);
    }

    private void DateFilter_Invalid(object? sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        invalidDate = sender as DatePicker;
        SyncPeriodSelection();
        UpdateClearFiltersButton();
        searchTimer.Stop(); loadCancellation?.Cancel();
        ShowError("日付を確認してください（例：2026/11/16）。");
    }

    private void SetOperationOptions()
    {
        OperationFilter.ItemsSource = InventoryService.CanView
            ? new[] { "すべて", "登録", "更新", "確定", "非表示", "復元", "在庫更新", "その他" }
            : new[] { "すべて", "登録", "更新", "確定", "非表示", "復元", "その他" };
    }

    private void ToggleFilters_Click(object sender, RoutedEventArgs e)
        => SetFiltersExpanded(!IsFiltersExpanded);

    private void SetFiltersExpanded(bool expanded)
    {
        AdvancedFilters.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        PropertyChanged?.Invoke(this, new(nameof(IsFiltersExpanded)));
    }

    private void PeriodFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing || updatingFilters || PeriodFilter.SelectedIndex < 0) return;
        var preset = (PeriodPreset)PeriodFilter.SelectedIndex;
        if (preset == PeriodPreset.Custom)
        {
            SetFiltersExpanded(true);
            return;
        }
        var (from, to) = GetPeriod(preset, TodayInJapan);
        EditSearch(() =>
        {
            invalidDate = null;
            FromDate.SelectedDate = from;
            ToDate.SelectedDate = to;
            if (!from.HasValue) FromDate.Text = "";
            if (!to.HasValue) ToDate.Text = "";
        });
    }

    private void SyncPeriodSelection()
    {
        var dates = (FromDate.SelectedDate, ToDate.SelectedDate);
        var today = TodayInJapan;
        var selected = (PeriodPreset)PeriodFilter.SelectedIndex;
        if (invalidDate == null && selected is >= PeriodPreset.All and < PeriodPreset.Custom && dates == GetPeriod(selected, today))
            return;
        var preset = invalidDate != null ? PeriodPreset.Custom
            : dates == GetPeriod(PeriodPreset.All, today) ? PeriodPreset.All
            : dates == GetPeriod(PeriodPreset.Today, today) ? PeriodPreset.Today
            : dates == GetPeriod(PeriodPreset.LastSevenDays, today) ? PeriodPreset.LastSevenDays
            : dates == GetPeriod(PeriodPreset.ThisMonth, today) ? PeriodPreset.ThisMonth
            : PeriodPreset.Custom;
        var wasUpdatingFilters = updatingFilters;
        updatingFilters = true;
        try { PeriodFilter.SelectedIndex = (int)preset; }
        finally { updatingFilters = wasUpdatingFilters; }
    }

    private static DateTime TodayInJapan => DateTimeOffset.UtcNow.ToOffset(OrderHistoryService.JapanOffset).Date;

    private static (DateTime? From, DateTime? To) GetPeriod(PeriodPreset preset, DateTime today) => preset switch
    {
        PeriodPreset.Today => (today, today),
        PeriodPreset.LastSevenDays => (today.AddDays(-6), today),
        PeriodPreset.ThisMonth => (new DateTime(today.Year, today.Month, 1), today),
        _ => (null, null)
    };

    private void ClearFilters_Click(object sender, RoutedEventArgs e) => SearchUi.ClearCommand.Execute(null);

    private void ClearFiltersCore()
    {
        ModuleFilter.SelectedItem = defaultModule;
        OperationFilter.SelectedIndex = 0;
        FromDate.SelectedDate = null;
        ToDate.SelectedDate = null;
        FromDate.Text = ToDate.Text = "";
        invalidDate = null;
        ActorFilter.Clear();
        SearchBox.Clear();
        UpdateSearchPlaceholder();
    }

    private void UpdateClearFiltersButton()
    {
        RefreshHistoryFilterChips();
        var hasQuickFilters = !Equals(ModuleFilter.SelectedItem, defaultModule) || OperationFilter.SelectedIndex > 0;
        ClearFiltersButton.Visibility = hasQuickFilters || SearchUi.HasConditions || invalidDate != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshHistoryFilterChips()
    {
        SearchUi.Refresh();
        AdvancedCaption.Text = SearchUi.Caption;
    }


    private void Reload_Click(object sender, RoutedEventArgs e) => _ = ReloadAsync();

    private void HistoryGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        newestFirst = !newestFirst;
        e.Column.SortDirection = newestFirst ? ListSortDirection.Descending : ListSortDirection.Ascending;
        ScheduleReload(resetPage: true, immediate: true);
    }

    private void FirstPage_Click(object sender, RoutedEventArgs e) => GoToPage(0);
    private void PreviousPage_Click(object sender, RoutedEventArgs e) => GoToPage(pageIndex - 1);
    private void NextPage_Click(object sender, RoutedEventArgs e) => GoToPage(pageIndex + 1);

    private void GoToPage(int target)
    {
        if (target < 0 || pageIndex == target) return;
        pageIndex = target;
        _ = ReloadAsync();
    }

    private void PageSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!initializing) ScheduleReload(resetPage: true, immediate: true);
    }

    private string SelectedModule => ModuleFilter.SelectedItem is string value && value != "すべて" ? value : "";

    private void SetPageButtons(int index, int pages)
    {
        PageButtons.Children.Clear();
        if (pages == 0) return;
        var start = Math.Max(0, Math.Min(index - 2, pages - 5));
        var end = Math.Min(start + 5, pages);
        if (start > 0) AddPage(0);
        if (start > 1) AddEllipsis();
        for (var i = start; i < end; i++) AddPage(i);
        if (end < pages - 1) AddEllipsis();
        if (end < pages) AddPage(pages - 1);

        void AddPage(int target)
        {
            var button = new Button
            {
                Content = target + 1,
                Style = (Style)FindResource("HistoryPageButton"),
                Tag = target == index ? "CurrentPage" : null,
                IsTabStop = target != index
            };
            AutomationProperties.SetName(button, $"{target + 1}ページ{(target == index ? "（表示中）" : "")}");
            button.Click += (_, _) => GoToPage(target);
            PageButtons.Children.Add(button);
        }

        void AddEllipsis() => PageButtons.Children.Add(new TextBlock
        {
            Text = "…", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 6, 0)
        });
    }

    private void ScheduleReload(bool resetPage, bool immediate = false)
    {
        if (resetPage) pageIndex = 0;
        loadCancellation?.Cancel();
        searchTimer.Stop();
        PreviousPageButton.IsEnabled = NextPageButton.IsEnabled = false;
        PageButtons.Children.Clear();
        if (invalidDate != null && DateTime.TryParse(invalidDate.Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out _)) invalidDate = null;
        UpdateClearFiltersButton();
        if (invalidDate != null) { ShowError("操作日時を正しい日付で入力するか、条件をクリアしてください。"); return; }
        if (!IsLoaded) return;
        if (immediate) _ = ReloadAsync();
        else searchTimer.Start();
    }

    private async Task ReloadAsync()
    {
        if (!IsLoaded || !canReadAudit || WorkspaceTabs.SelectedItem != OperationHistoryTab) return;
        searchTimer.Stop();
        loadCancellation?.Cancel();
        if (invalidDate != null)
        {
            ShowError("操作日時を正しい日付で入力するか、条件をクリアしてください。");
            return;
        }
        if (FromDate.SelectedDate.HasValue && ToDate.SelectedDate.HasValue
            && FromDate.SelectedDate.Value.Date > ToDate.SelectedDate.Value.Date)
        {
            ShowError("開始日は終了日以前の日付を指定してください。");
            return;
        }

        using var request = new CancellationTokenSource();
        loadCancellation = request;
        var token = request.Token;
        var selectedOperation = OperationFilter.SelectedItem as string;
        var filter = new HistoryManagementFilter
        {
            Module = SelectedModule,
            OperationGroup = string.IsNullOrWhiteSpace(selectedOperation) || selectedOperation == "すべて" ? "" : selectedOperation,
            From = FromDate.SelectedDate,
            To = ToDate.SelectedDate,
            Actor = ActorFilter.Text,
            Keyword = SearchBox.Text,
            EmployeeId = employeeScope,
            PageIndex = pageIndex,
            PageSize = PageSizePicker.SelectedItem is int size ? size : 20,
            NewestFirst = newestFirst
        };
        RefreshHistoryFilterChips();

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
            EmptyHint.Text = hasSource ? "検索条件を変更してお試しください。" : "";
            EmptyState.Visibility = result.Total == 0 ? Visibility.Visible : Visibility.Collapsed;
            ErrorOverlay.Visibility = Visibility.Collapsed;
            SetTabCount(AuditTabBadge, AuditTabCount, hasSource ? result.Total : null);

            var first = result.Total == 0 ? 0 : result.PageIndex * result.PageSize + 1;
            var last = result.Total == 0 ? 0 : Math.Min(result.Total, result.PageIndex * result.PageSize + result.Rows.Count);
            ResultCount.Text = !hasSource ? "—" : result.Total == 0 ? "0件" : $"{first:N0}～{last:N0}件 / 全{result.Total:N0}件";
            SetPageButtons(result.PageIndex, result.Total == 0 ? 0 : (result.Total - 1) / result.PageSize + 1);
            PreviousPageButton.IsEnabled = result.PageIndex > 0;
            NextPageButton.IsEnabled = (result.PageIndex + 1) * result.PageSize < result.Total;
            if (hasSource) onHistoryViewed?.Invoke();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            System.Diagnostics.Debug.WriteLine(ex);
            ShowError(ex is UnauthorizedAccessException ? ex.Message : "履歴を取得できませんでした。接続状態を確認して再読込してください。");
        }
        finally
        {
            if (ReferenceEquals(loadCancellation, request)) loadCancellation = null;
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
        PageButtons.Children.Clear(); HistoryGrid.ItemsSource = null; ResultCount.Text = "—";
        SetTabCount(AuditTabBadge, AuditTabCount, null);
    }

    private void UpdateSearchPlaceholder()
    {
        var prompt = Equals(ModuleFilter?.SelectedItem, HistoryManagementService.EmployeesModule)
            ? EmployeeHistoryPrompt
            : "管理番号・顧客名・商品名・担当者で検索...";
        if (SearchBox == null) return;
        SearchBox.Placeholder = prompt;
        AutomationProperties.SetName(SearchBox, prompt);
    }

    private void OpenDetails_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is HistoryEventRow row) ShowDetails(row);
        e.Handled = true;
    }

    private void HistoryGrid_PreviewMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source
            || IsInside<ButtonBase>(source)
            || ItemsControl.ContainerFromElement(HistoryGrid, source) is not DataGridRow { Item: HistoryEventRow row }) return;
        e.Handled = true;
        ShowDetails(row);
    }

    private void HistoryGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TimelineButton != null)
            TimelineButton.IsEnabled = HistoryGrid.SelectedItem is HistoryEventRow { OrderEntry: not null } or HistoryEventRow { EmployeeEntry: not null };
    }

    private void Timeline_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryGrid.SelectedItem is HistoryEventRow row && Window.GetWindow(this) is { } owner)
            new HistoryTimelineWindow(owner, row, ShowDetails).ShowDialog();
    }

    private void ShowDetails(HistoryEventRow row) => ShowDetails(row, Window.GetWindow(this) ?? Application.Current.MainWindow);

    private async void ShowDetails(HistoryEventRow row, Window? owner)
    {
        if (owner == null || openingDetail) return;
        openingDetail = true;
        try
        {
            using var db = new SalesManagementContext();
            var canOpenTarget = await HistoryManagementService.CanOpenDetailTargetAsync(db, row);
            if (!IsLoaded || !owner.IsVisible || WorkspaceTabs.SelectedItem != OperationHistoryTab) return;
            if (row.OrderEntry is { } orderEntry)
            {
                Action? open = canOpenTarget ? () => openOrder(orderEntry.OrderId) : null;
                new F_OrderHistoryDetail(orderEntry, owner, open).ShowDialog();
            }
            else
                new OperationHistoryDetailWindow(owner, row, canOpenTarget).ShowDialog();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (IsLoaded && owner.IsVisible)
                F_OrderNotice.Show(owner, "操作履歴詳細", ex is UnauthorizedAccessException ? ex.Message : "操作履歴の詳細を取得できませんでした。", OrderNoticeKind.Error);
        }
        finally { openingDetail = false; }
    }

    private static bool IsInside<TElement>(DependencyObject source) where TElement : DependencyObject
    {
        for (DependencyObject? current = source; current != null;
             current = current is FrameworkContentElement content ? content.Parent : VisualTreeHelper.GetParent(current))
            if (current is TElement) return true;
        return false;
    }
}
