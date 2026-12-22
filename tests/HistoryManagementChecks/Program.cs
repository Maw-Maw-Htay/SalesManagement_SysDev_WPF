using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.IO;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using SalesManagement_SysDev;

internal static class Program
{
    private static int checks;

    [STAThread]
    private static int Main(string[] args)
    {
        var app = new App();
        try
        {
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            CheckSalesScopeAndHistoryView();
            CheckAdminScopeAndNavigation();
            CheckExistingOrderHistoryBaseline();
            CheckRecordedProductComparison();
            CheckManagementLayouts();
            CheckTimelineDialog();
            if (args.Contains("--read-only-localdb"))
            {
                Task.Run(CheckLocalDbAsync).GetAwaiter().GetResult();
                CheckRenderedAuditView();
            }
            AppSession.Employee = null;
            app.Shutdown();
            Console.WriteLine($"PASS: {checks} history checks. " + (args.Contains("--read-only-localdb") ? "LocalDB was queried read-only." : "No database connection was opened."));
            return 0;
        }
        catch (Exception ex)
        {
            AppSession.Employee = null;
            foreach (Window window in app.Windows.Cast<Window>().ToArray()) window.Close();
            app.Shutdown();
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static void CheckSalesScopeAndHistoryView()
    {
        HistoryNotificationService.MarkAllRead();
        AppSession.Employee = Employee("営業");
        var view = new HistoryManagementView(_ => { });
        var modules = (ComboBox)view.FindName("ModuleFilter")!;
        var operations = (ComboBox)view.FindName("OperationFilter")!;
        var grid = (DataGrid)view.FindName("HistoryGrid")!;
        var hiddenPanel = (HiddenDataPanel)view.FindName("HiddenPanel")!;
        var hiddenGrid = (DataGrid)hiddenPanel.FindName("HiddenGrid")!;
        Check(((FrameworkElement)view.FindName("OperationTab")!).Visibility == Visibility.Visible
            && ((FrameworkElement)view.FindName("OperationList")!).Visibility == Visibility.Visible
            && Equals(modules.SelectedItem, "すべて"),
            "sales starts on the authorized operation tab with all permitted categories selected");
        Check(view.FindName("HiddenTab") is Button && hiddenGrid.Columns.Count == 9
            && hiddenGrid.Columns[0] is DataGridTemplateColumn
            && !((Button)hiddenPanel.FindName("RestoreButton")!).IsEnabled,
            "history management contains the selectable hidden-data tab with restore disabled until selection");
        Check(new HiddenSelectionRow(new HiddenHistoryRow("注文管理", 1, "CH-000001", "対象", "理由", null), false)
            is { CanSelect: false, IsSelected: false },
            "modules without an existing restore path remain visible but cannot be selected");
        var selectable = new HiddenSelectionRow(new HiddenHistoryRow("受注管理", 2, "ORD-000002", "対象", "理由", null,
            7, "記録された担当者", "記録された営業所"), true);
        var viewOnly = new HiddenSelectionRow(new HiddenHistoryRow("注文管理", 1, "CH-000001", "対象", "理由", null), false);
        hiddenGrid.ItemsSource = new[] { selectable, viewOnly };
        hiddenGrid.SelectedItems.Add(selectable);
        hiddenGrid.SelectedItems.Add(viewOnly);
        Check(selectable.IsSelected && !viewOnly.IsSelected && ((Button)hiddenPanel.FindName("RestoreButton")!).IsEnabled,
            "extended grid selection marks only restorable records");
        ((Button)hiddenPanel.FindName("ClearSelectionButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!selectable.IsSelected && hiddenGrid.SelectedItems.Count == 0
            && ((TextBlock)hiddenPanel.FindName("SelectedText")!).Visibility == Visibility.Collapsed,
            "clearing hidden data selection synchronizes the grid and collapses the count");
        Check(selectable.Record.ActorName == "記録された担当者" && selectable.Record.OfficeName == "記録された営業所"
            && viewOnly.Record.ActorName == "未記録" && viewOnly.Record.OfficeName == "未記録",
            "hidden rows distinguish recorded audit metadata from missing information");
        var hiddenDates = (WrapPanel)hiddenPanel.FindName("DateShortcuts")!;
        var todayButton = hiddenDates.Children.OfType<System.Windows.Controls.Primitives.ToggleButton>().First();
        todayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var hiddenFrom = (DatePicker)hiddenPanel.FindName("FromDate")!;
        Check(todayButton.IsChecked == true && hiddenFrom.SelectedDate == DateTime.Today, "today fills and highlights the hidden date range");
        hiddenFrom.SelectedDate = DateTime.Today.AddDays(-1);
        Check(todayButton.IsChecked == false, "editing a date removes the preset highlight");

        Check(modules.Items.Contains(HistoryManagementService.OrdersModule) && modules.Items.Contains("注文管理")
            && modules.Items.Contains("顧客管理") && !modules.Items.Contains("発注管理"),
            "sales history exposes authorized module choices with an audit source");
        Check(!modules.Items.Contains(HistoryManagementService.EmployeesModule),
            "employee history is hidden from sales employees");
        Check(!modules.Items.Contains("非表示データ")
            && HiddenHistoryService.GetModules("物流").SequenceEqual(new[] { "商品管理" })
            && HiddenHistoryService.GetModules("営業").Contains("受注管理"),
            "hidden records use the dedicated window and logistics sees only its permitted product list");
        Check(!operations.Items.Contains(HistoryManagementService.EmployeeOperations[0]),
            "sales employees cannot filter for employee operation types");
        Check(operations.Items.Contains(OrderHistoryOperations.Baseline),
            "record-start snapshots remain an explicit filter value");
        Check(grid.Columns.Count == 8 && grid.IsReadOnly && grid.CanUserSortColumns && !grid.Columns[5].CanUserSort,
            "central history grid has the read-only columns with sorting limited to supported fields");
        Check(grid.EnableRowVirtualization && grid.EnableColumnVirtualization,
            "central history grid virtualizes rows and columns");
        Check(((TextBlock)view.FindName("SearchPlaceholder")!).Text == "対象番号・対象名・担当者・変更内容で検索...",
            "central history keeps one primary search field with the requested prompt");
        var operationFilters = (Border)view.FindName("AdvancedFilters")!;

        var hiddenFilters = (Border)hiddenPanel.FindName("AdvancedFilters")!;
        Check(operationFilters.Child is WrapPanel && operationFilters.Visibility == Visibility.Collapsed,
            "operation advanced filters use a collapsed horizontal row");
        Check(hiddenFilters.Child is WrapPanel && hiddenFilters.Visibility == Visibility.Collapsed,
            "hidden advanced filters use a collapsed horizontal row");
        Check(view.FindName("TargetNumberFilter") == null && view.FindName("TargetNameFilter") == null
            && hiddenPanel.FindName("TargetNumberFilter") == null && hiddenPanel.FindName("TargetNameFilter") == null,
            "keyword search replaces separate target number and target name inputs");
        Check(!ReferenceEquals(operations.Parent, operationFilters.Child)
            && !ReferenceEquals(((ComboBox)hiddenPanel.FindName("EligibilityBox")!).Parent, hiddenFilters.Child),
            "operation and restoration eligibility filters are in their primary toolbars");
        foreach (var panel in new[] { (WrapPanel)operationFilters.Child, (WrapPanel)hiddenFilters.Child })
        {
            panel.Measure(new Size(1250, double.PositiveInfinity));
            var wideHeight = panel.DesiredSize.Height;
            panel.Measure(new Size(650, double.PositiveInfinity));
            Check(wideHeight <= 40 && panel.DesiredSize.Height > wideHeight,
                "history advanced row stays compact on desktop and wraps at narrower widths");
        }

        var fMain = new F_Main();
        var sidebar = (FrameworkElement)fMain.FindName("mainSidebar")!;
        var model = (SidebarViewModel)sidebar.DataContext;
        var entry = model.MenuItems.Single(x => x.Label == "履歴管理");
        var masterCategoryIndex = model.MenuItems.IndexOf(model.MenuItems.Single(x => x.IsCategory && x.Label == "マスタ管理"));
        var systemCategoryIndex = model.MenuItems.IndexOf(model.MenuItems.Single(x => x.IsCategory && x.Label == "システム管理"));
        var historyIndex = model.MenuItems.IndexOf(entry);
        Check(masterCategoryIndex < systemCategoryIndex && systemCategoryIndex + 1 == historyIndex
            && model.MenuItems[systemCategoryIndex].HasSeparator,
            "history is grouped beneath the system management divider after master management");
        Check(entry.IconName == "History", "history navigation reuses the existing history icon");
        Check(entry.NavigateCommand.CanExecute(null), "history navigation is available to sales for the shared and hidden history entries");
        Check(!entry.ShowUnreadBadge, "history unread badge is hidden when no unread count is available");
        CheckSidebarRendering(fMain, model, entry);
        HistoryNotificationService.RecordNewManagementEdit();
        Check(entry.UnreadCount == 1 && entry.ShowUnreadBadge,
            "a new audited management edit updates the sidebar badge");
        HistoryNotificationService.MarkAllRead();
        Check(entry.UnreadCount == 0 && !entry.ShowUnreadBadge,
            "marking history as viewed clears the live session count");
        entry.UnreadCount = 23;
        Check(entry.ShowUnreadBadge && entry.UnreadCountText == "23", "history unread badge uses its supplied count");
        entry.UnreadCount = 100;
        Check(entry.UnreadCountText == "99+", "history unread badge caps counts above 99");
        entry.UnreadCount = 23;
        model.IsSidebarExpanded = false;
        Check(!entry.IsSidebarExpanded && entry.ShowUnreadBadge,
            "history unread badge stays visible with the collapsed sidebar");
        model.IsSidebarExpanded = true;
        Check(entry.IsSidebarExpanded && entry.ShowUnreadBadge,
            "history unread badge stays visible with the expanded sidebar");
        entry.UnreadCount = 0;
        Check(!entry.ShowUnreadBadge, "history unread badge hides again at zero");
        fMain.Close();
    }

    private static void CheckSidebarRendering(F_Main fMain, SidebarViewModel model, SidebarEntry entry)
    {
        fMain.Show();
        fMain.UpdateLayout();

        var historyButton = Descendants<Button>(fMain).Single(button => ReferenceEquals(button.DataContext, entry));
        Check(!model.MenuItems.Any(x => x.Label == "商品管理"), "sales sidebar hides product management");
        var shipmentEntry = model.MenuItems.Single(x => x.Label == "出荷管理");
        var shipmentButton = Descendants<Button>(fMain).Single(button => ReferenceEquals(button.DataContext, shipmentEntry));
        var historyIcon = Descendants<LucideIcon>(historyButton).Single();
        var badge = Descendants<Border>(historyButton).Single(border => AutomationProperties.GetName(border) == "未読履歴件数");
        var badgeText = Descendants<TextBlock>(badge).Single();
        var historyLabel = Descendants<TextBlock>(historyButton).Single(text => text.Text == "履歴管理");
        var sidebar = (FrameworkElement)fMain.FindName("mainSidebar")!;
        var navigationStyle = (Style)fMain.Resources["NavigationButton"];

        Check(historyButton.ActualHeight == shipmentButton.ActualHeight
            && historyButton.ActualHeight == 36,
            "history uses the same compact row height as shipment navigation");
        Check(historyIcon.ActualWidth == 20 && historyIcon.ActualHeight == 20,
            "history uses the standard 20-pixel sidebar icon size");
        Check(ReferenceEquals(historyButton.Style.BasedOn, navigationStyle),
            "history inherits the shared sidebar hover, selected, spacing and foreground styles");
        Check(historyButton.ToolTip as string == "履歴管理"
            && shipmentButton.ToolTip as string == "出荷管理",
            "history and other management rows use the same label tooltip behavior");

        entry.UnreadCount = 1;
        fMain.UpdateLayout();
        Check(badge.Visibility == Visibility.Visible && badgeText.Text == "1",
            "sidebar badge displays a single unread history item");
        CheckBadgeBounds(historyButton, sidebar, historyIcon, badge, "1");

        entry.UnreadCount = 23;
        fMain.UpdateLayout();
        Check(badge.Visibility == Visibility.Visible && badgeText.Text == "23",
            "sidebar badge displays the actual two-digit unread count");
        CheckBadgeBounds(historyButton, sidebar, historyIcon, badge, "23");

        entry.UnreadCount = 100;
        fMain.UpdateLayout();
        Check(badge.Visibility == Visibility.Visible && badgeText.Text == "99+",
            "sidebar badge caps counts above 99 without clipping");
        CheckBadgeBounds(historyButton, sidebar, historyIcon, badge, "99+");

        entry.UnreadCount = 0;
        fMain.UpdateLayout();
        Check(badge.Visibility == Visibility.Collapsed,
            "sidebar badge is hidden when the unread count returns to zero");

        entry.UnreadCount = 23;
        model.IsSidebarExpanded = false;
        fMain.UpdateLayout();
        Check(badge.IsVisible && historyIcon.IsVisible && historyLabel.Visibility == Visibility.Collapsed
            && historyButton.ToolTip as string == "履歴管理",
            "collapsed sidebar keeps the normal history icon and badge with its tooltip");
        CheckBadgeBounds(historyButton, sidebar, historyIcon, badge, "collapsed 23");

        model.IsSidebarExpanded = true;
        fMain.UpdateLayout();
        Check(badge.IsVisible && historyIcon.IsVisible && historyLabel.IsVisible,
            "expanded sidebar shows the icon, badge and label in one navigation row");
        CheckBadgeBounds(historyButton, sidebar, historyIcon, badge, "expanded 23");

        var template = (ControlTemplate)navigationStyle.Setters.OfType<Setter>()
            .Single(setter => setter.Property == Control.TemplateProperty).Value;
        Check(template.Triggers.OfType<Trigger>().Any(trigger => trigger.Property == UIElement.IsMouseOverProperty)
            && template.Triggers.OfType<Trigger>().Any(trigger => trigger.Property == FrameworkElement.TagProperty),
            "history retains the shared hover and selected visual states");

        entry.IsActive = true;
        fMain.UpdateLayout();
        var activeBorder = (Border)historyButton.Template.FindName("navBorder", historyButton);
        Check(historyButton.Tag as string == "Active"
            && Equals(activeBorder.Background, fMain.FindResource("ThemeSidebarActive")),
            "history selected state uses the standard active background");
        entry.IsActive = false;
        entry.UnreadCount = 0;
        model.IsSidebarExpanded = true;
        fMain.UpdateLayout();
    }

    private static void CheckBadgeBounds(Button button, FrameworkElement sidebar, LucideIcon icon, Border badge, string label)
    {
        var iconBounds = icon.TransformToAncestor(button).TransformBounds(new Rect(new Point(), icon.RenderSize));
        var badgeBounds = badge.TransformToAncestor(button).TransformBounds(new Rect(new Point(), badge.RenderSize));
        var sidebarBounds = badge.TransformToAncestor(sidebar).TransformBounds(new Rect(new Point(), badge.RenderSize));
        var sidebarRect = new Rect(0, 0, sidebar.ActualWidth, sidebar.ActualHeight);

        Check(badgeBounds.Top <= iconBounds.Top && badgeBounds.Bottom > iconBounds.Top
            && badgeBounds.Left < iconBounds.Right && badgeBounds.Right > iconBounds.Right,
            $"{label} badge overlaps the icon's top-right corner");
        Check(sidebarRect.Contains(sidebarBounds), $"{label} badge stays inside sidebar clipping bounds");
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private static void CheckAdminScopeAndNavigation()
    {
        AppSession.Employee = Employee("管理者");
        var view = new HistoryManagementView(_ => { });
        var modules = (ComboBox)view.FindName("ModuleFilter")!;
        var operations = (ComboBox)view.FindName("OperationFilter")!;
        Check(modules.Items.Count == 13 && modules.Items.Contains(HistoryManagementService.OrdersModule)
            && modules.Items.Contains(HistoryManagementService.EmployeesModule),
            "administrator history filters expose all 12 modules and the combined view");
        Check(operations.Items.Contains(HistoryManagementService.EmployeeOperations[0]),
            "administrator history filters include recorded employee operations");
        Check(modules.SelectedItem as string == "すべて"
            && ((ComboBox)view.FindName("PageSizePicker")!).Items.Cast<int>().SequenceEqual(new[] { 20, 50, 100 }),
            "central history defaults to all modules and offers 20/50/100-row pagination");
        Check(((FrameworkElement)view.FindName("AdvancedFilters")!).Visibility == Visibility.Collapsed,
            "advanced history conditions start collapsed");
        Check(((FrameworkElement)view.FindName("OperationList")!).Visibility == Visibility.Visible
            && ((FrameworkElement)view.FindName("HiddenPanel")!).Visibility == Visibility.Collapsed
            && ((FrameworkElement)view.FindName("TimelineButton")!).Visibility == Visibility.Visible,
            "administrator starts on the authorized operation tab with timeline available");

        var fMain = new F_Main();
        var navigation = (FrameworkElement)fMain.FindName("mainSidebar")!;
        var model = (SidebarViewModel)navigation.DataContext;
        var entry = model.MenuItems.Single(x => x.Label == "履歴管理");
        entry.NavigateCommand.Execute(null);
        var pageHost = (ContentControl)fMain.FindName("pageHost")!;
        Check(pageHost.Content is HistoryManagementView,
            "history navigation opens in the existing shell page host");
        Check(((TextBlock)fMain.FindName("mainHeaderTitle")!).Text == "履歴管理",
            "shared shell header names the centralized history page");
        Check(entry.IsActive, "central history navigation receives the standard selected state");
        typeof(F_Main).GetMethod("ShowEmployeeHistory", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(fMain, [123]);
        var employeeHistory = (HistoryManagementView)pageHost.Content;
        Check(((ComboBox)employeeHistory.FindName("ModuleFilter")!).Items.Count == 1
            && Equals(((ComboBox)employeeHistory.FindName("ModuleFilter")!).SelectedItem, HistoryManagementService.EmployeesModule)
            && ((TextBox)employeeHistory.FindName("SearchBox")!).Text == "E-0123"
            && entry.IsActive, "employee detail deep-links to the same history page with an employee number");
        fMain.Close();

        AppSession.Employee = Employee("物流");
        var logisticsView = new HistoryManagementView(_ => { });
        var logisticsPanel = (HiddenDataPanel)logisticsView.FindName("HiddenPanel")!;
        var logisticsModules = (ComboBox)logisticsPanel.FindName("ModuleBox")!;
        var logisticsOperationTab = (FrameworkElement)logisticsPanel.FindName("OperationTabButton")!;
        var logisticsSelectColumn = ((DataGrid)logisticsPanel.FindName("HiddenGrid")!).Columns[0];
        var logisticsAuditModules = (ComboBox)logisticsView.FindName("ModuleFilter")!;
        Check(((FrameworkElement)logisticsView.FindName("OperationList")!).Visibility == Visibility.Visible
            && logisticsPanel.Visibility == Visibility.Collapsed
            && Equals(logisticsAuditModules.SelectedItem, "すべて")
            && logisticsAuditModules.Items.Cast<string>().ToHashSet().SetEquals(
                new[] { "すべて", "商品管理", "発注管理", "入庫管理", "出庫管理", "在庫管理" }),
            "logistics opens operation history with the permitted categories selected");
        Check(logisticsModules.Items.Cast<string>().SequenceEqual(new[] { "すべて", "商品管理" })
            && Equals(logisticsModules.SelectedItem, "すべて")
            && logisticsOperationTab.Visibility == Visibility.Visible
            && logisticsSelectColumn.Visibility == Visibility.Visible
            && ((FrameworkElement)logisticsPanel.FindName("SelectionToolbar")!).Visibility == Visibility.Collapsed,
            "logistics sees only its authorized module and product restoration selection controls");
        ((Button)logisticsView.FindName("HiddenTab")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(logisticsPanel.Visibility == Visibility.Visible
            && ((FrameworkElement)logisticsView.FindName("OperationList")!).Visibility == Visibility.Collapsed,
            "logistics can switch to the hidden-data tab independently of operation history");
        var deniedRestore = HiddenHistoryService.Restore(new HiddenHistoryRow("受注管理", 10, "ORD-000010", "対象", "理由", null));
        Check(!deniedRestore.Succeeded && deniedRestore.Message.Contains("権限"),
            "logistics cannot restore a record from an unauthorized hidden module through the service");
        Check(BusinessHistoryService.GetModules("物流").Count > 0,
            "logistics retains only the separately authorized business history service modules");
        var logisticsShell = new F_Main();
        var logisticsMenu = (SidebarViewModel)((FrameworkElement)logisticsShell.FindName("mainSidebar")!).DataContext;
        Check(logisticsMenu.MenuItems.Any(x => x.Label == "履歴管理")
            && HiddenHistoryService.GetModules("物流").SequenceEqual(new[] { "商品管理" }),
            "logistics history entry opens only its permitted hidden-record module");
        logisticsShell.Close();
    }


    private static void CheckTimelineDialog()
    {
        AppSession.Employee = Employee("管理者");
        var owner = new Window { Width = 900, Height = 600, Left = -30000, Top = -30000,
            ShowActivated = false, ShowInTaskbar = false };
        owner.Show();
        try
        {
            foreach (var module in HistoryManagementService.GetModules("管理者").Where(x => x.Key.Length > 0))
            {
                var entry = new HistoryEventRow(1, DateTimeOffset.UtcNow, module.Key,
                    module.Label + "更新", "TEST-000001", "記録された対象", "", "記録された担当者",
                    "", null, null, null, null)
                {
                    BeforeJson = "{\"EmId\":null}", AfterJson = "{\"EmId\":3}", ActorOffice = "記録された営業所"
                };
                var timeline = new HistoryTimelineWindow(owner, entry, (_, _) => { },
                    _ => Task.FromResult<IReadOnlyList<HistoryEventRow>>([entry]));
                timeline.Left = -30000; timeline.Show();
                timeline.UpdateLayout();
                Check(timeline.WindowStyle == WindowStyle.None && timeline.Width <= 800
                    && Descendants<Button>(timeline).Any(button => Equals(button.Content, "×"))
                    && Descendants<TextBlock>(timeline).Any(text => text.Text == "操作履歴（1件）")
                    && Descendants<TextBlock>(timeline).Any(text => text.Text.Contains("営業所　記録された営業所")),
                    $"timeline renders {module.Key} with a single custom title bar and recorded information");
                timeline.Width = 540; timeline.Height = 380; timeline.UpdateLayout();
                Check(Descendants<ScrollViewer>(timeline).Count(view => ReferenceEquals(view.Content,
                    Descendants<StackPanel>(timeline).FirstOrDefault(panel => panel.Children.OfType<Grid>().Any(grid => grid.Tag is HistoryEventRow)))) == 1,
                    $"timeline keeps one content scroll region at narrow width for {module.Key}");
                timeline.Close();
            }
            var sample = new HistoryEventRow(1, DateTimeOffset.UtcNow, "商品管理", "商品更新",
                "P-0001", "商品", "", "社員", "", null, null, null, null)
                { BeforeJson = "{\"PrName\":\"旧名称\"}", AfterJson = "{\"PrName\":\"" + new string('長', 4000) + "\"}" };
            var older = sample with { EventId = 2, RecordedAt = sample.RecordedAt.AddDays(-1) };
            var clicked = 0;
            var dialog = new HistoryTimelineWindow(owner, sample, (_, _) => clicked++,
                _ => Task.FromResult<IReadOnlyList<HistoryEventRow>>([older, sample]));
            dialog.Show(); dialog.UpdateLayout();
            HistoryEventRow[] Rendered() => Descendants<Grid>(dialog).Where(grid => grid.Tag is HistoryEventRow)
                .Select(grid => (HistoryEventRow)grid.Tag).ToArray();
            Check(Rendered().Select(row => row.EventId).SequenceEqual(new long[] { 1, 2 }),
                "timeline defaults to newest first with long recorded changes wrapped");
            Descendants<ComboBox>(dialog).Single().SelectedIndex = 1;
            Check(Rendered().Select(row => row.EventId).SequenceEqual(new long[] { 2, 1 }),
                "timeline supports oldest first without another database query");
            Descendants<Button>(dialog).First(button => Equals(button.Content, "詳細"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(clicked == 1 && Rendered().Length == 2, "timeline detail navigation keeps the timeline cards");
            Check(Descendants<TextBlock>(dialog).Any(text => text.Text == "記録されている操作履歴は以上です。"),
                "timeline displays the end-of-history message");
            dialog.Close();
            var empty = new HistoryTimelineWindow(owner, sample, (_, _) => { },
                _ => Task.FromResult<IReadOnlyList<HistoryEventRow>>([]));
            empty.Show(); empty.UpdateLayout();
            Check(Descendants<TextBlock>(empty).Any(text => text.Text == "操作履歴がありません"),
                "empty timeline displays an explicit empty state");
            empty.Close();
            Check(HistoryTimelinePresentation.Color("受注登録") == AppTheme.SuccessText
                && HistoryTimelinePresentation.Color("商品更新") == AppTheme.Accent
                && HistoryTimelinePresentation.Color("発注非表示") == AppTheme.DangerText
                && HistoryTimelinePresentation.Color("在庫表示復帰") == AppTheme.SuccessText,
                "timeline operation colors follow the shared semantic palette");
        }
        finally { owner.Close(); }
    }

    private static void CheckRecordedProductComparison()
    {
        var entry = new OrderOperationHistory { Operation = OrderHistoryOperations.Updated, BeforeState = 0, AfterState = 0,
            Details = "変更前明細：モニター（商品 171）：8 点、¥80,000 / ケーブル（商品 10）：2 点、¥1,000\n明細：モニター（商品 171）：9 点、¥90,000 / ケーブル（商品 10）：2 点、¥1,000" };
        var vm = new OrderHistoryDetailViewModel(entry, () => { }, () => { });
        var line = vm.ProductChanges.Single();
        Check(line.ProductId == 171 && line.BeforeQuantity == "8 点" && line.AfterQuantity == "9 点" && line.QuantityChanged
            && line.BeforeAmount == "¥80,000" && line.AfterAmount == "¥90,000" && line.AmountChanged && !vm.HasRelevantComparisons,
            "recorded product changes omit unchanged lines and distinguish quantity and amount differences");
        var snapshot = new OrderOperationHistory { Operation = OrderHistoryOperations.Confirmed, Details = "明細：モニター（商品 171）：9 点、¥90,000" };
        Check(!new OrderHistoryDetailViewModel(snapshot, () => { }, () => { }).HasProductChanges,
            "confirmation snapshots without a prior line list do not invent product additions");
    }

    private static async Task CheckLocalDbAsync()
    {
        using var db = new SalesManagementContext();
        var actors = await db.MEmployees.AsNoTracking().Include(x => x.Po).Include(x => x.So)
            .Where(x => x.EmFlag == 0 && x.Po.PoFlag == 0).OrderBy(x => x.EmId).ToListAsync();
        var admin = actors.First(x => x.Po.PoName == "管理者");
        var sales = actors.First(x => x.Po.PoName == "営業");
        AppSession.Employee = admin;
        var auditBefore = await db.OrderOperationHistories.CountAsync();
        var employeeBefore = await db.EmployeeAssignmentHistories.CountAsync();
        var sharedBefore = await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.T_OperationHistory").SingleAsync();
        var unlinkedOrderBefore = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM dbo.T_OrderOperationHistory o
            WHERE NOT EXISTS (SELECT 1 FROM dbo.T_OperationHistory h WHERE h.LegacySource='order' AND h.LegacyEventId=o.Id)
            """).SingleAsync();
        var unlinkedEmployeeBefore = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM dbo.T_EmployeeAssignmentHistory e
            WHERE NOT EXISTS (SELECT 1 FROM dbo.T_OperationHistory h WHERE h.LegacySource='employee_assignment' AND h.LegacyEventId=e.Id)
            """).SingleAsync();
        var stockBefore = await db.TStocks.CountAsync();
        var first = await HistoryManagementService.ReadAsync(db, new() { PageSize = 20 });
        var second = await HistoryManagementService.ReadAsync(db, new() { PageIndex = 1, PageSize = 20 });
        Check(first.Total == sharedBefore + unlinkedOrderBefore + unlinkedEmployeeBefore
            && first.Rows.Count == Math.Min(20, first.Total)
            && first.Counts[HistoryManagementService.OrdersModule] == await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM dbo.T_OperationHistory WHERE ModuleCode='orders'").SingleAsync() + unlinkedOrderBefore,
            "read-only LocalDB: administrator counts match shared events plus unlinked legacy audit rows");
        Check(first.Total > 20 && !first.Rows.Select(x => (x.Module, x.EventId)).Intersect(second.Rows.Select(x => (x.Module, x.EventId))).Any()
            && first.Rows.Zip(first.Rows.Skip(1)).All(pair => pair.First.RecordedAt >= pair.Second.RecordedAt),
            "read-only LocalDB: audit pages sort newest first without overlapping event IDs");
        var byName = await HistoryManagementService.ReadAsync(db, new() { SortColumn = nameof(HistoryEventRow.TargetName), SortDescending = false });
        var byNameSecond = await HistoryManagementService.ReadAsync(db, new()
            { SortColumn = nameof(HistoryEventRow.TargetName), SortDescending = false, PageIndex = 1 });
        var sortedNames = byName.Rows.Concat(byNameSecond.Rows).Select(row => row.TargetName).ToArray();
        Check(sortedNames.SequenceEqual(sortedNames.OrderBy(name => name)) && byName.Total == first.Total,
            "read-only LocalDB: name sorting applies across page boundaries and retains the filtered count");
        var hiddenOrders = await HiddenHistoryService.ReadAsync(HistoryManagementService.OrdersModule);
        var orderIds = hiddenOrders.Select(row => row.Id).ToArray();
        var hideAudits = (await db.OrderOperationHistories.AsNoTracking().Where(entry =>
            entry.Operation == OrderHistoryOperations.Hidden && orderIds.Contains(entry.OrderId)).ToListAsync())
            .GroupBy(entry => entry.OrderId).ToDictionary(group => group.Key,
                group => group.OrderByDescending(entry => entry.RecordedAt).ThenByDescending(entry => entry.Id).First());
        Check(hiddenOrders.All(row => !hideAudits.TryGetValue(row.Id, out var entry)
            ? row.ActorId == null && row.OfficeName == "未記録"
            : row.ActorId == entry.ActorEmployeeId && row.RecordedActorName == entry.ActorName
                && row.RecordedOfficeName == entry.ActorOfficeName),
            "read-only LocalDB: hidden order actor and office come from the latest recorded hide event");
        var catalogSample = await db.OrderOperationHistories.AsNoTracking().FirstAsync(x => x.ActorName != "");
        var day = catalogSample.RecordedAt.ToOffset(OrderHistoryService.JapanOffset).Date;
        var match = await HistoryManagementService.ReadAsync(db, new() { Keyword = $"ORD-{catalogSample.OrderId:000000}",
            TargetName = catalogSample.CustomerName, Actor = catalogSample.ActorName, From = day, To = day, Module = HistoryManagementService.OrdersModule, PageSize = 50 });
        Check(match.Rows.Count > 0 && match.Rows.All(x => x.OrderId == catalogSample.OrderId
            && x.RecordedAt.ToOffset(OrderHistoryService.JapanOffset).Date == day),
            "read-only LocalDB: document, employee, customer and Japanese-date filters combine across shared and legacy audit");
        var timeline = await HistoryManagementService.ReadTimelineAsync(db, match.Rows.First());
        Check(timeline.All(x => x.OrderId == catalogSample.OrderId) && timeline.Zip(timeline.Skip(1)).All(pair => pair.First.RecordedAt <= pair.Second.RecordedAt),
            "read-only LocalDB: the timeline contains only that record and sorts oldest first");
        var unsupported = await HistoryManagementService.ReadAsync(db, new() { Module = "出荷管理" });
        Check(unsupported.Rows.All(x => x.Module == "出荷管理") && unsupported.Total >= unsupported.Rows.Count,
            "read-only LocalDB: module-specific history results never mix management categories");
        if (employeeBefore > 0)
        {
            var assignment = await db.EmployeeAssignmentHistories.AsNoTracking().FirstAsync();
            var master = await HistoryManagementService.ReadAsync(db, new() { Module = HistoryManagementService.MasterModule,
                EmployeeId = assignment.EmployeeId, TargetNumber = $"E-{assignment.EmployeeId:0000}" });
            Check(master.Total > 0 && master.Rows.All(x => x.EmployeeId == assignment.EmployeeId), "read-only LocalDB: master history stays scoped to the selected employee");
        }
        foreach (var module in BusinessHistoryService.GetModules("管理者"))
        {
            var transactions = await BusinessHistoryService.ReadAsync(module);
            Check(transactions.All(x => x.Module == module) && transactions.Select(x => x.Id).Distinct().Count() == transactions.Count,
                $"read-only LocalDB: business history reads existing distinct records for {module} ({transactions.Count})");
        }
        AppSession.Employee = sales;
        var scoped = await HistoryManagementService.ReadAsync(db, new());
        Check(!scoped.Counts.ContainsKey(HistoryManagementService.EmployeesModule)
            && scoped.Total == scoped.Counts.GetValueOrDefault("")
            && scoped.Rows.Where(x => x.OrderEntry != null).All(x => x.OrderEntry!.OfficeId == sales.SoId),
            "read-only LocalDB: sales audit is limited to the current office");
        try { await HistoryManagementService.ReadAsync(db, new() { Module = HistoryManagementService.EmployeesModule }); Check(false, "employee access denied"); }
        catch (UnauthorizedAccessException) { Check(true, "read-only LocalDB: the service denies employee audit access to sales"); }
        try { await BusinessHistoryService.ReadAsync("発注管理"); Check(false, "purchase access denied"); }
        catch (UnauthorizedAccessException) { Check(true, "read-only LocalDB: the service denies purchase history access to sales"); }
        var salesHidden = await HiddenHistoryService.ReadAsync("すべて");
        Check(salesHidden.All(row => HiddenHistoryService.GetModules("営業").Contains(row.Module)),
            "read-only LocalDB: sales hidden-data results contain only authorized management modules");
        var salesOrderIds = await db.TOrders.AsNoTracking()
            .Where(x => x.OrFlag == 2 && x.SoId == sales.SoId).Select(x => x.OrId).ToListAsync();
        var salesCustomerIds = await db.MClients.AsNoTracking()
            .Where(x => x.SoId == sales.SoId && (x.ClFlag == 1 || x.ClFlag == 2)).Select(x => x.ClId).ToListAsync();
        var hiddenSalesOrders = await HiddenHistoryService.ReadAsync("受注管理");
        var hiddenSalesCustomers = await HiddenHistoryService.ReadAsync("顧客管理");
        Check(hiddenSalesOrders.All(row => salesOrderIds.Contains(row.Id))
            && hiddenSalesCustomers.All(row => salesCustomerIds.Contains(row.Id)),
            "read-only LocalDB: sales hidden orders and customers stay within the logged-in office");
        try { await HiddenHistoryService.ReadAsync("入荷管理"); Check(false, "sales arrival hidden access denied"); }
        catch (UnauthorizedAccessException) { Check(true, "read-only LocalDB: sales cannot directly query unauthorized arrival hidden data"); }
        try { await HiddenHistoryService.ReadAsync("出荷管理"); Check(false, "sales shipment hidden access denied"); }
        catch (UnauthorizedAccessException) { Check(true, "read-only LocalDB: sales cannot directly query unauthorized shipment hidden data"); }
        var logistics = actors.FirstOrDefault(x => x.Po.PoName == "物流");
        if (logistics != null)
        {
            AppSession.Employee = logistics;
            var logisticsHidden = await HiddenHistoryService.ReadAsync("すべて");
            Check(logisticsHidden.All(row => row.Module == "商品管理"),
                "read-only LocalDB: logistics hidden-data results include only product records");
            try { await HiddenHistoryService.ReadAsync("受注管理"); Check(false, "logistics order hidden access denied"); }
            catch (UnauthorizedAccessException) { Check(true, "read-only LocalDB: logistics cannot directly query hidden orders"); }
            var logisticsAudit = await HistoryManagementService.ReadAsync(db, new());
            Check(logisticsAudit.Rows.All(row => HistoryManagementService.GetModules("物流").Any(module => module.Key == row.Module))
                && !logisticsAudit.Counts.ContainsKey("受注管理"),
                "read-only LocalDB: logistics operation history and counts are restricted to authorized modules");
            try { await HistoryManagementService.ReadAsync(db, new() { Module = "受注管理" }); Check(false, "logistics order audit denied"); }
            catch (UnauthorizedAccessException) { Check(true, "read-only LocalDB: logistics cannot directly query order operation history"); }
        }
        Check(auditBefore == await db.OrderOperationHistories.CountAsync() && employeeBefore == await db.EmployeeAssignmentHistories.CountAsync()
            && stockBefore == await db.TStocks.CountAsync(), "read-only LocalDB: browsing did not add audit or stock rows");
        AppSession.Employee = admin;
    }

    private static void CheckRenderedAuditView()
    {
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var view = new HistoryManagementView(_ => { });
        var window = new Window { Width = 1060, Height = 670, Left = -30000, Top = -30000,
            ShowActivated = false, ShowInTaskbar = false, Content = view };
        try
        {
            window.Show();
            var grid = (DataGrid)view.FindName("HistoryGrid")!;
            var count = (TextBlock)view.FindName("RangeText")!;
            var next = (Button)view.FindName("NextPageButton")!;
            WaitFor(() => grid.Items.Count == 20 && next.IsEnabled);
            Check(count.Text.Contains("件中1～20件") && Descendants<ScrollViewer>(grid).All(x => x.ScrollableWidth < 1),
                "rendered central history displays the first page without horizontal grid scrolling");
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var errorOverlay = (FrameworkElement)view.FindName("ErrorOverlay")!;
            try { WaitFor(() => count.Text.Contains("件中21～", StringComparison.Ordinal) || errorOverlay.Visibility == Visibility.Visible); }
            catch (TimeoutException ex) { throw new InvalidOperationException($"Next page stalled at '{count.Text}', rows={grid.Items.Count}, next={next.IsEnabled}.", ex); }
            Check(grid.Items.Count == 20 && count.Text.Contains("件中21～", StringComparison.Ordinal),
                $"rendered next-page control loads the requested page (count '{count.Text}', rows {grid.Items.Count})");

            var active = (Button)view.FindName("OperationTab")!;
            window.UpdateLayout();
            var header = (StackPanel)active.Content;
            Check(IsBrushColor(active.Foreground, Colors.White)
                && IsBrushColor(((LucideIcon)header.Children[0]).Stroke, Colors.White),
                "rendered selected history tab shows a white icon and label");

            var modules = (ComboBox)view.FindName("ModuleFilter")!;
            Check(modules.Items.Cast<string>().SequenceEqual(HistoryManagementService.GetModules("管理者")
                .Where(module => module.HasAuditSource).Select(module => module.Key.Length == 0 ? "すべて" : module.Key)),
                "administrator operation picker contains only categories authorized by the history service");
            var from = (DatePicker)view.FindName("FromDate")!;
            var to = (DatePicker)view.FindName("ToDate")!;
            from.SelectedDate = new DateTime(2026, 11, 30); to.SelectedDate = new DateTime(2026, 11, 1);
            var error = (FrameworkElement)view.FindName("ErrorOverlay")!;
            Check(error.Visibility == Visibility.Visible && !next.IsEnabled, "reversed date range is rejected and cannot page stale results");

            var hiddenTab = (Button)view.FindName("HiddenTab")!;
            hiddenTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var hidden = (HiddenDataPanel)view.FindName("HiddenPanel")!;
            var hiddenGrid = (DataGrid)hidden.FindName("HiddenGrid")!;
            var hiddenRange = (TextBlock)hidden.FindName("RangeText")!;
            WaitFor(() => hidden.IsVisible && hiddenGrid.Items.Count == 20);
            Check(!grid.IsVisible && hiddenRange.Text.Contains("件中1～20件"), "switching tabs loads the first hidden-data page");
            ((ComboBox)hidden.FindName("PageSizeBox")!).SelectedItem = 50;
            Check(hiddenGrid.Items.Count == 50 && hiddenRange.Text.Contains("件中1～50件"), "hidden-data page size updates both rows and the displayed range");
            var record = hiddenGrid.Items.OfType<HiddenSelectionRow>().First(row => row.Record.Module == "受注管理");
            hiddenGrid.ScrollIntoView(record, hiddenGrid.Columns[^1]);
            hiddenGrid.UpdateLayout();
            var recordRow = (DataGridRow)hiddenGrid.ItemContainerGenerator.ContainerFromItem(record);
            var detailButton = Descendants<Button>(recordRow).Single(button => Equals(button.Content, "詳細"));
            _ = Dispatcher.CurrentDispatcher.InvokeAsync(() => detailButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            var hasDetailLayout = false;
            var detailWasOpened = false;
            var detailFeedback = (TextBlock)hidden.FindName("FeedbackText")!;
            using var trace = new System.Diagnostics.TextWriterTraceListener(Console.Error);
            System.Diagnostics.Trace.Listeners.Add(trace);
            try
            {
                WaitFor(() =>
                {
                    if (detailWasOpened) return true;
                    var dialog = window.OwnedWindows.Cast<Window>().FirstOrDefault(item => item.IsVisible && item.Title.StartsWith("非表示データ詳細"));
                    if (dialog == null) return detailFeedback.Text.Length > 0;
                    detailWasOpened = true;
                    var close = Descendants<Button>(dialog).SingleOrDefault(button => Equals(button.Content, "×"));
                    hasDetailLayout = close != null && Descendants<ScrollViewer>(dialog).Count() == 1
                        && Descendants<TextBlock>(dialog).Any(field => field.Text == record.Record.Number);
                    if (close != null) close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else dialog.Close();
                    return true;
                });
            }
            finally { System.Diagnostics.Trace.Listeners.Remove(trace); }
            Check(detailFeedback.Text.Length == 0, $"hidden detail has no read error ({detailFeedback.Text})");
            Check(hasDetailLayout, "hidden record detail shows the actual target in one scrollable body and closes with ×");
            window.Width = 850;
            window.UpdateLayout();
            Check(hiddenRange.IsVisible && hiddenGrid.ActualHeight > 0, "resizing preserves the hidden-data grid and pagination");
            active.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(grid.IsVisible && !hidden.IsVisible, "switching back restores the operation view");
        }
        finally { window.Close(); SynchronizationContext.SetSynchronizationContext(previousContext); }
    }

    private static void WaitFor(Func<bool> condition)
    {
        if (condition()) return;
        var deadline = DateTime.UtcNow.AddSeconds(45);
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) => { if (condition() || DateTime.UtcNow >= deadline) { timer.Stop(); frame.Continue = false; } };
        timer.Start(); Dispatcher.PushFrame(frame);
        if (!condition()) throw new TimeoutException("The rendered history view did not reach the expected state.");
    }

    private static void CheckExistingOrderHistoryBaseline()
    {
        var details = "履歴記録の開始時点です。過去の操作日時・実行者・変更前の値は未記録です。";
        var entry = new OrderOperationHistory
        {
            Id = 731,
            RecordedAt = new DateTimeOffset(2026, 11, 13, 3, 0, 0, TimeSpan.Zero),
            Operation = OrderHistoryOperations.Baseline,
            OrderId = 253,
            CustomerId = 41,
            CustomerName = "検証顧客",
            OfficeId = 1,
            AfterState = 0,
            AfterManagement = 0,
            ActorName = "システム（初期記録）",
            Details = details
        };
        var viewModel = new OrderHistoryDetailViewModel(entry, () => { }, () => { });
        var state = viewModel.Comparisons.Single(row => row.Field == "受注状態");

        Check(viewModel.EventId == "731" && viewModel.OrderNumber == "ORD-000253",
            "existing order history detail retains its event ID and order number");
        Check(state.Before == "変更前は未記録" && state.After == "未確定" && !state.Changed,
            "baseline order snapshots do not invent previous state values");
        Check(viewModel.Display.ChangeSummary == "保存済みの状態を記録。過去の変更値は未記録です。",
            "baseline history remains distinguishable from a recorded operation");
        Check(viewModel.OriginalDetails == details,
            "existing order history keeps the original audit text available");
        var owner = new Window();
        owner.Show();
        owner.Hide();
        var dialog = new F_OrderHistoryDetail(entry, owner, () => { });
        Check(((OrderHistoryDetailViewModel)dialog.DataContext).EventId == "731",
            "existing order history detail dialog exposes the recorded event ID");
        owner.Close();
    }

    private static void CheckManagementLayouts()
    {
        var project = Path.Combine(FindProjectRoot(), "SalesManagement_SysDev");
        var files = new[]
        {
            "Views/OrderFulfillment/OrderManagementView.xaml",
            "Views/Arrival/ArrivalManagementView.xaml",
            "Views/Outbound/OutboundManagementView.xaml",
            "Views/Shipping/ShipmentManagementView.xaml",
            "Views/Warehouse/WarehouseMovementManagementView.xaml",
            "Views/Purchasing/PurchaseOrderManagementView.xaml",
            "Views/Inventory/InventoryManagementView.xaml",
            "Views/Sales/SalesManagementView.xaml",
            "Views/Customers/CustomerManagementView.xaml",
            "Views/Products/ProductManagementView.xaml",
            "Views/Employees/EmployeeManagementView.xaml",
            "Views/History/HistoryManagementView.xaml",
            "Views/History/HiddenDataPanel.xaml"
        };
        foreach (var file in files)
        {
            var document = XDocument.Load(Path.Combine(project, file));
            var grids = document.Descendants().Where(e =>
                e.Name.LocalName == "DataGrid" && (string?)e.Attribute("Style") == "{StaticResource ManagementListGrid}").ToArray();
            Check(grids.Length > 0 && (file.Contains("/History/") || grids.Any(grid => grid.Attribute("ItemsSource") != null)),
                $"{file} uses the shared list layout");
            Check(document.Descendants().Any(e => e.Name.LocalName == "Border"
                && (string?)e.Attribute("Style") == "{StaticResource ManagementListCard}"),
                $"{file} uses the shared list container");
            var statusItems = document.Descendants().Where(e => e.Name.LocalName == "MenuItem"
                && ((string?)e.Attribute("Style"))?.Contains("Issue45StatusTab", StringComparison.Ordinal) == true).ToArray();
            Check(statusItems.All(item => (string?)item.Attribute("Click") is { Length: > 0 }),
                $"{file} preserves commands on status filters");
            var statusButtons = document.Descendants().Where(e => e.Name.LocalName == "Button"
                && ((string?)e.Attribute("Style"))?.Contains("ManagementStatusButton", StringComparison.Ordinal) == true).ToArray();
            Check(statusButtons.All(button => (string?)button.Attribute("Click") is { Length: > 0 }),
                $"{file} preserves commands on button-based status filters");
        }

        var layout = XDocument.Load(Path.Combine(project, "Resources/OrderList.xaml"));
        var listStyle = layout.Descendants().Single(e => e.Name.LocalName == "Style"
            && (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "ManagementListGrid");
        string? SetterValue(string property) => listStyle.Elements().Where(e => e.Name.LocalName == "Setter")
            .Single(e => (string?)e.Attribute("Property") == property).Attribute("Value")?.Value;
        Check(SetterValue("RowHeight") == "44" && SetterValue("ColumnHeaderHeight") == "42",
            "shared list dimensions match the order management reference");
        CheckStatusTabRuntimeColors();
    }

    private static void CheckStatusTabRuntimeColors()
    {
        var app = Application.Current;
        var assemblyName = typeof(F_Main).Assembly.GetName().Name;
        var orderStyles = (ResourceDictionary)Application.LoadComponent(
            new Uri($"/{assemblyName};component/Resources/OrderManagement.xaml", UriKind.Relative));
        var window = new Window { Width = 560, Height = 150, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow };
        window.Resources.MergedDictionaries.Add(orderStyles);

        var menu = new Menu { Background = Brushes.Transparent, Padding = new Thickness(0), IsMainMenu = false };
        var menuItem = new MenuItem
        {
            Style = (Style)orderStyles["StatusMenuItem"],
            IsCheckable = true,
            Header = new StackPanel { Orientation = Orientation.Horizontal }
        };
        var header = (StackPanel)menuItem.Header;
        var icon = new LucideIcon
        {
            Data = new RectangleGeometry(new Rect(0, 0, 16, 16)),
            Tag = orderStyles["OrderDanger"],
            Style = (Style)orderStyles["StatusTabIcon"],
            Width = 16,
            Height = 16
        };
        var label = new TextBlock
        {
            Text = "非表示",
            Tag = orderStyles["OrderDanger"],
            Style = (Style)orderStyles["StatusTabColoredText"],
            Margin = new Thickness(8, 0, 8, 0)
        };
        var count = new TextBlock { Text = "23" };
        var badge = new Border
        {
            Tag = orderStyles["OrderDangerSurface"],
            Style = (Style)orderStyles["StatusTabCountBadge"],
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(5, 0, 5, 0),
            Child = count
        };
        header.Children.Add(icon);
        header.Children.Add(label);
        header.Children.Add(badge);
        menu.Items.Add(menuItem);

        var button = new Button
        {
            Style = (Style)app.FindResource("StatusFilterButton"),
            Tag = "StatusActive",
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new LucideIcon
                    {
                        Data = new RectangleGeometry(new Rect(0, 0, 15, 15)),
                        Style = (Style)app.FindResource("StatusFilterTabIcon"),
                        Width = 15,
                        Height = 15
                    },
                    new TextBlock { Text = "すべて" }
                }
            }
        };
        var buttonContent = (StackPanel)button.Content;
        var buttonIcon = (LucideIcon)buttonContent.Children[0];
        var buttonText = (TextBlock)buttonContent.Children[1];

        var root = new StackPanel();
        root.Children.Add(menu);
        root.Children.Add(button);
        window.Content = root;
        window.Show();
        window.UpdateLayout();

        menuItem.IsChecked = true;
        window.UpdateLayout();
        Check(menuItem.Background.Equals(orderStyles["OrderHeader"])
            && menuItem.Foreground.Equals(Brushes.White),
            "selected shared menu tab uses the master navy background and white foreground");
        Check(IsBrushColor(icon.Stroke, Colors.White), "selected shared menu tab renders its icon white");
        Check(IsBrushColor(label.Foreground, Colors.White), "selected shared menu tab renders its colored label white");
        Check(badge.Background.Equals(orderStyles["OrderHeader"]), "selected shared menu tab renders its count badge navy");
        Check(IsBrushColor(count.Foreground, Colors.White), "selected shared menu tab renders its count white");

        menuItem.IsChecked = false;
        window.UpdateLayout();
        Check(icon.Stroke.Equals(orderStyles["OrderDanger"])
            && label.Foreground.Equals(orderStyles["OrderDanger"])
            && badge.Background.Equals(orderStyles["OrderDangerSurface"]),
            "unselected shared menu tab restores its original module colors");

        window.UpdateLayout();
        Check(button.Background.Equals(app.FindResource("ThemePrimary"))
            && IsBrushColor(button.Foreground, Colors.White)
            && IsBrushColor(buttonText.Foreground, Colors.White)
            && IsBrushColor(buttonIcon.Stroke, Colors.White),
            "selected button tab renders its navy background, label and icon white");
        button.Tag = null;
        window.UpdateLayout();
        Check(button.Background.Equals(app.FindResource("ThemeSurface"))
            && button.Foreground.Equals(app.FindResource("ThemeSecondaryText"))
            && buttonIcon.Stroke.Equals(app.FindResource("ThemeIconDefault")),
            "unselected button tab restores its shared surface and icon colors");

        var menuStyle = (Style)orderStyles["StatusMenuItem"];
        var menuTemplate = (ControlTemplate)menuStyle.Setters.OfType<Setter>()
            .Single(setter => setter.Property == Control.TemplateProperty).Value;
        var highlight = menuTemplate.Triggers.OfType<Trigger>().Single(trigger => trigger.Property == MenuItem.IsHighlightedProperty);
        var checkedTrigger = menuTemplate.Triggers.OfType<Trigger>().Single(trigger => trigger.Property == MenuItem.IsCheckedProperty);
        Check(highlight.Setters.OfType<Setter>().All(setter => setter.Property != Control.ForegroundProperty)
            && checkedTrigger.Setters.OfType<Setter>().Any(setter =>
                setter.Property == Control.ForegroundProperty && Equals(setter.Value, Brushes.White)),
            "shared menu hover cannot override the selected white foreground");

        var buttonStyle = (Style)app.FindResource("StatusFilterButton");
        var buttonTemplate = (ControlTemplate)buttonStyle.Setters.OfType<Setter>()
            .Single(setter => setter.Property == Control.TemplateProperty).Value;
        var buttonHover = buttonTemplate.Triggers.OfType<Trigger>().Single(trigger => trigger.Property == UIElement.IsMouseOverProperty);
        var buttonPressed = buttonTemplate.Triggers.OfType<Trigger>().Single(trigger => trigger.Property == Button.IsPressedProperty);
        Check(buttonHover.Setters.OfType<Setter>().All(setter => setter.Property != Control.ForegroundProperty)
            && buttonPressed.Setters.OfType<Setter>().All(setter => setter.Property != Control.ForegroundProperty),
            "button hover and pressed states do not replace the selected white foreground");
        button.Tag = "StatusActive";
        window.UpdateLayout();
        Keyboard.Focus(button);
        Check(button.IsKeyboardFocused && IsBrushColor(button.Foreground, Colors.White),
            "keyboard focus preserves the selected white foreground");
        button.IsEnabled = false;
        Check(IsBrushColor(button.Foreground, Colors.White),
            "disabled state preserves the selected white foreground value");
        window.Close();
    }

    private static string FindProjectRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "SalesManagement_SysDev.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Could not locate the solution root.");
    }

    private static bool IsBrushColor(Brush? brush, Color color) => brush is SolidColorBrush solid && solid.Color == color;

    private static MEmployee Employee(string role) => new()
    {
        EmId = 1,
        EmName = "検証担当者",
        EmPhone = "06-1234-5678",
        EmFlag = EmployeeService.ActiveFlag,
        SoId = 1,
        Po = new MPosition { PoName = role, PoFlag = 0 },
        So = new MSalesOffice { SoId = 1, SoName = "検証営業所" }
    };

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + name);
        checks++;
        Console.WriteLine("PASS " + name);
    }
}
