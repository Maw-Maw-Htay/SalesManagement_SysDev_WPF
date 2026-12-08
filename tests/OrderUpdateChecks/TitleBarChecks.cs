using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckIntegratedTitleBar()
    {
        var employee = AppSession.Employee!;
        var shell = new F_Main { Width = 1280, Height = 720, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var closed = false;
        shell.Closed += (_, _) => closed = true;
        try
        {
            shell.Show();
            FlushBindings();
            var header = (Border)shell.FindName("mainHeader");
            var frame = (Grid)shell.FindName("shellFrame");
            var layout = (Grid)shell.FindName("shellLayout");
            var title = (TextBlock)shell.FindName("mainHeaderTitle");
            var session = (ContentPresenter)shell.FindName("orderEntrySession");
            var sidebar = (SidebarViewModel)((FrameworkElement)shell.FindName("mainSidebar")).DataContext;
            var appIcon = (Image)shell.FindName("captionAppIcon");
            Check(HasColor(header.Background, Colors.White) && header.ActualHeight == 50
                && appIcon is { IsVisible: true, Source: not null }
                && Descendants<TextBlock>(frame).Count(text => text.IsVisible && text.Text == "販売管理システム") == 1
                && title.Text == "ホーム",
                "the compact white Windows caption owns the app icon, system name and page title");
            Check(Descendants<TextBlock>(session).Select(text => text.Text).SequenceEqual(
                    new[] { employee.EmName, employee.Po.PoName, employee.So.SoName }),
                "the caption reads employee, role and office from the signed-in session");

            var minimize = (Button)shell.FindName("minimizeWindowButton");
            var maximize = (Button)shell.FindName("maximizeWindowButton");
            var close = (Button)shell.FindName("closeWindowButton");
            var hwnd = new WindowInteropHelper(shell).Handle;
            const int hitCaption = 2;
            const int hitClient = 1;
            const int hitRight = 11;
            Point CaptionPoint() => header.PointToScreen(new Point(150, header.ActualHeight - 6));
            int Hit(Point point) => (int)SendCaptionMessage(hwnd, 0x0084, 0, ScreenPosition(point));
            void DoubleClickCaption() => SendCaptionMessage(hwnd, 0x00A3, hitCaption, ScreenPosition(CaptionPoint()));
            void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(WindowChrome.GetWindowChrome(shell) != null && Hit(CaptionPoint()) == hitCaption
                && Hit(frame.PointToScreen(new Point(frame.ActualWidth - 2, 175))) == hitRight
                && Hit(frame.PointToScreen(new Point(350, 175))) == hitClient,
                "Windows assigns the caption to dragging, the window edge to resizing and the page to client input");
            Check(new[] { minimize, maximize, close }.All(button => Hit(button.PointToScreen(
                    new Point(button.ActualWidth / 2, button.ActualHeight / 2))) == hitClient),
                "all caption buttons receive client input");

            Click(maximize);
            WaitUntil(() => shell.WindowState == WindowState.Maximized);
            FlushBindings();
            var topLeft = layout.PointToScreen(new Point());
            var bottomRight = layout.PointToScreen(new Point(layout.ActualWidth, layout.ActualHeight));
            var work = RegistrationWindowPlacement.ReadWorkAreaAt(topLeft + (bottomRight - topLeft) / 2);
            Check(!work.IsEmpty && (work.TopLeft - topLeft).Length <= 2 && (work.BottomRight - bottomRight).Length <= 2
                && Hit(CaptionPoint()) == hitCaption && AutomationProperties.GetName(maximize) == "元に戻す",
                "maximize fits the current monitor work area and exposes the restore control");
            DoubleClickCaption();
            WaitUntil(() => shell.WindowState == WindowState.Normal);
            FlushBindings();
            DoubleClickCaption();
            WaitUntil(() => shell.WindowState == WindowState.Maximized);
            Click(maximize);
            WaitUntil(() => shell.WindowState == WindowState.Normal);
            FlushBindings();
            Check(layout.Margin == new Thickness() && AutomationProperties.GetName(maximize) == "最大化",
                "native caption double-click toggles both ways and the button restores normal bounds");
            Click(minimize);
            WaitUntil(() => shell.WindowState == WindowState.Minimized);
            SystemCommands.RestoreWindow(shell);
            WaitUntil(() => shell.WindowState == WindowState.Normal);
            FlushBindings();
            Check(shell.IsVisible, "the caption minimize button invokes native minimize");

            var signedInSession = session.Content;
            Click((Button)shell.FindName("accountButton"));
            Check(title.Text == "アカウント設定" && ((ScrollViewer)shell.FindName("loginManagementView")).IsVisible,
                "account settings displays its name in the common caption");
            Click((Button)shell.FindName("homeButton"));
            Check(title.Text == "ホーム" && ReferenceEquals(signedInSession, session.Content),
                "Home navigation reuses the current caption session");
            var expanded = sidebar.IsSidebarExpanded;
            sidebar.ToggleSidebarCommand.Execute(null);
            Check(sidebar.IsSidebarExpanded != expanded && ReferenceEquals(signedInSession, session.Content),
                "the original sidebar collapse control still works");
            sidebar.ToggleSidebarCommand.Execute(null);
            Check(sidebar.MenuItems.Where(entry => !entry.IsCategory).Select(entry => entry.Label).SequenceEqual(
                new[] { "受注管理", "注文管理", "売上管理", "在庫管理", "発注管理", "入庫管理", "出庫管理",
                        "入荷管理", "出荷管理", "顧客管理", "商品管理", "社員管理", "履歴管理" }),
                "all management entries remain in the administrator sidebar");

            CheckOrderListBelowTitleBar(shell, header);
            Click(close);
            Check(closed, "the caption close button closes the shell");
        }
        finally
        {
            if (!closed) shell.Close();
        }
    }

    private static void CheckOrderListBelowTitleBar(F_Main shell, FrameworkElement header)
    {
        var employee = AppSession.Employee!;
        var sidebar = (SidebarViewModel)((FrameworkElement)shell.FindName("mainSidebar")).DataContext;
        var orderEntry = sidebar.MenuItems.Single(entry => entry.Label == "受注管理");
        // Create the existing view without starting the database-backed filter load.
        AppSession.Employee = null;
        try { orderEntry.NavigateCommand.Execute(null); }
        finally { AppSession.Employee = employee; }
        var root = (FrameworkElement)((ContentControl)shell.FindName("pageHost")).Content;
        var orders = (F_OrderManagement)typeof(F_Main).GetField("activeOrdersWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(shell)!;
        Check(orderEntry.IsActive && ((TextBlock)shell.FindName("mainHeaderTitle")).Text == orderEntry.Label,
            "the order sidebar entry hosts its list and updates the shared caption");
        var grid = (DataGrid)orders.FindName("grid");
        typeof(F_OrderManagement).GetMethod("ConfigureOrderGrid", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(orders, [grid]);
        orders.SetRegistrationVisibility(true);
        var model = (OrderManagementViewModel)((FrameworkElement)orders.FindName("orderRoot")).DataContext;
        var rows = Enumerable.Range(1, 20).Select(index => new OrderListRow
        {
            OrderId = 258 - index,
            CustomerName = index % 2 == 0 ? "大阪商事" : "北大阪電機",
            EmployeeName = employee.EmName,
            OfficeId = employee.SoId,
            OfficeName = employee.So.SoName,
            EmployeeInOffice = true,
            LineCount = index % 4 + 1,
            OrderDate = new DateTime(2026, 11, 29).AddDays(-index),
            DeliveryDate = new DateTime(2026, 12, 6).AddDays(-index),
            Subtotal = index * 25800
        }).ToArray();
        var request = new OrderListRequest(new OrderSearchCriteria(), model.SelectedTab, model.SortColumn, model.SortDirection);
        typeof(F_OrderManagement).GetField("appliedOrderRequest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(orders, request);
        model.ShowPage(rows, [], 36, 1);
        ((TextBlock)orders.FindName("orderEmptyState")).Visibility = Visibility.Collapsed;
        ((TextBlock)orders.FindName("resultCount")).Text = "（36件）";
        ((TextBlock)orders.FindName("pendingCount")).Text = "36";
        ((TextBlock)orders.FindName("confirmedCount")).Text = "6";
        ((TextBlock)orders.FindName("allCount")).Text = "42";
        ((TextBlock)orders.FindName("draftCount")).Text = "0";
        shell.UpdateLayout();
        FlushBindings();
        var frame = (FrameworkElement)shell.Content;
        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(frame).TransformBounds(new Rect(element.RenderSize));
        var search = (SearchBarControl)orders.FindName("search");
        var filter = (Button)orders.FindName("collapseButton");
        var register = (Button)orders.FindName("registerOrderButton");
        Check(((TextBlock)shell.FindName("mainHeaderTitle")).Text == "受注管理"
            && Bounds(search).Top - Bounds(header).Bottom is >= 12 and <= 16
            && new FrameworkElement[] { search, filter, register }.All(control => control.ActualHeight == 40
                && Math.Abs(Bounds(control).Top - Bounds(search).Top) < 1)
            && Bounds(search).Right < Bounds(filter).Left && Bounds(filter).Right < Bounds(register).Left,
            "the order search, filters and registration share the first content row below the caption");
        search.SetCurrentValue(SearchBarControl.TextProperty, "ORD-000257");
        Check(model.QuickSearchText == "ORD-000257", "the relocated search still updates the order query input");
        search.SetCurrentValue(SearchBarControl.TextProperty, "");
        var filters = (FrameworkElement)orders.FindName("filtersCard");
        filter.Command.Execute(null);
        Check(model.IsFiltersExpanded && filters.IsVisible, "the detailed filter opens from the top toolbar");
        filter.Command.Execute(null);
        Check(!model.IsFiltersExpanded && !filters.IsVisible, "the detailed filter closes without leaving an empty panel");

        CheckBulkButtons(root, [false, false]);
        rows[0].IsChecked = true;
        CheckBulkButtons(root, [true, true]);
        Check(model.SelectionText == "1件選択中" && model.PageCount == 2 && model.NextPageCommand.CanExecute(null),
            "selection and pagination use the current order page");
        model.ClearSelectionCommand.Execute(null);
        Check(model.SelectionText == "0件選択中" && !rows[0].IsChecked, "clear selection unchecks the order");
        CheckOrderListLayouts(shell, root, grid, (Border)orders.FindName("orderPagination"), model);
    }

    private static nint ScreenPosition(Point point) => (ushort)(short)Math.Round(point.X) | ((short)Math.Round(point.Y) << 16);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendCaptionMessage(nint window, uint message, nint wParam, nint lParam);
}
