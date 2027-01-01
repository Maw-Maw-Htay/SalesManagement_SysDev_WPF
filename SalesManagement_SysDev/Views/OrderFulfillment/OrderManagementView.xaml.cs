using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SalesManagement_SysDev;

public partial class OrderManagementView : UserControl
{
    private void BusinessHistory_Click(object sender, RoutedEventArgs e) => BusinessHistoryWindow.OpenFor(this, "注文管理");

    private readonly HashSet<DatePicker> invalidDateInputs = [];
    private bool updatingQuickRanges;
    private bool handlingOrder;
    private string? selectedOrderQuickRange;
    private string? selectedDeliveryQuickRange;
    private ChumonManagementViewModel ViewModel => (ChumonManagementViewModel)DataContext;

    public OrderManagementView() : this(new ChumonManagementViewModel()) { }

    internal OrderManagementView(ChumonManagementViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        SelectionToolbar.ObserveSelection(model, () => model.SelectedCount > 0 && model.SelectedForHiding.Count == model.SelectedCount, eligibleConfirm: () => model.SelectedRows.Any(row => row.IsEligible), canConfirm: () => model.CanConfirm, grid: OrdersGrid, context: model);
        _ = GridSelection;
        model.PropertyChanged += ViewModel_PropertyChanged;
        UpdateTabVisuals(model.ActiveTab);
        UpdateSortHeaders();
        UpdateQuickRangeButtons(isDelivery: false);
        UpdateQuickRangeButtons(isDelivery: true);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChumonManagementViewModel.SortDirection)) UpdateSortHeaders();
        if (e.PropertyName == nameof(ChumonManagementViewModel.SelectedCount)) UpdateGridSelection();
        if (e.PropertyName == nameof(ChumonManagementViewModel.PageNumber)) EndSelectionDrag();
    }

    private void UpdateSortHeaders()
    {
        foreach (var column in OrdersGrid.Columns)
            column.SortDirection = column.SortMemberPath == ViewModel.SortColumn ? ViewModel.SortDirection : null;
    }

    private void OrdersGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        var direction = e.Column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;
        ViewModel.SortBy(e.Column.SortMemberPath, direction);
    }

    private void All_Click(object sender, RoutedEventArgs e) => SelectTab(0);
    private void Pending_Click(object sender, RoutedEventArgs e) => SelectTab(1);
    private void Confirmed_Click(object sender, RoutedEventArgs e) => SelectTab(2);
    private void SelectTab(int tab)
    {
        ViewModel.SelectTab(tab);
        UpdateTabVisuals(tab);
    }
    private void UpdateTabVisuals(int active)
    {
        var tabs = new[] { AllTab, PendingTab, ConfirmedTab };
        for (var i = 0; i < tabs.Length; i++)
            tabs[i].IsChecked = i == active;
    }

    private void OrderView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        AdvancedFields.Columns = e.NewSize.Width < 690 ? 2 : 4;
        // Reserve space for the list and its actions when the window is short.
        AdvancedFieldsScroll.MaxHeight = Math.Clamp(e.NewSize.Height - 436, 54, 214);
        ListHelp.Visibility = e.NewSize.Height < 470 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ClearQuickSearch_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.QuickSearchText = "";
        QuickSearch.Focus();
    }

    private void ToggleFilters_Click(object sender, RoutedEventArgs e) => ViewModel.IsFiltersExpanded = !ViewModel.IsFiltersExpanded;
    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        foreach (var picker in invalidDateInputs.ToArray()) ViewModel.SearchUi.SetInvalidDate(picker, false);
        invalidDateInputs.Clear();
        UpdateDateInputError();
        ViewModel.ClearConditions();
    }

    private void FilterDateValidationError(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        if (sender is DatePicker picker)
        {
            invalidDateInputs.Add(picker);
            ViewModel.SearchUi.SetInvalidDate(picker, true);
        }
        UpdateDateInputError();
    }

    private void FilterDateChanged(object sender, SelectionChangedEventArgs e)
    {
        ClearDateInputError(sender);
        if (updatingQuickRanges) return;
        var isDelivery = sender is DatePicker picker
            && (ReferenceEquals(picker, DeliveryDateFrom) || ReferenceEquals(picker, DeliveryDateTo));
        SetSelectedQuickRange(isDelivery, null);
        UpdateQuickRangeButtons(isDelivery);
    }
    private void FilterDateEditing(object sender, TextCompositionEventArgs e) => ClearDateInputError(sender);

    private void FilterDateLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not DatePicker picker) return;
        if (string.IsNullOrWhiteSpace(picker.Text) || DateTime.TryParse(picker.Text, out _)) ClearDateInputError(picker);
        var isDelivery = ReferenceEquals(picker, DeliveryDateFrom) || ReferenceEquals(picker, DeliveryDateTo);
        SetSelectedQuickRange(isDelivery, null);
        UpdateQuickRangeButtons(isDelivery);
    }

    private void OrderQuickDate_Click(object sender, RoutedEventArgs e) => ApplyQuickDateRange(false, sender, e);
    private void DeliveryQuickDate_Click(object sender, RoutedEventArgs e) => ApplyQuickDateRange(true, sender, e);

    private void ApplyQuickDateRange(bool isDelivery, object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string preset } || preset is not ("Today" or "SevenDays" or "Month" or "All")) return;
        var from = isDelivery ? DeliveryDateFrom : OrderDateFrom;
        var to = isDelivery ? DeliveryDateTo : OrderDateTo;
        var today = DateTime.Today;
        DateTime? first = preset switch
        {
            "Today" => today,
            "SevenDays" => today.AddDays(-6),
            "Month" => new DateTime(today.Year, today.Month, 1),
            _ => null
        };
        updatingQuickRanges = true;
        try
        {
            from.SetCurrentValue(DatePicker.SelectedDateProperty, first);
            to.SetCurrentValue(DatePicker.SelectedDateProperty, preset == "All" ? null : today);
            from.GetBindingExpression(DatePicker.SelectedDateProperty)?.UpdateSource();
            to.GetBindingExpression(DatePicker.SelectedDateProperty)?.UpdateSource();
            ClearDateInputError(from);
            ClearDateInputError(to);
        }
        finally { updatingQuickRanges = false; }
        SetSelectedQuickRange(isDelivery, preset);
        UpdateQuickRangeButtons(isDelivery);
        e.Handled = true;
    }

    private void SetSelectedQuickRange(bool isDelivery, string? preset)
    {
        if (isDelivery) selectedDeliveryQuickRange = preset;
        else selectedOrderQuickRange = preset;
    }

    private void UpdateQuickRangeButtons(bool isDelivery)
    {
        var from = isDelivery ? DeliveryDateFrom : OrderDateFrom;
        var to = isDelivery ? DeliveryDateTo : OrderDateTo;
        var panel = isDelivery ? DeliveryQuickRanges : OrderQuickRanges;
        var first = from.SelectedDate?.Date;
        var last = to.SelectedDate?.Date;
        var today = DateTime.Today;
        var selectedPreset = isDelivery ? selectedDeliveryQuickRange : selectedOrderQuickRange;
        var range = invalidDateInputs.Contains(from) || invalidDateInputs.Contains(to) ? ""
            : IdentifyQuickRangePreset(first, last, today, selectedPreset);
        foreach (var button in panel.Children.OfType<ToggleButton>())
            button.IsChecked = Equals(button.Tag, range);
    }

    internal static string IdentifyQuickRangePreset(DateTime? first, DateTime? last, DateTime today, string? selectedPreset)
    {
        bool Matches(string preset)
        {
            DateTime? expectedFirst = preset switch
            {
                "Today" => today,
                "SevenDays" => today.AddDays(-6),
                "Month" => new DateTime(today.Year, today.Month, 1),
                _ => null
            };
            var expectedLast = preset == "All" ? (DateTime?)null : today.Date;
            return first?.Date == expectedFirst?.Date && last?.Date == expectedLast?.Date;
        }

        if (selectedPreset is "Today" or "SevenDays" or "Month" or "All" && Matches(selectedPreset))
            return selectedPreset;
        if (first == null && last == null) return "All";
        if (first?.Date == today.Date && last?.Date == today.Date) return "Today";
        if (first?.Date == today.AddDays(-6).Date && last?.Date == today.Date) return "SevenDays";
        if (first?.Date == new DateTime(today.Year, today.Month, 1) && last?.Date == today.Date) return "Month";
        return "";
    }

    private void ClearDateInputError(object sender)
    {
        if (sender is DatePicker picker && invalidDateInputs.Remove(picker))
        {
            ViewModel.SearchUi.SetInvalidDate(picker, false);
            UpdateDateInputError();
        }
    }

    private void UpdateDateInputError()
    {
        var labels = invalidDateInputs.Select(System.Windows.Automation.AutomationProperties.GetName);
        DateInputError.Text = invalidDateInputs.Count == 0 ? "" : $"{string.Join("、", labels)}：日付を正しく入力してください。";
        DateInputError.Visibility = invalidDateInputs.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsBusy) await ViewModel.LoadAsync();
    }
    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.CanSelectAll) ViewModel.ToggleSelectVisible(ViewModel.PageSelectionState != true);
    }

    private async void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (handlingOrder || !ViewModel.CanConfirm) return;
        var selected = ViewModel.SelectedRows;
        if (!SelectionToolbar.ValidateConfirm("注文", selected.Count, selected.Count(row => row.IsEligible))) return;
        await ConfirmOrdersAsync(selected);
    }

    private async Task ConfirmOrdersAsync(IReadOnlyCollection<OrderManagementRow> rows)
    {
        if (handlingOrder || ViewModel.IsBusy || !AppSession.CanManageOrders) return;
        handlingOrder = true;
        ManagementRoot.IsEnabled = false;
        try
        {
            await ChumonConfirmation.ShowAsync(Window.GetWindow(this), ViewModel, rows);
        }
        finally
        {
            ManagementRoot.IsEnabled = true;
            handlingOrder = false;
        }
    }

    private async void Hide_Click(object sender, RoutedEventArgs e)
    {
        if (handlingOrder || !ViewModel.CanHide) return;
        var selected = ViewModel.SelectedForHiding;
        if (!SelectionToolbar.ValidateHide("注文", ViewModel.SelectedCount, selected.Count)) return;
        handlingOrder = true;
        try
        {
            var attempted = ManagementVisibilityFlow.Show(Window.GetWindow(this), "注文", selected.ToDictionary(row => row.OrderId, row => row.OrderNumber), async (id, actor, reason) =>
            {
                var result = await Task.Run(() => BusinessService.HideChumon(id, actor, reason, out var message)
                    ? new VisibilityChangeResult(id, true, "注文を非表示にしました。") : new VisibilityChangeResult(id, false, message));
                return result;
            }, "注文を非表示にします。出庫・入荷・在庫数量や確定状態を変更しません。履歴管理の「非表示データ」から確認できます。復元操作はありません。", 500);
            if (attempted) await ViewModel.LoadAsync();
        }
        finally { handlingOrder = false; }
    }

    private void RowActions_Click(object sender, RoutedEventArgs e)
    {
        OpenRowMenu(sender);
        e.Handled = true;
    }

    private void RowActions_Opening(object sender, ContextMenuEventArgs e)
    {
        OpenRowMenu(sender);
        e.Handled = true;
    }

    private void OpenRowMenu(object sender)
    {
        if (handlingOrder || ViewModel.IsBusy
            || sender is not Button { DataContext: OrderManagementRow row, ContextMenu: { } menu, IsLoaded: true } button
            || !ViewModel.Rows.Contains(row)) return;

        menu.DataContext = row;
        menu.PlacementTarget = button;
        if (Window.GetWindow(this)?.Content is FrameworkElement client)
            OrderRowMenuPlacement.Configure(menu, button, client);
        menu.IsOpen = true;
    }

    private async void RowDetailsAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: OrderManagementRow row }) await OpenDetailsAsync(row);
    }

    private async void RowConfirmAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: OrderManagementRow { IsEligible: true } row } && ViewModel.ActiveTab != 2)
            await ConfirmOrdersAsync([row]);
    }

    private async void RowHideAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: OrderManagementRow row } || !row.CanHide
            || !AppSession.CanManageOrders || ViewModel.IsBusy || handlingOrder) return;
        var owner = Window.GetWindow(this);
        var dialog = new OrderHideConfirmationDialog([row], owner);
        if (dialog.ShowDialog() != true) return;
        var result = await ViewModel.HideSingleAsync(row, dialog.Reason);
        var kind = result.Failure == 0 ? OrderNoticeKind.Success : result.Success > 0 ? OrderNoticeKind.Warning : OrderNoticeKind.Error;
        F_OrderNotice.Show(owner, result.Failure == 0 ? "注文を非表示にしました" : "注文非表示の結果", result.Result, kind);
    }

    private async Task OpenDetailsAsync(OrderManagementRow row)
    {
        if (handlingOrder || ViewModel.IsBusy) return;
        handlingOrder = true;
        try
        {
            var details = await ViewModel.GetDetailsAsync(row.OrderId);
            var owner = Window.GetWindow(this);
            if (details == null)
            {
                F_OrderNotice.Show(owner, "注文詳細", "注文詳細を表示できませんでした。再読込して注文の状態を確認してください。", OrderNoticeKind.Warning);
                return;
            }

            new OrderDetailDialog(details, ViewModel, row, owner).ShowDialog();
        }
        finally { handlingOrder = false; }
    }

    private static T? FindAncestor<T>(DependencyObject child) where T : DependencyObject
    {
        while (child != null)
        {
            if (child is T found) return found;
            child = child is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(child)
                : LogicalTreeHelper.GetParent(child);
        }
        return null;
    }
}

