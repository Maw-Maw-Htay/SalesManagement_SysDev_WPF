using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.IO;
using Microsoft.Win32;
using Microsoft.EntityFrameworkCore;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

public partial class F_Main : Window
{
    private F_OrderManagement? activeOrdersWindow;
    private F_OrderRegistration? activeOrderRegistration;
    private F_HattyuRegister? activePurchaseRegistration;
    private UIElement? activePurchaseRegistrationView;
    private UIElement? ordersView;
    private ManagementListPage? activeListPage;
    private UIElement homeView = null!;
    private Button? activeNavigationButton;
    private SidebarEntry? activeNavigationItem;
    private SidebarEntry? historyNavigationItem;
    private readonly Dictionary<string, SidebarEntry> navigationItems = [];
    private readonly string standardSessionText;
    private bool allowWindowClose;
    private bool titleBarLayoutPending;

    public F_Main()
    {
        InitializeComponent();
        activeNavigationButton = homeButton;
        Closing += async (_, e) =>
        {
            if (allowWindowClose) return;
            var approval = TryApprovePageLeaveAsync();
            if (approval.IsCompletedSuccessfully)
            {
                e.Cancel = !approval.Result;
                return;
            }
            e.Cancel = true;
            if (!await approval) return;
            allowWindowClose = true;
            Close();
        };
        Closed += (_, _) =>
        {
            HistoryNotificationService.UnreadCountChanged -= OnHistoryUnreadCountChanged;
            activeListPage?.Dispose();
            activeOrderRegistration?.Dispose();
            activePurchaseRegistration?.Dispose();
            // This view is detached from the shell but remains a hidden Window.
            activeOrdersWindow?.Close();
        };
        homeView = (UIElement)pageHost.Content;
        ((FrameworkElement)homeView).DataContext = new HomeViewModel(NavigateFromHome);
        var employee = AppSession.Employee!;
        var isDemoMode = SalesManagementContext.IsDemoMode;
        var demoPrefix = isDemoMode ? "［デモ］ " : "";
        var officeName = employee.So?.SoName ?? "未設定";
        standardSessionText = $"{demoPrefix}社員: {employee.EmName}　役職: {employee.Po.PoName}　営業所: {officeName}";
        status.Text = standardSessionText;
        captionSession.Content = OrderEntrySession.Create();
        if (isDemoMode) Title += "［デモ］";
        loginName.Text = employee.EmName;
        loginId.Text = employee.EmId.ToString();
        loginPhone.Text = string.IsNullOrWhiteSpace(employee.EmPhone) ? "未登録" : employee.EmPhone;
        loginRole.Text = employee.Po?.PoName ?? "未設定";
        loginOffice.Text = employee.So?.SoName ?? "未設定";
        loginHireDate.Text = employee.EmHiredate.ToString("yyyy年M月d日");
        profileInitials.Text = string.IsNullOrWhiteSpace(employee.EmName) ? "?" : employee.EmName.Trim()[0].ToString();
        LoadProfilePhoto();
        mainHeader.Visibility = Visibility.Collapsed;
        if (AppSession.IsAdmin || AppSession.IsSales)
        {
            AddCategory("販売管理");
            Add("受注管理", "Order", () => ShowOrders(false), AppSession.CanManageOrders);
            Add("注文管理", "Details", () => ShowListPage(() => new F_Chumon()), AppSession.IsAdmin || AppSession.IsSales);
            Add("売上管理", "Sales", () => ShowListPage(() => new F_Sale()), AppSession.IsAdmin || AppSession.IsSales);
        }

        Loaded += (_, _) => QueueTitleBarLayout();
        StateChanged += (_, _) => QueueTitleBarLayout();
        LocationChanged += (_, _) => { if (WindowState == WindowState.Maximized) QueueTitleBarLayout(); };
        SizeChanged += (_, _) => { if (WindowState == WindowState.Maximized) QueueTitleBarLayout(); };
        DpiChanged += (_, _) => QueueTitleBarLayout();

        AddCategory("在庫・物流管理");
        Add("在庫管理", "Inventory", () => ShowListPage(() => new F_Stock()), AppSession.IsAdmin || AppSession.IsLogistics);
        Add("発注管理", "Purchase", () => ShowListPage(() => new F_Hattyu()), AppSession.IsAdmin || AppSession.IsLogistics);
        Add("入庫管理", "Inbound", () => ShowListPage(() => new F_Warehousing()), AppSession.IsAdmin || AppSession.IsLogistics);
        Add("出庫管理", "Outbound", () => ShowListPage(() => new F_Syukko()), AppSession.IsAdmin || AppSession.IsLogistics);
        Add("入荷管理", "Arrival", () => ShowListPage(() => new F_Arrival()), AppSession.IsAdmin || AppSession.IsSales);
        Add("出荷管理", "Shipment", () => ShowListPage(() => new F_Shipment()), AppSession.IsAdmin || AppSession.IsSales);

        AddCategory("マスタ管理");
        Add("顧客管理", "Customer", () => ShowListPage(() => new F_Client()), CustomerService.CanView);
        Add("商品管理", "Product", () => ShowListPage(() => new F_Product()), ProductService.CanView);
        Add("社員管理", "Employee", () => ShowListPage(() => new F_Employee()), AppSession.IsAdmin);
        AddCategory("システム管理");
        Add("履歴管理", "History", ShowHistoryManagement, AppSession.IsAdmin || AppSession.IsSales || AppSession.IsLogistics, supportsUnreadBadge: true);
        if (navigationItems.TryGetValue("履歴管理", out historyNavigationItem))
        {
            historyNavigationItem.UnreadCount = HistoryNotificationService.UnreadCount;
            HistoryNotificationService.UnreadCountChanged += OnHistoryUnreadCountChanged;
        }
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void MaximizeWindow_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

    private void QueueTitleBarLayout()
    {
        if (titleBarLayoutPending) return;
        titleBarLayoutPending = true;
        Dispatcher.InvokeAsync(() =>
        {
            titleBarLayoutPending = false;
            if (PresentationSource.FromVisual(shellFrame) == null) return;

            var margin = new Thickness();
            if (WindowState == WindowState.Maximized)
            {
                var topLeft = shellFrame.PointToScreen(new Point());
                var bottomRight = shellFrame.PointToScreen(new Point(shellFrame.ActualWidth, shellFrame.ActualHeight));
                var work = RegistrationWindowPlacement.ReadWorkAreaAt(topLeft + (bottomRight - topLeft) / 2);
                if (!work.IsEmpty)
                {
                    var dpi = VisualTreeHelper.GetDpi(shellFrame);
                    margin = new Thickness(Math.Max(0, work.Left - topLeft.X) / dpi.DpiScaleX,
                        Math.Max(0, work.Top - topLeft.Y) / dpi.DpiScaleY,
                        Math.Max(0, bottomRight.X - work.Right) / dpi.DpiScaleX,
                        Math.Max(0, bottomRight.Y - work.Bottom) / dpi.DpiScaleY);
                }
            }
            shellLayout.Margin = margin;
            if (WindowChrome.GetWindowChrome(this) is { } chrome)
                chrome.CaptionHeight = captionHeader.Height + margin.Top - chrome.ResizeBorderThickness.Top;
        }, DispatcherPriority.Loaded);
    }

    private void Add(string text, string icon, Action navigate, bool allowed, bool supportsUnreadBadge = false)
    {
        if (!allowed) return;
        var sidebar = (SidebarViewModel)mainSidebar.DataContext;
        SidebarEntry entry = null!;
        entry = new SidebarEntry(sidebar, text, icon, async () =>
        {
            if (!await TryApprovePageLeaveAsync()) return;
            navigate();
            SetActiveNavigation(entry);
        }, supportsUnreadBadge: supportsUnreadBadge);
        sidebar.MenuItems.Add(entry);
        navigationItems[text] = entry;
    }

    private void NavigateFromHome(string page)
    {
        var parts = page.Split('|', 2);
        if (!navigationItems.TryGetValue(parts[0], out var entry)) return;
        entry.NavigateCommand.Execute(null);
        if (parts.Length < 2) return;
        // Apply only filters already supported by the destination screens.
        Dispatcher.InvokeAsync(async () =>
        {
            if (parts[0] == "受注管理" && activeOrdersWindow != null && IsOrderWorkspaceActive)
            {
                if (parts[1] == "pending") activeOrdersWindow.NavigateToPendingOrders();
                else activeOrdersWindow.NavigateToAllOrders();
                if (FindHomeFilterModel<OrderManagementViewModel>(ordersView!) is { } orders)
                {
                    orders.ClearFiltersCommand.Execute(null);
                    orders.BatchSearchUpdates(() =>
                    {
                        orders.DeliveryDateFrom = parts[1] == "due" ? DateTime.Today : null;
                        orders.DeliveryDateTo = parts[1] == "due" ? DateTime.Today
                            : parts[1] == "overdue" ? DateTime.Today.AddDays(-1) : null;
                    });
                }
            }
            else if (parts[0] == "売上管理" && activeListPage is F_Sale
                && FindHomeFilterModel<SalesManagementViewModel>(activeListPage) is { } sales)
            {
                sales.BatchSearchUpdates(() => { sales.StartDate = DateTime.Today; sales.EndDate = DateTime.Today; });
            }
            else if (parts[0] == "在庫管理" && activeListPage is F_Stock
                && FindHomeFilterModel<InventoryManagementViewModel>(activeListPage) is { } stock)
            {
                if (activeListPage.Content is InventoryManagementView inventory)
                {
                    foreach (var name in new[] { "AllTab", "NormalTab", "LowTab", "EmptyTab" })
                        if (inventory.FindName(name) is System.Windows.Controls.Primitives.ToggleButton tab)
                            tab.IsChecked = name == (parts[1] == "empty" ? "EmptyTab" : "LowTab");
                }
                await stock.SelectConditionAsync(parts[1] == "empty" ? InventoryCondition.Empty : InventoryCondition.Low);
            }
        }, DispatcherPriority.Loaded);
    }

    private static T? FindHomeFilterModel<T>(DependencyObject root) where T : class
    {
        if (root is FrameworkElement { DataContext: T model }) return model;
        if (root is ContentControl { Content: DependencyObject content }
            && FindHomeFilterModel<T>(content) is { } contentModel) return contentModel;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindHomeFilterModel<T>(VisualTreeHelper.GetChild(root, i)) is { } childModel) return childModel;
        return null;
    }

