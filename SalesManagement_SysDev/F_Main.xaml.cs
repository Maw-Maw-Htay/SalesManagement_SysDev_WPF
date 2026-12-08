using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public partial class F_Main : Window
{
    private F_OrderManagement? activeOrdersWindow;
    private F_OrderRegistration? activeOrderRegistration;
    private F_OrderUpdate? activeOrderUpdate;
    private UIElement? orderUpdateView;
    private UIElement? ordersView;
    private ManagementListPage? activeListPage;
    private UIElement homeView = null!;
    private Button? activeNavigationButton;
    private SidebarEntry? activeNavigationItem;
    private SidebarEntry? historyNavigationItem;
    private readonly Dictionary<string, SidebarEntry> navigationItems = [];
    private readonly Func<PurchaseOrderRegisterViewModel> createPurchaseRegistration;
    private bool allowWindowClose;
    private bool titleBarLayoutPending;

    public F_Main() : this(() => new PurchaseOrderRegisterViewModel()) { }

    internal F_Main(Func<PurchaseOrderRegisterViewModel> createPurchaseRegistration)
    {
        this.createPurchaseRegistration = createPurchaseRegistration;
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
            if (pageHost.Content is F_HattyuRegister purchase) purchase.Leave();
            activeListPage?.Dispose();
            activeOrderRegistration?.Dispose();
            activeOrderUpdate?.Dispose();
            // This view is detached from the shell but remains a hidden Window.
            activeOrdersWindow?.Close();
        };
        homeView = (UIElement)pageHost.Content;
        ((FrameworkElement)homeView).DataContext = new HomeViewModel(NavigateFromHome);
        var employee = AppSession.Employee!;
        orderEntrySession.Content = OrderEntrySession.Create();
        if (SalesManagementContext.IsDemoMode) Title += "［デモ］";
        loginName.Text = employee.EmName;
        loginId.Text = employee.EmId.ToString();
        loginPhone.Text = string.IsNullOrWhiteSpace(employee.EmPhone) ? "未登録" : employee.EmPhone;
        Loaded += (_, _) => QueueTitleBarLayout();
        StateChanged += (_, _) => QueueTitleBarLayout();
        LocationChanged += (_, _) => { if (WindowState == WindowState.Maximized) QueueTitleBarLayout(); };
        SizeChanged += (_, _) => { if (WindowState == WindowState.Maximized) QueueTitleBarLayout(); };
        DpiChanged += (_, _) => QueueTitleBarLayout();
        if (AppSession.IsAdmin || AppSession.IsSales)
        {
            AddCategory("販売管理");
            Add("受注管理", "Order", () => ShowOrders(false), AppSession.CanManageOrders);
            Add("注文管理", "Details", () => ShowListPage(() => new F_Chumon()), AppSession.IsAdmin || AppSession.IsSales);
            Add("売上管理", "Sales", () => ShowListPage(() => new F_Sale()), AppSession.IsAdmin || AppSession.IsSales);
        }

        AddCategory("在庫・物流管理");
        Add("在庫管理", "Inventory", () => ShowListPage(() => new F_Stock()), AppSession.IsAdmin || AppSession.IsLogistics);
        Add("発注管理", "Purchase", ShowPurchaseList, AppSession.IsAdmin || AppSession.IsLogistics);
        Add("入庫管理", "Inbound", () => ShowListPage(() => new F_Warehousing()), AppSession.IsAdmin || AppSession.IsLogistics);
        Add("出庫管理", "Outbound", () => ShowListPage(() => new F_Syukko()), AppSession.IsAdmin || AppSession.IsLogistics);
        Add("入荷管理", "Arrival", () => ShowListPage(() => new F_Arrival()), AppSession.IsAdmin || AppSession.IsSales);
        Add("出荷管理", "Shipment", () => ShowListPage(() => new F_Shipment()), AppSession.IsAdmin || AppSession.IsSales);

        AddCategory("マスタ管理");
        Add("顧客管理", "Customer", () => ShowListPage(() => new F_Client()), AppSession.IsAdmin || AppSession.IsSales || AppSession.IsLogistics);
        Add("商品管理", "Product", () => ShowListPage(() => new F_Product()), AppSession.IsAdmin || AppSession.IsSales || AppSession.IsLogistics);
        Add("社員管理", "Employee", () => ShowListPage(() => new F_Employee()), AppSession.IsAdmin);
        AddCategory("システム管理");
        var canReadAudit = AppSession.IsAdmin || AppSession.IsSales;
        Add("履歴管理", "History", ShowHistoryManagement, canReadAudit || AppSession.IsLogistics, supportsUnreadBadge: canReadAudit);
        if (navigationItems.TryGetValue("履歴管理", out historyNavigationItem) && canReadAudit)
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

            // The maximized HWND still includes the resize border. Inset the WPF layout to the visible work area.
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
                chrome.CaptionHeight = mainHeader.Height + margin.Top - chrome.ResizeBorderThickness.Top;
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
        if (navigationItems.TryGetValue(page, out var entry)) entry.NavigateCommand.Execute(null);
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
            ordersView = activeOrdersWindow.DetachView();
        }

        activeOrdersWindow.SetRegistrationVisibility(!showHistory);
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

    internal void SetOrderExportOverlay(UIElement? dialog)
    {
        orderExportOverlayHost.Content = dialog;
        orderExportOverlayHost.Visibility = dialog == null ? Visibility.Collapsed : Visibility.Visible;
        pageHost.IsEnabled = mainSidebar.IsEnabled = dialog == null;
    }

    private void ShowHistoryManagement()
        => ShowHistoryManagement(new HistoryManagementView(OpenOrderFromHistory, HistoryNotificationService.MarkAllRead));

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

    private async void OpenOrderFromHistory(int orderId)
    {
        if (!AppSession.CanManageOrders || AppSession.Employee is not { } sessionEmployee)
        {
            F_OrderNotice.Show(this, "受注詳細", "受注詳細を参照する権限がありません。", OrderNoticeKind.Warning);
            return;
        }

        var currentPage = pageHost.Content;
        try
        {
            using var db = new SalesManagementContext();
            var actor = await HistoryManagementService.GetAuthorizedViewerAsync(db, CancellationToken.None);

            var query = db.TOrders.AsNoTracking().Where(x => x.OrFlag == 0)
                .Include(x => x.Cl).Include(x => x.So).Include(x => x.Em)
                .Include(x => x.TOrderDetails).ThenInclude(x => x.Pr).AsQueryable();
            if (actor.Po.PoName != "管理者") query = query.Where(x => x.SoId == actor.SoId);
            var order = await query.SingleOrDefaultAsync(x => x.OrId == orderId);
            if (!IsVisible || !ReferenceEquals(sessionEmployee, AppSession.Employee) || !ReferenceEquals(currentPage, pageHost.Content)) return;
            if (order == null)
            {
                F_OrderNotice.Show(this, "受注詳細", "対象の受注を参照できません。操作時の記録は履歴詳細で確認できます。", OrderNoticeKind.Information);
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
        catch (Exception ex)
        {
            if (IsVisible && ReferenceEquals(sessionEmployee, AppSession.Employee))
                F_OrderNotice.Show(this, "受注詳細", ex is UnauthorizedAccessException ? ex.Message : "受注詳細を開けませんでした。履歴詳細を確認してください。", OrderNoticeKind.Error);
        }
    }

    private void ShowBusinessView(string title, UIElement view)
    {
        DisposeEntryIfLeaving(view);
        Title = title;
        mainHeaderTitle.Text = title;
        HideLoginManagement();
        pageHost.Content = view;
    }

    internal bool IsOrderWorkspaceActive => ordersView != null && ReferenceEquals(pageHost.Content, ordersView);

    internal void ShowPurchaseRegistration(PurchaseOrderManagementView purchase)
    {
        if (pageHost.Content is not F_Hattyu page || !ReferenceEquals(page.Content, purchase) || !purchase.CanOpenRegistration) return;
        var registration = new F_HattyuRegister(createPurchaseRegistration(), ShowPurchaseList,
            async detailId =>
            {
                ShowPurchaseList();
                await purchase.RefreshAfterRegistrationAsync(detailId);
            });
        ShowBusinessView("発注登録", registration);
    }

    private void ShowPurchaseList()
    {
        if (pageHost.Content is F_HattyuRegister && activeListPage is F_Hattyu purchase)
            ShowBusinessView(purchase.PageTitle, purchase);
        else
            ShowListPage(() => new F_Hattyu());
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

    private void ShowRegisteredOrderDetails(OrderDetailSnapshot snapshot)
    {
        new F_OrderDetail(snapshot, this).ShowDialog();
    }

    internal async Task<bool> ShowOrderUpdateAsync(OrderDetailSnapshot snapshot)
    {
        if (!AppSession.CanManageOrders || snapshot.StateFlag != 0 || snapshot.ManagementFlag != 0
            || AppSession.Employee == null || !AppSession.IsAdmin && snapshot.OfficeId != AppSession.Employee.SoId)
        {
            F_OrderNotice.Show(this, "受注更新", "未確定・表示中で、更新権限のある受注だけを編集できます。", OrderNoticeKind.Warning);
            return false;
        }
        if (!await TryApprovePageLeaveAsync()) return false;
        var editor = new F_OrderUpdate(snapshot, () => ShowOrders(false), ShowRegisteredOrderDetails);
        var view = editor.DetachView();
        ShowBusinessView("受注更新", view);
        activeOrderUpdate = editor;
        orderUpdateView = view;
        return true;
    }

    private async Task<bool> TryApprovePageLeaveAsync()
    {
        if (pageHost.Content is F_HattyuRegister purchase) return purchase.TryApproveNavigation();
        if (pageHost.Content is F_OrderRegistration registration) return await registration.TryApproveNavigationAsync();
        return activeOrderUpdate == null || !ReferenceEquals(pageHost.Content, orderUpdateView) || activeOrderUpdate.TryApproveNavigation();
    }

    private void DisposeEntryIfLeaving(UIElement nextView)
    {
        if (pageHost.Content is F_HattyuRegister purchase && !ReferenceEquals(nextView, purchase))
            purchase.Leave();
        if (activeOrderUpdate != null && !ReferenceEquals(nextView, orderUpdateView)
            && ReferenceEquals(pageHost.Content, orderUpdateView))
        {
            activeOrderUpdate.Dispose();
            activeOrderUpdate = null;
            orderUpdateView = null;
        }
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
        DisposeEntryIfLeaving(homeView);
        SetActiveNavigation(accountButton);
        ResetPasswordForm();
        Title = mainHeaderTitle.Text = "アカウント設定";
        pageHost.Content = homeView;
        activeListPage?.Dispose();
        activeListPage = null;
        pageHost.Visibility = Visibility.Collapsed;
        loginManagementView.Visibility = Visibility.Visible;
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
        DisposeEntryIfLeaving(homeView);
        SetActiveNavigation(homeButton);
        Title = "販売管理システム";
        mainHeaderTitle.Text = "ホーム";
        HideLoginManagement();
        pageHost.Content = homeView;
        activeListPage?.Dispose();
        activeListPage = null;
    }

}
