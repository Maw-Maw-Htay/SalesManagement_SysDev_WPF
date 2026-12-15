using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckShellWindowChrome()
    {
        var shell = new F_Main
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 80,
            Top = 70,
            Width = 1000,
            Height = 700
        };
        shell.Show();
        shell.UpdateLayout();
        FlushBindings();

        var caption = (Grid)shell.FindName("captionHeader")!;
        var title = (TextBlock)shell.FindName("mainHeaderTitle")!;
        Check(WindowChrome.GetWindowChrome(shell) is { CaptionHeight: >= 40 and <= 50 }
            && caption.Background is SolidColorBrush { Color: var color } && color == Colors.White,
            "main shell uses a white draggable native title bar");
        Check(title.Text == "ホーム" && Descendants<TextBlock>(caption).Any(text => text.Text == "高谷春男")
            && Descendants<TextBlock>(caption).Any(text => text.Text == "管理者")
            && Descendants<TextBlock>(caption).Any(text => text.Text == "北大阪営業所"),
            "title bar shows the current page and logged-in employee details");

        var toggle = (Button)shell.FindName("sidebarToggleButton")!;
        var sidebar = (FrameworkElement)shell.FindName("mainSidebar")!;
        var logo = (FrameworkElement)shell.FindName("shellLogo")!;
        var home = (Button)shell.FindName("homeButton")!;
        var sidebarModel = (SidebarViewModel)sidebar.DataContext;
        var titlePosition = title.TransformToAncestor(caption).Transform(new Point());
        var logoCenter = logo.TransformToAncestor(shell).Transform(new Point(logo.ActualWidth / 2, 0)).X;
        var toggleCenter = toggle.TransformToAncestor(shell).Transform(new Point(toggle.ActualWidth / 2, 0)).X;
        var toggleBottom = toggle.TransformToAncestor(sidebar).Transform(new Point(0, toggle.ActualHeight)).Y;
        var homeTop = home.TransformToAncestor(sidebar).Transform(new Point()).Y;
        var homeIcon = Descendants<LucideIcon>(home).Single();
        var homeCenter = homeIcon.TransformToAncestor(shell).Transform(new Point(homeIcon.ActualWidth / 2, 0)).X;
        Check(caption.Height == 48 && toggle.Width == 32 && toggle.Height == 32
            && !Descendants<TextBlock>(caption).Any(text => text.Text == "販売管理システム")
            && sidebar.ActualWidth == 220 && toggle.Command != null
            && toggle.IsDescendantOf(sidebar) && !toggle.IsDescendantOf(caption)
            && Math.Abs(logoCenter - toggleCenter) < 1 && Math.Abs(homeCenter - toggleCenter) < 1
            && homeTop >= toggleBottom && !ToolTipService.GetIsEnabled(home),
            "compact title bar and expanded sidebar use the shared layout");
        toggle.Command!.Execute(null);
        WaitForSidebarAnimation();
        shell.UpdateLayout();
        Check(!sidebarModel.IsSidebarExpanded && sidebar.ActualWidth == 56
            && title.TransformToAncestor(caption).Transform(new Point()) == titlePosition
            && Math.Abs(toggle.TransformToAncestor(shell).Transform(new Point(toggle.ActualWidth / 2, 0)).X - toggleCenter) < 1
            && Math.Abs(homeIcon.TransformToAncestor(shell).Transform(new Point(homeIcon.ActualWidth / 2, 0)).X - homeCenter) < 1
            && ToolTipService.GetIsEnabled(home)
            && Equals(toggle.ToolTip, "サイドバーを展開する"),
            "title bar toggle collapses the sidebar without moving the title");
        toggle.Command.Execute(null);
        WaitForSidebarAnimation();
        shell.UpdateLayout();
        Check(sidebarModel.IsSidebarExpanded && sidebar.ActualWidth == 220
            && title.TransformToAncestor(caption).Transform(new Point()) == titlePosition,
            "title bar toggle restores the expanded sidebar");

        var showPage = typeof(F_Main).GetMethod("ShowBusinessView", BindingFlags.Instance | BindingFlags.NonPublic)!;
        CheckRegistrationToolbars(shell, showPage);
        CheckRemainingManagementLayouts(shell, showPage);
        showPage.Invoke(shell, ["受注履歴", new Grid()]);
        Check(title.Text == "受注履歴", "title bar shows the order history page name");
        showPage.Invoke(shell, ["注文管理", new Grid()]);
        Check(title.Text == "注文管理", "title bar updates to another active view");

        ((Button)shell.FindName("homeButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        Check(title.Text == "ホーム" && shell.Title == "ホーム",
            "returning home updates the title bar and window title");

        ((Button)shell.FindName("minimizeWindowButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        Check(shell.WindowState == WindowState.Minimized, "title bar minimize button minimizes the window");

        shell.WindowState = WindowState.Normal;
        ((Button)shell.FindName("maximizeWindowButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        Check(shell.WindowState == WindowState.Maximized, "title bar maximize button maximizes the window");
        ((Button)shell.FindName("maximizeWindowButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        Check(shell.WindowState == WindowState.Normal, "title bar restore button returns to normal size");

        shell.Left = 130;
        shell.Top = 110;
        FlushBindings();
        Check(Math.Abs(shell.Left - 130) < 1 && Math.Abs(shell.Top - 110) < 1,
            "main window can move to a new desktop position");

        ((Button)shell.FindName("closeWindowButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        Check(!shell.IsVisible, "title bar close button closes the shell through its existing close guard");
    }

    private static void WaitForSidebarAnimation()
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        FlushBindings();
    }
    private static object CreateToolbarObject(Type type, params object[] args) =>
        Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, args, null)!;

    private static void CheckRegistrationToolbars(F_Main shell, MethodInfo showPage)
    {
        var employee = (EmployeeManagementViewModel)CreateToolbarObject(typeof(EmployeeManagementViewModel),
            (Func<EmployeeDirectory>)(() => new EmployeeDirectory([], [], [])));
        var customer = (CustomerManagementViewModel)CreateToolbarObject(typeof(CustomerManagementViewModel),
            (Func<(IReadOnlyList<CustomerRecord>, IReadOnlyList<CustomerOffice>)>)(() => ([], [])));
        var product = (ProductManagementViewModel)CreateToolbarObject(typeof(ProductManagementViewModel),
            (Func<ProductCatalog>)(() => new ProductCatalog([], [], [])));
        var purchase = (PurchaseOrderManagementViewModel)CreateToolbarObject(typeof(PurchaseOrderManagementViewModel), false);
        var cases = new (string Title, string Button, Func<ManagementListPage> Page, UserControl View)[]
        {
            ("社員管理", "employeeHeaderRegisterButton", () => new F_Employee(),
                (UserControl)CreateToolbarObject(typeof(EmployeeManagementView), employee)),
            ("顧客管理", "customerHeaderRegisterButton", () => new F_Client(),
                (UserControl)CreateToolbarObject(typeof(CustomerManagementView), customer)),
            ("商品管理", "productHeaderRegisterButton", () => new F_Product(),
                (UserControl)CreateToolbarObject(typeof(ProductManagementView), product)),
            ("発注管理", "purchaseHeaderRegisterButton", () => new F_Hattyu(),
                (UserControl)CreateToolbarObject(typeof(PurchaseOrderManagementView), purchase))
        };
        foreach (var item in cases)
        {
            // Create the wrapper without starting its default database loader.
            var session = AppSession.Employee;
            AppSession.Employee = null;
            var page = item.Page();
            AppSession.Employee = session;
            page.Content = item.View;
            showPage.Invoke(shell, [item.Title, page]);
            var button = (Button)shell.FindName(item.Button);
            var host = (ContentControl)item.View.FindName("RegistrationActionHost");
            var toolbar = (Grid)item.View.FindName("QuickSearchRow");
            var actions = (FrameworkElement)item.View.FindName("SearchActions");
            var search = (FrameworkElement)item.View.FindName("QuickSearchField");
            Check(ReferenceEquals(host.Content, button) && button.Visibility == Visibility.Visible,
                $"{item.Title} hosts the existing authorized registration button in its toolbar");
            foreach (var width in new[] { 1440d, 1000d, 760d })
            {
                shell.Width = width;
                shell.UpdateLayout();
                FlushBindings();
                shell.UpdateLayout();
                var searchBounds = search.TransformToAncestor(toolbar).TransformBounds(new Rect(search.RenderSize));
                var actionsBounds = actions.TransformToAncestor(toolbar).TransformBounds(new Rect(actions.RenderSize));
                var buttonBounds = button.TransformToAncestor(toolbar).TransformBounds(new Rect(button.RenderSize));
                Check(((Border)shell.FindName("mainHeader")).ActualHeight == 0 && button.ActualHeight == 40,
                    $"{item.Title} removes the separate registration row at width {width}");
                Check(buttonBounds.Right <= toolbar.ActualWidth + 1
                    && (Grid.GetRow(actions) == 1 ? searchBounds.Bottom <= actionsBounds.Top + 1
                        : searchBounds.Right <= actionsBounds.Left + 1),
                    $"{item.Title} keeps search and right-aligned actions separate at width {width}");
                Render(item.View, $"toolbar-{item.Button}-{(int)width}");
                var children = ((Panel)actions).Children.Cast<FrameworkElement>().ToArray();
                Check(ReferenceEquals(children[^1], host),
                    $"{item.Title} places registration after secondary actions at width {width}");
            }
            showPage.Invoke(shell, ["注文管理", new Grid()]);
            Check(host.Content == null && button.Parent is Panel && button.Visibility == Visibility.Collapsed,
                $"{item.Title} releases its registration button when navigating away");
            page.Dispose();
        }
        var orderSession = AppSession.Employee;
        AppSession.Employee = null;
        var orderWindow = new F_OrderManagement(false, shell);
        AppSession.Employee = orderSession;
        typeof(F_Main).GetField("activeOrdersWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shell, orderWindow);
        var orderContent = orderWindow.DetachView();
        showPage.Invoke(shell, ["受注管理", orderContent]);
        var primary = (Button)shell.FindName("orderHeaderRegisterButton");
        var file = (Button)orderWindow.FindName("orderFileButton");
        var orderToolbar = (Grid)orderWindow.FindName("quickSearchRow");
        foreach (var width in new[] { 1440d, 1000d, 760d })
        {
            shell.Width = width;
            shell.UpdateLayout();
            FlushBindings();
            shell.UpdateLayout();
            var primaryBounds = primary.TransformToAncestor(orderToolbar).TransformBounds(new Rect(primary.RenderSize));
            var fileBounds = file.TransformToAncestor(orderToolbar).TransformBounds(new Rect(file.RenderSize));
            Render((FrameworkElement)orderContent, $"toolbar-orders-{(int)width}");
            Check(primaryBounds.Left >= fileBounds.Right + 7 && primaryBounds.Right <= orderToolbar.ActualWidth + 1,
                $"order registration follows file actions and stays inside the toolbar at width {width}");
        }
        showPage.Invoke(shell, ["注文管理", new Grid()]);
        Check(primary.Parent is Panel && primary.Visibility == Visibility.Collapsed,
            "order registration returns to the shell when leaving the order list");
        typeof(F_Main).GetField("activeOrdersWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shell, null);
        orderWindow.Close();
        shell.Width = 1000;
    }

    private static void CheckRemainingManagementLayouts(F_Main shell, MethodInfo showPage)
    {
        var session = AppSession.Employee;
        var history = new HistoryManagementView(_ => { });
        var historyLoaded = typeof(HistoryManagementView).GetMethod("View_Loaded", BindingFlags.Instance | BindingFlags.NonPublic)!;
        history.Loaded -= (RoutedEventHandler)historyLoaded.CreateDelegate(typeof(RoutedEventHandler), history);
        AppSession.Employee = null;
        try
        {
            var cases = new (string Title, UserControl View)[]
            {
                ("注文管理", (UserControl)CreateToolbarObject(typeof(OrderManagementView),
                    CreateToolbarObject(typeof(ChumonManagementViewModel), false))),
                ("売上管理", new SalesManagementView()),
                ("在庫管理", new InventoryManagementView()),
                ("入庫管理", (UserControl)CreateToolbarObject(typeof(WarehouseMovementManagementView),
                    CreateToolbarObject(typeof(WarehouseMovementViewModel), WarehouseMovementKind.Inbound, false))),
                ("出庫管理", (UserControl)CreateToolbarObject(typeof(OutboundManagementView),
                    CreateToolbarObject(typeof(WarehouseMovementViewModel), WarehouseMovementKind.Outbound, false))),
                ("入荷管理", new ArrivalManagementView()),
                ("出荷管理", new ShipmentManagementView()),
                ("履歴管理", history)
            };
            var inventory = cases.Single(item => item.Title == "在庫管理").View;
            var inventoryLoaded = typeof(InventoryManagementView).GetMethod("InventoryView_Loaded", BindingFlags.Instance | BindingFlags.NonPublic)!;
            inventory.Loaded -= (RoutedEventHandler)inventoryLoaded.CreateDelegate(typeof(RoutedEventHandler), inventory);
            foreach (var item in cases)
            {
                var model = item.View.DataContext;
                var loading = model?.GetType().GetProperty("IsLoading");
                var timeout = System.Diagnostics.Stopwatch.StartNew();
                while (loading?.GetValue(model) is true && timeout.ElapsedMilliseconds < 5000) FlushBindings();
                Check(loading?.GetValue(model) is not true, $"{item.Title} finishes offline initialization");
                showPage.Invoke(shell, [item.Title, item.View]);
                foreach (var width in new[] { 1440d, 1000d, 760d })
                {
                    shell.Width = width;
                    shell.UpdateLayout();
                    FlushBindings();
                    shell.UpdateLayout();
                    var toolbar = Descendants<SearchToolbarGrid>(item.View).First();
                    var leading = (FrameworkElement)toolbar.Children[0];
                    var actions = (FrameworkElement)toolbar.Children[1];
                    var searchBounds = leading.TransformToAncestor(toolbar).TransformBounds(new Rect(leading.RenderSize));
                    var actionBounds = actions.TransformToAncestor(toolbar).TransformBounds(new Rect(actions.RenderSize));
                    Check(((Border)shell.FindName("mainHeader")).ActualHeight == 0 && toolbar.ActualHeight >= 40 && leading.ActualHeight == 40
                        && actionBounds.Bottom <= toolbar.ActualHeight + 1,
                        $"{item.Title} starts with the common toolbar at width {width} (header={((Border)shell.FindName("mainHeader")).ActualHeight}, toolbar={toolbar.ActualHeight}, search={leading.ActualHeight}, actionsBottom={actionBounds.Bottom})");
                    Check(actionBounds.Right <= toolbar.ActualWidth + 1
                        && (Grid.GetRow(actions) == 1 ? searchBounds.Bottom <= actionBounds.Top + 1 : searchBounds.Right <= actionBounds.Left + 1),
                        $"{item.Title} search and actions do not overlap at width {width}");
                    var table = Descendants<DataGrid>(item.View).First();
                    Check(table.RowHeight == 44 && table.ColumnHeaderHeight == 42 && table.ActualHeight > 42,
                        $"{item.Title} keeps a usable common list at width {width}");
                    var toggle = Descendants<Button>(toolbar).First(button =>
                        button.Name == "ToggleFiltersButton" || button.ToolTip?.ToString()?.Contains("詳細条件") == true
                        || System.Windows.Automation.AutomationProperties.GetName(button).Contains("詳細条件"));
                    toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    shell.UpdateLayout();
                    FlushBindings();
                    shell.UpdateLayout();
                    Check(table.ActualHeight > 42, $"{item.Title} preserves list space with details open at width {width}");
                    Render(item.View, $"management-{item.View.GetType().Name}-{(int)width}");
                    toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    shell.UpdateLayout();
                }
                showPage.Invoke(shell, ["注文管理", new Grid()]);
                if (model is IDisposable disposable) disposable.Dispose();
            }
        }
        finally { AppSession.Employee = session; shell.Width = 1000; }
    }

}