    private void SetActiveNavigation(Button button)
    {
        if (activeNavigationButton != null) activeNavigationButton.Tag = null;
        if (activeNavigationItem != null) activeNavigationItem.IsActive = false;
        activeNavigationItem = null;
        activeNavigationButton = button;
        button.Tag = "Active";
    }

    private void SetActiveNavigation(SidebarEntry entry)
    {
        if (activeNavigationButton != null) activeNavigationButton.Tag = null;
        if (activeNavigationItem != null) activeNavigationItem.IsActive = false;
        activeNavigationButton = null;
        activeNavigationItem = entry;
        entry.IsActive = true;
    }

    private void AddCategory(string text)
    {
        var sidebar = (SidebarViewModel)mainSidebar.DataContext;
        sidebar.MenuItems.Add(new SidebarEntry(sidebar, text, hasSeparator: sidebar.MenuItems.Count > 0));
    }

    private void ShowOrders(bool showHistory, int? state = null, bool hidden = false)
    {
        var firstOrderView = activeOrdersWindow == null;
        if (activeOrdersWindow == null)
        {
            activeOrdersWindow = new F_OrderManagement(showHistory, navigationOwner: this);
            activeOrdersWindow.PageTitleChanged += title =>
            {
                Title = title;
                mainHeaderTitle.Text = title;
                orderHeaderRegisterButton.Visibility = title == "受注管理" && AppSession.CanManageOrders
                    ? Visibility.Visible : Visibility.Collapsed;
                if (orderHeaderRegisterButton.Visibility == Visibility.Visible && registrationToolbarHost == null)
                    PlaceRegistrationButton(activeOrdersWindow.RegistrationToolbarHost, orderHeaderRegisterButton);
            };
            ordersView = activeOrdersWindow.DetachView();
        }

        ShowBusinessView(showHistory ? "受注履歴" : "受注管理", ordersView!);
        activeListPage?.Dispose();
        activeListPage = null;
        if (firstOrderView) return;
        if (showHistory) activeOrdersWindow.NavigateToHistory();
        else if (hidden) activeOrdersWindow.NavigateToHiddenOrders();
        else if (state == 0) activeOrdersWindow.NavigateToPendingOrders();
        else if (state == 1) activeOrdersWindow.NavigateToConfirmedOrders();
        else activeOrdersWindow.NavigateToPendingOrders();
    }