internal sealed class OrderHideConfirmationDialog : Window
{
    private readonly TextBox reasonBox = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(10), Background = AppTheme.Surface, BorderBrush = AppTheme.InputBorder, Margin = new Thickness(0, 6, 0, 14) };
    public string Reason => reasonBox.Text;

    public OrderHideConfirmationDialog(IReadOnlyCollection<OrderManagementRow> targets, Window? owner)
    {
        Owner = owner; Title = "注文を非表示にする"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = System.Windows.Media.Brushes.Transparent; ShowInTaskbar = false;
        WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        var ownerWidth = owner?.ActualWidth > 0 ? owner.ActualWidth : SystemParameters.WorkArea.Width;
        var ownerHeight = owner?.ActualHeight > 0 ? owner.ActualHeight : SystemParameters.WorkArea.Height;
        MaxWidth = Math.Max(360, ownerWidth * .9); MaxHeight = Math.Max(360, ownerHeight * .85);
        Width = Math.Min(540, MaxWidth); MinWidth = Math.Min(380, MaxWidth); SizeToContent = SizeToContent.Height;
        var frame = new Border { Background = AppTheme.Surface, BorderBrush = AppTheme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), ClipToBounds = true };
        var root = new Grid(); root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) }); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = new Border { Background = AppTheme.Primary, Padding = new Thickness(20, 0, 12, 0) };
        var titleGrid = new Grid(); titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleGrid.Children.Add(new TextBlock { Text = "注文を非表示にする", Foreground = System.Windows.Media.Brushes.White, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var close = new Button { Content = "×", Width = 34, Height = 34, FontSize = 21, Background = System.Windows.Media.Brushes.Transparent, Foreground = System.Windows.Media.Brushes.White, BorderThickness = new Thickness(0), IsCancel = true };
        Grid.SetColumn(close, 1); titleGrid.Children.Add(close); heading.Child = titleGrid; root.Children.Add(heading);
        var body = new StackPanel { Margin = new Thickness(22, 18, 22, 14) };
        body.Children.Add(new TextBlock { Text = targets.Count == 1 ? $"注文 CH-{targets.First().OrderId:000000} を非表示にしますか？" : $"選択した {targets.Count:N0} 件の注文を非表示にしますか？", FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        var rowsText = string.Join(Environment.NewLine, targets.Take(8).Select(x => $"注文番号：{x.OrderNumber}　　顧客名：{x.Customer}"));
        if (targets.Count > 8) rowsText += $"\nほか {targets.Count - 8:N0} 件";
        body.Children.Add(new TextBlock { Text = rowsText, TextWrapping = TextWrapping.Wrap, Background = AppTheme.Canvas, Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 12) });
        body.Children.Add(new TextBlock { Text = "非表示理由（任意）", FontWeight = FontWeights.Medium });
        var input = new Grid();
        var placeholder = new TextBlock { Text = "理由を入力（省略できます）", Foreground = AppTheme.SecondaryText, Margin = new Thickness(11, 13, 8, 0), IsHitTestVisible = false };
        reasonBox.TextChanged += (_, _) => placeholder.Visibility = string.IsNullOrEmpty(reasonBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        input.Children.Add(reasonBox); input.Children.Add(placeholder); body.Children.Add(input);
        body.Children.Add(new TextBlock { Text = "注文データは削除されません。管理状態のみ変更されます。", Foreground = AppTheme.SecondaryText, TextWrapping = TextWrapping.Wrap });
        var bodyScroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(bodyScroll, 1); root.Children.Add(bodyScroll);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 10, 20, 14) };
        footer.Children.Add(new Button { Content = "キャンセル", IsCancel = true, Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 8, 0), Background = AppTheme.Surface, BorderBrush = AppTheme.Border });
        var confirm = new Button { Content = "非表示にする", IsDefault = true, Padding = new Thickness(16, 8, 16, 8), Background = AppTheme.Surface, Foreground = AppTheme.Danger, BorderBrush = AppTheme.Danger };
        confirm.Click += (_, _) => DialogResult = true; footer.Children.Add(confirm);
        var footerBorder = new Border { BorderBrush = AppTheme.Border, BorderThickness = new Thickness(0, 1, 0, 0), Child = footer };
        Grid.SetRow(footerBorder, 2); root.Children.Add(footerBorder);
        frame.Child = root; Content = frame;
        MaxHeight = Math.Min(MaxHeight, Math.Max(340, ownerHeight * .85));
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; } };
    }
}