    private void ShowListPage(Func<ManagementListPage> createPage)
    {
        var page = createPage();
        var previousPage = activeListPage;
        activeListPage = page;
        ShowBusinessView(page.PageTitle, page);
        previousPage?.Dispose();
    }

    private void ShowHistoryManagement()
    {
        if (AppSession.IsLogistics)
        {
            new HiddenHistoryWindow(this).ShowDialog();
            return;
        }
        ShowHistoryManagement(new HistoryManagementView(OpenOrderFromHistory, HistoryNotificationService.MarkAllRead));
    }

    internal void ShowEmployeeHistory(int? employeeId)
    {
        if (!EmployeeService.CanManage || historyNavigationItem == null) return;
        ShowHistoryManagement(new HistoryManagementView(OpenOrderFromHistory, HistoryNotificationService.MarkAllRead,
            startInEmployeeHistory: true, employeeId: employeeId));
        SetActiveNavigation(historyNavigationItem);
    }

    private void ShowHistoryManagement(HistoryManagementView view)
    {
        ShowBusinessView("履歴管理", view);
        activeListPage?.Dispose();
        activeListPage = null;
    }

    private void OnHistoryUnreadCountChanged()
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        if (Dispatcher.CheckAccess()) RefreshHistoryUnreadCount();
        else Dispatcher.BeginInvoke((Action)RefreshHistoryUnreadCount);
    }

    private void RefreshHistoryUnreadCount()
    {
        if (historyNavigationItem != null)
            historyNavigationItem.UnreadCount = HistoryNotificationService.UnreadCount;
    }

    private void OpenOrderFromHistory(int orderId)
    {
        if (!AppSession.CanManageOrders || AppSession.Employee is not { } sessionEmployee)
        {
            F_OrderNotice.Show(this, "受注詳細", "受注詳細を参照する権限がありません。", OrderNoticeKind.Warning);
            return;
        }

        try
        {
            using var db = new SalesManagementContext();
            var actor = db.MEmployees.AsNoTracking().Include(x => x.Po)
                .SingleOrDefault(x => x.EmId == sessionEmployee.EmId && x.EmFlag == EmployeeService.ActiveFlag);
            if (actor == null || actor.Po.PoFlag != 0 || actor.Po.PoName is not ("管理者" or "営業"))
            {
                F_OrderNotice.Show(this, "受注詳細", "有効な受注参照権限を確認できません。再ログインしてください。", OrderNoticeKind.Warning);
                return;
            }

            var query = db.TOrders.AsNoTracking()
                .Include(x => x.Cl).Include(x => x.So).Include(x => x.Em)
                .Include(x => x.TOrderDetails).ThenInclude(x => x.Pr).AsQueryable();
            if (actor.Po.PoName != "管理者") query = query.Where(x => x.SoId == actor.SoId);
            var order = query.SingleOrDefault(x => x.OrId == orderId);
            if (order == null)
            {
                F_OrderNotice.Show(this, "受注詳細", "受注が削除されているか、現在の営業所では参照できません。操作時の記録は履歴詳細で確認できます。", OrderNoticeKind.Information);
                return;
            }

            var snapshot = new OrderDetailSnapshot
            {
                OrderId = order.OrId, OrderDate = order.OrDate, DeliveryDate = order.OrDeliveryDate,
                OfficeName = order.So.SoName, OfficeId = order.SoId, CustomerId = order.ClId,
                CustomerName = order.Cl.ClName, CustomerAddress = order.Cl.ClAddress, CustomerPhone = order.Cl.ClPhone,
                CustomerContact = order.ClCharge, EmployeeName = order.Em.EmName, EmployeeId = order.EmId,
                StateFlag = order.OrStateFlag ?? 0, ManagementFlag = order.OrFlag, HiddenReason = order.OrHidden,
                Lines = order.TOrderDetails.Where(x => x.OrQuantity != 0 || x.OrTotalPrice != 0m)
                    .OrderBy(x => x.OrDetailId)
                    .Select(x => new OrderDetailLine
                    {
                        DetailId = x.OrDetailId, ProductId = x.PrId,
                        ProductCode = x.Pr.PrJcode ?? x.Pr.PrModelNumber,
                        ProductName = x.Pr.PrName, UnitPrice = x.OrQuantity == 0 ? 0 : x.OrTotalPrice / x.OrQuantity,
                        Quantity = x.OrQuantity, Subtotal = x.OrTotalPrice
                    }).ToList()
            };
            new F_OrderDetail(snapshot, this, readOnly: true).ShowDialog();
        }
        catch (Exception)
        {
            F_OrderNotice.Show(this, "受注詳細", "受注詳細を開けませんでした。履歴詳細を確認してください。", OrderNoticeKind.Error);
        }
    }

    private ContentControl? registrationToolbarHost;
    private Panel? registrationButtonParent;
    private Button? registrationToolbarButton;

    private void PlaceRegistrationButton(ContentControl host, Button button)
    {
        registrationButtonParent = (Panel)button.Parent;
        registrationButtonParent.Children.Remove(button);
        host.Content = button;
        registrationToolbarHost = host;
        registrationToolbarButton = button;
    }

    private void ReleaseRegistrationButton()
    {
        if (registrationToolbarHost == null || registrationToolbarButton == null) return;
        registrationToolbarHost.Content = null;
        registrationButtonParent!.Children.Add(registrationToolbarButton);
        registrationToolbarHost = null;
        registrationToolbarButton = null;
        registrationButtonParent = null;
    }

    private void ShowBusinessView(string title, UIElement view)
    {
        DisposeOrderRegistrationIfLeaving(view);
        Title = title;
        var isOrderPage = title is "受注管理" or "受注履歴";
        var isOrderEntryPage = title is "受注登録" or "受注更新";
        mainHeaderTitle.Text = title;
        ApplyStandardHeaderStyle();
        if (view is F_Product { Content: ProductManagementView product } && ProductService.CanEdit)
        {
            productHeaderRegisterButton.DataContext = product.DataContext;
            productHeaderRegisterButton.Visibility = Visibility.Visible;
            PlaceRegistrationButton((ContentControl)product.FindName("RegistrationActionHost"), productHeaderRegisterButton);
        }
        if (view is F_Client { Content: CustomerManagementView customer } && CustomerService.CanEdit)
        {
            customerHeaderRegisterButton.DataContext = customer.DataContext;
            customerHeaderRegisterButton.Visibility = Visibility.Visible;
            PlaceRegistrationButton((ContentControl)customer.FindName("RegistrationActionHost"), customerHeaderRegisterButton);
        }
        if (view is F_Employee { Content: EmployeeManagementView employee } && EmployeeService.CanManage)
        {
            employeeHeaderRegisterButton.DataContext = employee.DataContext;
            employeeHeaderRegisterButton.Visibility = Visibility.Visible;
            PlaceRegistrationButton((ContentControl)employee.FindName("RegistrationActionHost"), employeeHeaderRegisterButton);
        }
        if (view is F_Hattyu { Content: PurchaseOrderManagementView purchase } && PurchaseOrderService.CanRegister)
        {
            purchaseHeaderRegisterButton.Visibility = Visibility.Visible;
            PlaceRegistrationButton((ContentControl)purchase.FindName("RegistrationActionHost"), purchaseHeaderRegisterButton);
        }
        if (isOrderPage)
        {
            mainHeader.Background = (Brush)FindResource("ThemeSurface");
            mainHeader.BorderBrush = (Brush)FindResource("ThemeBorder");
            mainHeaderTitle.Foreground = (Brush)FindResource("ThemePrimary");
            status.Foreground = (Brush)FindResource("ThemeSecondaryText");
            orderHeaderRegisterButton.Visibility = title == "受注管理" && AppSession.CanManageOrders
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (orderHeaderRegisterButton.Visibility == Visibility.Visible)
                PlaceRegistrationButton(activeOrdersWindow!.RegistrationToolbarHost, orderHeaderRegisterButton);
        }
        else if (isOrderEntryPage)
        {
            mainHeaderTitle.SetResourceReference(TextBlock.ForegroundProperty, "ThemeOrderEntryNavy");
            mainHeaderTitle.FontSize = 18;
            status.Visibility = Visibility.Collapsed;
        }
        HideLoginManagement();
        pageHost.Content = view;
        mainHeader.Visibility = isOrderEntryPage ? Visibility.Collapsed : Visibility.Visible;
        mainSidebar.Visibility = Visibility.Visible;
    }

    private void ApplyStandardHeaderStyle()
    {
        ReleaseRegistrationButton();
        mainHeader.Background = (Brush)FindResource("ThemeSurface");
        mainHeader.BorderBrush = (Brush)FindResource("ThemeBorder");
        mainHeaderTitle.Foreground = (Brush)FindResource("ThemeText");
        mainHeaderTitle.FontSize = 18;
        orderHeaderRegisterButton.Visibility = Visibility.Collapsed;
        purchaseHeaderRegisterButton.Visibility = Visibility.Collapsed;
        employeeHeaderRegisterButton.Visibility = Visibility.Collapsed;
        employeeHeaderRegisterButton.DataContext = null;
        customerHeaderRegisterButton.Visibility = Visibility.Collapsed;
        customerHeaderRegisterButton.DataContext = null;
        productHeaderRegisterButton.Visibility = Visibility.Collapsed;
        productHeaderRegisterButton.DataContext = null;
        status.Text = standardSessionText;
        status.Visibility = Visibility.Collapsed;
        orderEntrySession.Visibility = Visibility.Collapsed;
        orderEntrySession.Content = null;
    }

    private void OpenOrderRegistration_Click(object sender, RoutedEventArgs e)
    {
        if (Title == "受注管理" && AppSession.CanManageOrders) ShowOrderRegistration();
    }

    internal bool IsOrderWorkspaceActive => ordersView != null && ReferenceEquals(pageHost.Content, ordersView);

    private void OpenEmployeeRegistration_Click(object sender, RoutedEventArgs e)
    {
        if (pageHost.Content is F_Employee { Content: EmployeeManagementView employee })
            employee.OpenRegistration();
    }

    private void OpenCustomerRegistration_Click(object sender, RoutedEventArgs e)
    {
        if (pageHost.Content is F_Client { Content: CustomerManagementView customer })
            customer.OpenRegistration();
    }

    private void OpenProductRegistration_Click(object sender, RoutedEventArgs e)
    {
        if (pageHost.Content is F_Product { Content: ProductManagementView product })
            product.OpenRegistration();
    }

    private void OpenPurchaseRegistration_Click(object sender, RoutedEventArgs e)
    {
        if (pageHost.Content is not F_Hattyu { Content: PurchaseOrderManagementView purchase }) return;
        if (!PurchaseOrderService.CanRegister || activePurchaseRegistration != null) return;
        activePurchaseRegistration = new F_HattyuRegister(new PurchaseOrderRegisterViewModel(),
            () => ShowPurchaseList(), async (orderId, openDetail) =>
        {
            var refreshedPurchase = ShowPurchaseList();
            if (refreshedPurchase != null) await refreshedPurchase.RefreshAfterRegistrationAsync(orderId, openDetail);
        });
        activePurchaseRegistrationView = activePurchaseRegistration.DetachView();
        ShowBusinessView("発注登録", activePurchaseRegistrationView);
    }

    private PurchaseOrderManagementView? ShowPurchaseList()
    {
        if (activePurchaseRegistration != null)
        {
            activePurchaseRegistration.Dispose();
            activePurchaseRegistration = null;
            activePurchaseRegistrationView = null;
        }
        ShowListPage(() => new F_Hattyu());
        return (activeListPage as F_Hattyu)?.Content as PurchaseOrderManagementView;
    }

    internal void ShowOrderRegistration(OrderDraftSnapshot? draft = null)
    {
        if (!AppSession.CanManageOrders)
        {
            F_OrderNotice.Show(this, "権限エラー", "受注登録は管理者または営業担当者のみ利用できます。", OrderNoticeKind.Warning);
            return;
        }
        if (pageHost.Content is F_OrderRegistration) return;

        activeOrderRegistration?.Dispose();
        activeOrderRegistration = new F_OrderRegistration(
            () => ShowOrders(false),
            () => F_OrderNotice.ConfirmDraftNavigation(this),
            ShowRegisteredOrderDetails,
            StartNextOrderRegistration,
            draft);
        ShowBusinessView("受注登録", activeOrderRegistration);
    }

    private void StartNextOrderRegistration()
    {
        ShowOrders(false);
        ShowOrderRegistration();
    }

    internal void ShowOrderUpdate(int orderId)
    {
        if (!AppSession.CanManageOrders) return;
        try
        {
            using var source = new OrderRegistrationDataSource();
            var original = source.LoadRegisteredOrder(orderId);
            if (original is not { StateFlag: 0, ManagementFlag: 0 })
            {
                F_OrderNotice.Show(this, "受注更新", "未確定・通常表示の受注だけ更新できます。一覧を確認してください。", OrderNoticeKind.Warning);
                return;
            }
            activeOrderRegistration?.Dispose();
            activeOrderRegistration = new F_OrderRegistration(
                () => ShowOrders(false),
                () => F_OrderNotice.ConfirmUpdateNavigation(this)
                    ? OrderDraftNavigationChoice.DiscardAndLeave : OrderDraftNavigationChoice.ContinueEditing,
                orderToUpdate: original, updated: ShowUpdatedOrderDetails);
            ShowBusinessView("受注更新", activeOrderRegistration);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError("受注更新画面を開けませんでした: {0}", exception);
            F_OrderNotice.Show(this, "受注更新", "受注を取得できませんでした。接続を確認して、画面を開き直してください。", OrderNoticeKind.Error);
        }
    }

    private void ShowUpdatedOrderDetails(int orderId)
    {
        ShowOrders(false);
        try
        {
            using var source = new OrderRegistrationDataSource();
            var snapshot = source.LoadRegisteredOrder(orderId);
            if (snapshot == null) throw new InvalidOperationException("保存後の受注を取得できませんでした。");
            F_OrderNotice.Show(this, "受注更新完了", $"受注 ORD-{orderId:000000} の変更を保存しました。", OrderNoticeKind.Success);
            new F_OrderDetail(snapshot, this).ShowDialog();
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError("更新済みの受注詳細を開けませんでした: {0}", exception);
            F_OrderNotice.Show(this, "受注更新完了", "変更は保存済みです。受注一覧から詳細を開いて確認してください。", OrderNoticeKind.Information);
        }
    }

    private void ShowRegisteredOrderDetails(OrderDetailSnapshot snapshot)
    {
        new F_OrderDetail(snapshot, this).ShowDialog();
    }

    private async Task<bool> TryApprovePageLeaveAsync()
    {
        if (activePurchaseRegistration != null && pageHost.Content == activePurchaseRegistrationView)
        {
            if (!activePurchaseRegistration.TryApproveNavigation()) return false;
            activePurchaseRegistration.Dispose();
            activePurchaseRegistration = null;
            activePurchaseRegistrationView = null;
        }
        if (pageHost.Content is F_OrderRegistration registration) return await registration.TryApproveNavigationAsync();
        return true;
    }

    private void DisposeOrderRegistrationIfLeaving(UIElement nextView)
    {
        if (activeOrderRegistration == null
            || ReferenceEquals(nextView, activeOrderRegistration)
            || !ReferenceEquals(pageHost.Content, activeOrderRegistration)) return;
        activeOrderRegistration.Dispose();
        activeOrderRegistration = null;
    }

    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "ログアウトしますか？", "確認", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (!await TryApprovePageLeaveAsync()) return;
        HistoryNotificationService.MarkAllRead();
        AppSession.Employee = null;
        new F_login().Show();
        allowWindowClose = true;
        Close();
    }

    private async void LoginManagement_Click(object sender, RoutedEventArgs e)
    {
        if (!await TryApprovePageLeaveAsync()) return;
        DisposeOrderRegistrationIfLeaving(homeView);
        SetActiveNavigation(accountButton);
        ResetPasswordForm();
        Title = "アカウント設定";
        mainHeaderTitle.Text = "アカウント設定";
        ApplyStandardHeaderStyle();
        pageHost.Content = homeView;
        activeListPage?.Dispose();
        activeListPage = null;
        mainHeader.Visibility = Visibility.Collapsed;
        mainSidebar.Visibility = Visibility.Visible;
        pageHost.Visibility = Visibility.Collapsed;
        loginManagementView.Visibility = Visibility.Visible;
    }

    private void HelpMenu_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "プロフィールでは個人情報、プロフィール写真、パスワードを管理できます。各業務画面は左側のメニューから開きます。",
            "ヘルプ", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private string ProfilePhotoDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SalesManagement_SysDev", "Profiles");

    private string[] GetProfilePhotoPaths()
    {
        var employeeId = AppSession.Employee!.EmId;
        return new[] { ".png", ".jpg", ".jpeg" }
            .Select(extension => Path.Combine(ProfilePhotoDirectory, $"{employeeId}{extension}"))
            .ToArray();
    }

    private void LoadProfilePhoto()
    {
        try
        {
            var path = GetProfilePhotoPaths().FirstOrDefault(File.Exists);
            if (path == null)
            {
                profilePhoto.Source = null;
                profilePhoto.Visibility = Visibility.Collapsed;
                profileInitials.Visibility = Visibility.Visible;
                return;
            }

            profilePhoto.Source = ReadProfilePhoto(path);
            profilePhoto.Visibility = Visibility.Visible;
            profileInitials.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.NotSupportedException
            or InvalidOperationException or ArgumentException or FormatException)
        {
            profilePhoto.Source = null;
            profilePhoto.Visibility = Visibility.Collapsed;
            profileInitials.Visibility = Visibility.Visible;
            profilePhotoMessage.Foreground = AppTheme.DangerText;
            profilePhotoMessage.Text = "プロフィール写真を読み込めませんでした。別の画像を選択してください。";
        }
    }

    private void ChangeProfilePhoto_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Title = "プロフィール写真を選択",
            Filter = "画像ファイル (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
            CheckFileExists = true,
            Multiselect = false
        };
        if (picker.ShowDialog(this) != true) return;

        try
        {
            var destination = Path.Combine(ProfilePhotoDirectory,
                $"{AppSession.Employee!.EmId}{Path.GetExtension(picker.FileName).ToLowerInvariant()}");
            _ = ReadProfilePhoto(picker.FileName);
            Directory.CreateDirectory(ProfilePhotoDirectory);
            if (!string.Equals(Path.GetFullPath(picker.FileName), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
                File.Copy(picker.FileName, destination, overwrite: true);
            foreach (var oldPath in GetProfilePhotoPaths()
                .Where(path => !string.Equals(path, destination, StringComparison.OrdinalIgnoreCase) && File.Exists(path)))
                File.Delete(oldPath);

            profilePhotoMessage.Text = "プロフィール写真を更新しました。";
            profilePhotoMessage.Foreground = AppTheme.SuccessText;
            LoadProfilePhoto();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or System.NotSupportedException or InvalidOperationException or FormatException)
        {
            profilePhotoMessage.Text = "写真を保存できませんでした。PNG、JPG、JPEG形式の画像を選択してください。";
            profilePhotoMessage.Foreground = AppTheme.DangerText;
        }
    }

    private static BitmapImage ReadProfilePhoto(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path, UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void DeleteProfilePhoto_Click(object sender, RoutedEventArgs e)
    {
        var paths = GetProfilePhotoPaths().Where(File.Exists).ToArray();
        if (paths.Length == 0)
        {
            profilePhotoMessage.Text = "削除できるプロフィール写真はありません。";
            profilePhotoMessage.Foreground = AppTheme.SecondaryText;
            return;
        }
        if (MessageBox.Show(this, "プロフィール写真を削除しますか？", "写真の削除", MessageBoxButton.YesNo,
            MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        try
        {
            foreach (var path in paths) File.Delete(path);
            profilePhoto.Source = null;
            profilePhoto.Visibility = Visibility.Collapsed;
            profileInitials.Visibility = Visibility.Visible;
            profilePhotoMessage.Text = "プロフィール写真を削除しました。";
            profilePhotoMessage.Foreground = AppTheme.SuccessText;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            profilePhotoMessage.Text = "プロフィール写真を削除できませんでした。";
            profilePhotoMessage.Foreground = AppTheme.DangerText;
        }
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        PasswordInputsChanged(sender, e);
        if (!changePasswordButton.IsEnabled) return;

        try
        {
            var changed = BusinessService.ChangePassword(AppSession.Employee!.EmId, currentPassword.Password, newPassword.Password, out var message);
            if (changed)
            {
                currentPassword.Clear();
                newPassword.Clear();
                confirmPassword.Clear();
            }
            else
            {
                currentPassword.Clear();
            }
            passwordMessage.Foreground = changed ? AppTheme.SuccessText : AppTheme.DangerText;
            passwordMessage.Text = message;
        }
        catch
        {
            passwordMessage.Foreground = AppTheme.Danger;
            passwordMessage.Text = "パスワードを変更できませんでした。しばらくしてから再度お試しください。";
        }
    }

    private void PasswordInputsChanged(object sender, RoutedEventArgs e)
    {
        if (currentPassword == null || newPassword == null || confirmPassword == null || changePasswordButton == null) return;

        var current = currentPassword.Password;
        var candidate = newPassword.Password;
        var confirmation = confirmPassword.Password;
        string? guidance = null;

        if (candidate.Length == 0)
            guidance = "新しいパスワードを入力してください。";
        else if (candidate.Length < 4 || candidate.Length > 10 || !candidate.All(char.IsAsciiLetterOrDigit))
            guidance = "4～10文字の半角英数字で入力してください。";
        else if (string.Equals(current, candidate, StringComparison.Ordinal))
            guidance = "現在とは異なるパスワードを設定してください。";
        else if (confirmation.Length == 0)
            guidance = "確認用にも同じパスワードを入力してください。";
        else if (!string.Equals(candidate, confirmation, StringComparison.Ordinal))
            guidance = "新しいパスワードが一致していません。";
        else if (current.Length == 0)
            guidance = "現在のパスワードを入力してください。";

        var valid = current.Length > 0 && candidate.Length is >= 4 and <= 10
            && candidate.All(char.IsAsciiLetterOrDigit)
            && !string.Equals(current, candidate, StringComparison.Ordinal)
            && string.Equals(candidate, confirmation, StringComparison.Ordinal);
        changePasswordButton.IsEnabled = valid;
        passwordMessage.Foreground = valid ? AppTheme.SuccessText : AppTheme.Text;
        passwordMessage.Text = valid ? "入力内容を確認しました。変更できます。" : guidance ?? "入力内容を確認してください。";
    }

    private void HideLoginManagement()
    {
        loginManagementView.Visibility = Visibility.Collapsed;
        pageHost.Visibility = Visibility.Visible;
        ResetPasswordForm();
    }

    private void ResetPasswordForm()
    {
        currentPassword.Clear();
        newPassword.Clear();
        confirmPassword.Clear();
        passwordMessage.Text = string.Empty;
        changePasswordButton.IsEnabled = false;
    }

    private async void Home_Click(object sender, RoutedEventArgs e)
    {
        if (!await TryApprovePageLeaveAsync()) return;
        DisposeOrderRegistrationIfLeaving(homeView);
        SetActiveNavigation(homeButton);
        Title = "ホーム";
        mainHeaderTitle.Text = "ホーム";
        ApplyStandardHeaderStyle();
        mainHeader.Visibility = Visibility.Collapsed;
        mainSidebar.Visibility = Visibility.Visible;
        HideLoginManagement();
        pageHost.Content = homeView;
        activeListPage?.Dispose();
        activeListPage = null;
    }

}
