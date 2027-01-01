using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SalesManagement_SysDev;

internal static class Program
{
    private static int checks;

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Contains("--register-demo"))
            {
                CheckDemoRegistration(args);
                return 0;
            }
            if (args.Contains("--read-db"))
            {
                CheckDatabase(int.Parse(args[^1]));
                return 0;
            }
            if (args.Contains("--print-preview"))
            {
                ShowSamplePrintPreview();
                return 0;
            }
            CheckProgressAndSummaries();
            CheckSearch();
            CheckRegistrationValidation();
            CheckPermissionsAndHideReason();
            CheckPurchaseScreens();
            Console.WriteLine($"PASS: {checks} purchase-order checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { AppSession.Employee = null; }
    }

    private static void CheckProgressAndSummaries()
    {
        Check(PurchaseProgress.GetLabel(0, 0, 0) == "明細なし", "empty order details are not reported received");
        Check(PurchaseProgress.GetLabel(1, 8, 0) == "入庫待ち", "no shelf-confirmed quantities remain outstanding");
        Check(PurchaseProgress.GetLabel(2, 20, 7) == "一部入庫", "partial shelf-confirmed quantities are distinguished");
        Check(PurchaseProgress.GetLabel(1, 5, 5) == "入庫済", "matching received quantity completes the order");
        Check(PurchaseProgress.GetLabel(1, 5, 6) == "数量超過", "over-receipt is surfaced instead of hidden");

        var orders = new[]
        {
            Order(1, 0, ordered: 10, received: 3),
            Order(5, 0, ordered: 2, received: 0),
            Order(2, 0, ordered: 4, received: 4),
            Order(3, 2, ordered: 8, received: 0),
            Order(4, 0, ordered: 5, received: 7)
        };
        var summary = PurchaseProgress.Summarize(orders);
        Check(summary == new PurchaseOrderSummary(4, 1, 1), "summary uses visible orders and excludes hidden orders from progress counts");
        Check(!orders[4].IsFullyReceived, "over-receipt is not counted as a normal completed purchase");
        Check(orders[0].RemainingQuantity == 7, "remaining quantity is the nonnegative difference");
        Check(Order(4, 0, ordered: 5, received: 7).RemainingQuantity == 0, "excess received quantity never creates negative remainder");
        var beforeArrival = Order(6, 0, 4, 0);
        var atWarehouse = beforeArrival with { WarehouseFlag = 1 };
        Check(PurchaseOrderFilter.MatchesProgress(beforeArrival, PurchaseProgressFilter.Waiting)
            && PurchaseOrderFilter.MatchesProgress(atWarehouse, PurchaseProgressFilter.Waiting)
            && !PurchaseOrderFilter.MatchesProgress(beforeArrival with { WarehouseFlag = null }, PurchaseProgressFilter.Waiting),
            "receiving waiting includes both pending purchase and pending shelving");
        Check(atWarehouse.ProgressLabel == "棚入れ待ち" && atWarehouse.ReceivedQuantity == 0,
            "warehouse arrival precedes shelf confirmation");
        Check(PurchaseOrderService.FormatCode(8) == "PO-000008", "database identity is formatted as a purchase code");
        Check(PurchaseProgress.Classify([(5, 7), (5, 3)], 2) == PurchaseReceiptStatus.Excess,
            "An over-receipt cannot offset a shortage on another product");
        Check(PurchaseProgress.Classify([(5, 5), (5, 1)], 2) == PurchaseReceiptStatus.Partial,
            "Each product must be fully received to complete the purchase");
    }

    private static void CheckSearch()
    {
        var order = Order(145, 0, ordered: 12, received: 5) with
        {
            OrderDate = new DateTime(2026, 10, 31, 23, 59, 0),
            MakerId = 7,
            MakerName = "山田電機",
            EmployeeId = 11,
            EmployeeName = "物流担当者"
        };
        var criteria = new PurchaseOrderSearchCriteria("P-0007", new DateTime(2026, 10, 1),
            new DateTime(2026, 10, 31), 7, 11, PurchaseProgressFilter.Partial);
        Check(PurchaseOrderFilter.Matches(order, criteria, PurchaseManagementTab.Visible, false, new HashSet<int> { 145 }),
            "product-code match combines with date, maker, employee, and receipt filters");
        Check(PurchaseOrderFilter.Matches(order, criteria with { Keyword = "PO-0001" }, PurchaseManagementTab.Visible, false),
            "purchase-order code supports partial matching");
        Check(PurchaseOrderFilter.Matches(order, criteria with { Keyword = "山田" }, PurchaseManagementTab.Visible, false),
            "manufacturer supports partial matching");
        Check(!PurchaseOrderFilter.Matches(order, criteria with { EndDate = new DateTime(2026, 10, 30) }, PurchaseManagementTab.Visible, false),
            "end-date filter excludes a later calendar date");
        Check(PurchaseOrderFilter.Validate(criteria with { StartDate = new DateTime(2026, 11, 1) }) != null,
            "reversed date range is rejected");
        Check(!PurchaseOrderFilter.Matches(order with { ManagementFlag = PurchaseOrderService.HiddenFlag }, criteria,
            PurchaseManagementTab.Visible, true, new HashSet<int> { 145 }), "visible tab excludes hidden orders");
        Check(PurchaseOrderFilter.Matches(order with { ManagementFlag = PurchaseOrderService.HiddenFlag }, criteria with { Keyword = "" },
            PurchaseManagementTab.Hidden, true), "hidden tab is visible to an authorized viewer");
        Check(!PurchaseOrderFilter.Matches(order with { ManagementFlag = PurchaseOrderService.HiddenFlag }, criteria with { Keyword = "" },
            PurchaseManagementTab.Hidden, false), "hidden records are denied to logistics viewers");
        Check(PurchaseOrderFilter.Matches(order, criteria with { Progress = PurchaseProgressFilter.Waiting },
            PurchaseManagementTab.Visible, false) == false, "receipt progress filter excludes partial orders from waiting");
    }

    private static void CheckRegistrationValidation()
    {
        var validLines = new[] { new PurchaseLineInput(20, 5), new PurchaseLineInput(21, 2) };
        var date = new DateTime(2026, 10, 26);
        Check(PurchaseOrderService.ValidateRegistration(1, date, validLines) == null,
            "valid multi-product purchase order passes validation");
        Check(PurchaseOrderService.ValidateRegistration(0, date, validLines) != null, "manufacturer is required");
        Check(PurchaseOrderService.ValidateRegistration(1, null, validLines) != null, "order date is required");
        Check(PurchaseOrderService.ValidateRegistration(1, date, []) != null, "at least one detail is required");
        Check(PurchaseOrderService.ValidateRegistration(1, date, [new(20, 0)]) != null, "zero quantity is rejected");
        Check(PurchaseOrderService.ValidateRegistration(1, date, [new(20, -2)]) != null, "negative quantity is rejected");
        Check(PurchaseOrderService.ValidateRegistration(1, date, [new(20, 1), new(20, 3)]) != null,
            "duplicate product lines are rejected to avoid accidental double ordering");
    }

    private static void CheckPermissionsAndHideReason()
    {
        AppSession.Employee = Employee("物流");
        Check(PurchaseOrderService.CanView && PurchaseOrderService.CanRegister, "logistics can view and register purchases");
        Check(PurchaseOrderService.CanHide && !PurchaseOrderService.CanViewHidden, "logistics can hide orders in their office");
        Check(!PurchaseOrderService.Hide(999, 1, "理由").Succeeded, "unauthorized hide is denied before database access");
        var hiddenPending = Order(1, PurchaseOrderService.HiddenFlag, 5, 0);
        Check(!PurchaseOrderService.Restore(AppSession.Employee!.EmId, hiddenPending).Succeeded,
            "logistics cannot restore a hidden purchase");

        AppSession.Employee = Employee("営業");
        Check(!PurchaseOrderService.CanView && !PurchaseOrderService.CanRegister, "sales role is denied purchase management");
        Check(!PurchaseOrderService.Register(10, 1, DateTime.Today, [new(1, 1)]).Succeeded,
            "unauthorized registration is denied before database access");

        AppSession.Employee = Employee("管理者");
        Check(PurchaseOrderService.CanView && PurchaseOrderService.CanRegister && PurchaseOrderService.CanHide
            && PurchaseOrderService.CanViewHidden, "administrator can view, register, and hide");
        Check(PurchaseOrderService.ValidateHideReason(" ") != null, "empty hide reason is rejected");
        Check(PurchaseOrderService.ValidateHideReason("重複登録") == null, "nonempty hide reason is accepted");
        Check(PurchaseOrderService.ValidateHideReason(new string('理', 501)) != null, "hide reason length is bounded");
        Check(!PurchaseOrderService.Hide(10, 1, " ").Succeeded, "missing hide reason is denied before database access");

        AppSession.Employee!.EmFlag = 2;
        Check(!PurchaseOrderService.CanView && !PurchaseOrderService.CanRegister && !PurchaseOrderService.CanHide,
            "inactive employees lose purchase permissions");
        AppSession.Employee = null;
        Check(!PurchaseOrderService.CanView && !PurchaseOrderService.CanRegister, "missing session denies purchase access");
    }

    private static void CheckPurchaseScreens()
    {
        AppSession.Employee = new MEmployee { EmId = 1, EmFlag = 0, Po = new MPosition { PoName = "管理者" }, EmName = "検証担当者" };
        var app = CreateApplication();
        var orders = Enumerable.Range(1, 51).Select(i => Order(i, 0, 6, (i % 3) * 3) with { MakerName = "仕入先テスト", HasLinkedReceipt = i == 3 }).ToArray();
        orders[5] = orders[5] with { WarehouseFlag = null };
        var model = (PurchaseOrderManagementViewModel)New(typeof(PurchaseOrderManagementViewModel), false);
        SetField(model, "source", orders);
        var view = (PurchaseOrderManagementView)New(typeof(PurchaseOrderManagementView), model);
        var host = new Window { Width = 1030, Height = 700, Content = view, ShowInTaskbar = false };
        host.Show();
        try
        {
            model.SelectTab(PurchaseManagementTab.Visible);
            Pump();
            var grid = (DataGrid)view.FindName("OrdersGrid");
            Check(grid.Columns.Count == 11 && model.Rows.Count == 20 && model.PageCount == 3, "Purchase list separates purchase and receipt state and defaults to 20 rows per page");
            host.UpdateLayout();
            var scroll = Descendants<ScrollViewer>(grid).First(x => ReferenceEquals(x.TemplatedParent, grid));
            Check(scroll.ScrollableHeight > 0, $"Purchase list scrolls vertically inside its card (height {scroll.ScrollableHeight}, width {scroll.ScrollableWidth})");
            CheckRowActionMenus(view, model, grid);
            var confirmButton = Descendants<Button>(view).Single(x => Equals(x.Content, "選択を確定"));
            model.SelectOnly(model.Rows.First(x => x.Data.WarehouseFlag == 0 && !x.Data.HasLinkedReceipt));
            Pump();
            Check(model.CanConfirmSelected, "pending purchase can be confirmed");
            model.SelectOnly(model.Rows.First(x => x.Data.WarehouseFlag == 1));
            Pump();
            Check(!model.CanConfirmSelected && model.CanHide, "confirmed purchase can be hidden but cannot be confirmed again");
            model.SelectOnly(model.Rows.Single(x => x.Data.HasLinkedReceipt));
            Pump();
            Check(!model.CanConfirmSelected, "legacy purchase with a linked receipt cannot be confirmed again");
            model.ClearSelection();
            model.GoToPage(2);
            Check(model.Rows[0].Data.Id == 21 && model.Page == 2, "Page two starts at the correct purchase order");
            var originalPage = model.Rows;
            model.GoToPage(1);
            model.GoToPage(2);
            Check(!ReferenceEquals(model.Rows, originalPage)
                && model.Rows.Select(row => row.Data.Id).SequenceEqual(Enumerable.Range(21, 20))
                && originalPage.Count == 20 && model.PageCount == 3,
                "page refresh replaces a complete snapshot and preserves unique purchase IDs");
            model.SelectPage(true);
            Check(model.PageSelection == true && model.Rows.All(row => !row.IsSelectable || row.IsSelected),
                "select all operates on eligible rows on the current page");
            model.SelectPage(false);
            var pendingTab = (MenuItem)view.FindName("UnconfirmedTab");
            pendingTab.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            model.ClearSelection();
            confirmButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(confirmButton.IsEnabled && ((ManagementSelectionToolbar)view.FindName("SelectionToolbar")).ValidationText == "確定する発注を選択してください。",
                "unconfirmed tab disables empty bulk confirmation and retains inline validation");
            var tab = (MenuItem)view.FindName("ConfirmedTab");
            tab.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            model.SelectedProgress = PurchaseProgressFilter.Partial;
            Pump(400);
            Pump();
            Check(model.Page == 1 && model.Rows.Count == 17 && model.ExportRows.Count == 17
                && model.Rows.All(r => r.Data.ReceiptStatus == PurchaseReceiptStatus.Partial), "Receipt tabs reset paging and export the filtered result");
            Check(((SolidColorBrush)tab.Background).Color == System.Windows.Media.Color.FromRgb(11, 35, 74)
                && Descendants<TextBlock>(tab).All(t => ((SolidColorBrush)t.Foreground).Color == Colors.White)
                && ((SolidColorBrush)Descendants<LucideIcon>(tab).Single().Stroke).Color == Colors.White, "Selected tab has navy background and white label, count and icon");
            model.OrderCode = "PO-000001";
            Pump(400);
            Check(model.Rows.Count == 1 && model.Rows[0].Data.Id == 1, "Live advanced order-code search combines with receipt status");
            model.StartDate = new DateTime(2026, 12, 10);
            model.EndDate = new DateTime(2026, 12, 9);
            model.SelectTab(PurchaseManagementTab.Visible);
            Check(model.ShowSearchError && model.Rows.Count == 0 && !model.CanExport, "Invalid date ranges clear the results and disable export");

            var registerModel = (PurchaseOrderRegisterViewModel)New(typeof(PurchaseOrderRegisterViewModel), false);
            Check(!registerModel.HasUnsavedChanges, "untouched form does not require discard confirmation");
            var item = new PurchaseProductOption(1, 1, "", "商品", "仕入先", 5, 3, 0);
            typeof(PurchaseOrderRegisterViewModel).GetField("products", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(registerModel, new[] { item, item with { Id = 2, Code = "1234567890123", Name = "JAN検索商品" } });
            registerModel.SelectedMaker = new PurchaseMakerOption(1, "仕入先");
            registerModel.SelectedProduct = item with { OutstandingPurchaseQuantity = 3, PendingShelvingQuantity = 7 };
            Check(registerModel.InventoryReferenceText.Contains("倉庫到着待ち 3")
                && registerModel.InventoryReferenceText.Contains("棚入れ待ち 7"),
                "registration shows warehouse and shelving quantities separately");
            registerModel.SelectedProduct = item with { PendingShelvingQuantity = 7 };
            Check(registerModel.InventoryWarning.Contains("重複"),
                "shelving-only pending quantities still show the duplicate order warning");
            registerModel.SelectedProduct = item;
            registerModel.ProductSearchText = "商品";
            Check(registerModel.AvailableProducts.Count == 2, "registration product suggestions filter by product name within the selected maker");
            registerModel.ProductSearchText = "1234567890123";
            Check(registerModel.AvailableProducts.Count == 1 && registerModel.AvailableProducts[0].Id == 2,
                "registration product suggestions can be found by JAN code");
            registerModel.ProductSearchText = "P-0001";
            Check(registerModel.AvailableProducts.Count == 1 && registerModel.AvailableProducts[0].Id == 1,
                "registration product suggestions can be found by product code");
            foreach (var keyword in new[] { "P-0002", "JAN検索商品", "1234567890123" })
            {
                registerModel.ProductSearchText = keyword;
                Check(registerModel.AvailableProducts.Single().Id == 2,
                    $"same JAN-bearing product is found by {keyword}");
            }
            registerModel.ProductSearchText = "";
            registerModel.AddSelectedLine();
            Check(!registerModel.CanChangeMaker && registerModel.Lines[0].Product.MakerId == registerModel.SelectedMaker?.Id,
                "adding a product locks the order to its maker");
            Check(registerModel.AddLineSuccess == $"{item.Name}を発注明細に追加しました。"
                && !registerModel.AddLineCommand.CanExecute(null) && registerModel.SelectedProduct == null
                && registerModel.ProductSearchText == "" && !registerModel.HasInventoryReference,
                "new product addition clears the selection, search and inventory reference");
            registerModel.SelectedProduct = item with { StockQuantity = 0 };
            registerModel.QuantityText = "0";
            Check(!registerModel.AddLineCommand.CanExecute(null)
                && registerModel.AddLineGuidance == "発注数量は1以上の整数を入力してください。", "invalid quantity shows inline guidance");
            registerModel.QuantityText = int.MaxValue.ToString();
            Check(!registerModel.AddLineCommand.CanExecute(null), "adding to an existing row cannot overflow the quantity");
            registerModel.QuantityText = "5";
            Check(registerModel.AddLineCommand.CanExecute(null) && registerModel.AddLineGuidance.Contains("数量を加算します"),
                "a duplicate product with zero stock and valid quantity can be added");
            registerModel.AddLineCommand.Execute(null);
            Check(registerModel.TotalLineCount == 1 && registerModel.TotalQuantity == 6 && registerModel.QuantityText == "1"
                && registerModel.AddLineSuccess == $"{item.Name}の発注数量に5個を加算しました。（合計：6個）",
                "duplicate addition merges by product ID, updates the total and resets quantity");
            registerModel.SelectedProduct = item with { Id = 3, MakerId = 2, Name = "別メーカー商品" };
            Check(!registerModel.CanAddLine, "a product from another maker cannot be added");
            registerModel.SelectedProduct = null;
            registerModel.Lines[0].QuantityText = "0";
            Check(!registerModel.CanRegister, "Registration blocks invalid direct line editing");
            registerModel.Lines[0].QuantityText = "27";
            Check(registerModel.CanRegister && registerModel.TotalQuantity == 27, "Edited line quantity updates the registration total");
            var requestedDateOnly = (PurchaseOrderRegisterViewModel)New(typeof(PurchaseOrderRegisterViewModel), false);
            var requestedDate = DateTime.Today.AddDays(7);
            requestedDateOnly.RequestedReceiptDate = requestedDate;
            var requestedDateForm = (F_HattyuRegister)New(typeof(F_HattyuRegister), requestedDateOnly,
                (Action)(() => { }));
            var requestedDateHost = new Window { Width = 1000, Height = 680, Content = requestedDateForm, ShowInTaskbar = false };
            requestedDateHost.Show();
            Pump();
            var dateOnlyPromptShown = false;
            var dateOnlyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            dateOnlyTimer.Tick += (_, _) =>
            {
                var notice = app.Windows.OfType<F_OrderNotice>().FirstOrDefault();
                if (notice == null) return;
                dateOnlyTimer.Stop();
                dateOnlyPromptShown = true;
                notice.DialogResult = false;
            };
            dateOnlyTimer.Start();
            var dateOnlyCanNavigate = requestedDateForm.TryApproveNavigation();
            dateOnlyTimer.Stop();
            Check(!dateOnlyCanNavigate && dateOnlyPromptShown && requestedDateOnly.RequestedReceiptDate == requestedDate,
                "leaving with requested receipt date alone shows unsaved confirmation and keeps the date");
            requestedDateHost.Close();


            registerModel.RemoveLineCommand.Execute(registerModel.Lines[0]);
            registerModel.UndoRemoveCommand.Execute(null);
            Check(registerModel.Lines.Count == 1 && registerModel.TotalQuantity == 27, "Undo restores the same line and quantity");
            registerModel.Lines[0].QuantityText = "2";
            registerModel.AddLineCommand.Refresh();
            registerModel.SelectedProduct = item with { Id = 2, Code = "1234567890123", Name = "JAN検索商品" };
            registerModel.AddSelectedLine();
            registerModel.RemoveAllLinesCommand.Execute(null);
            Check(registerModel.Lines.Count == 0 && registerModel.CanUndoRemove, "bulk removal clears all draft lines and enables one undo action");
            registerModel.UndoRemoveCommand.Execute(null);
            Check(registerModel.Lines.Count == 2 && registerModel.Lines[0].Product.Id == 1 && registerModel.Lines[1].Product.Id == 2,
                "bulk undo restores every line in its original order");
            registerModel.DetailSearch = "P-0002";
            Check(registerModel.VisibleLineCount == 1 && registerModel.TotalLineCount == 2 && registerModel.TotalQuantity == 3,
                "detail search filters display without changing the order totals");
            registerModel.DetailSearch = "";
            registerModel.SelectedProduct = null;
            registerModel.ProductSearchText = "";
            var register = (F_HattyuRegister)New(typeof(F_HattyuRegister), registerModel, (Action)(() => { }));
            register.Width = 1000; register.Height = 680;
            var registerHost = new Window { Width = 1030, Height = 700, Content = register, ShowInTaskbar = false };
            registerHost.Show();
            Pump();
            var addProduct = Descendants<Button>(register).Single(x => Equals(x.Content, "＋ 商品を追加"));
            var productInput = (ComboBox)register.FindName("ProductInput");
            var productError = (TextBlock)register.FindName("ProductAddError");
            Check(addProduct.IsEnabled && productError.Visibility == Visibility.Collapsed,
                "add stays enabled and the product error is hidden before a click");
            addProduct.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(productError.IsVisible && productError.Text == "商品を選択してください。"
                && Validation.GetHasError(productInput) && registerModel.TotalQuantity == 3,
                "clicking add marks the product field invalid and preserves the details");
            productInput.SetCurrentValue(Selector.SelectedItemProperty, registerModel.AvailableProducts.First());
            Pump();
            Check(productError.Visibility == Visibility.Collapsed && !Validation.GetHasError(productInput),
                "selecting a product clears the inline field error");
            registerModel.QuantityText = "";
            addProduct.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((TextBlock)register.FindName("QuantityAddError")).Text == "発注数量は1以上の整数を入力してください。"
                && registerModel.TotalQuantity == 3, "clicking add with invalid quantity preserves the details");
            var selectedMaker = registerModel.SelectedMaker;
            var existingLine = registerModel.Lines[0];
            var originalLineQuantity = existingLine.QuantityText;
            registerModel.QuantityText = "5";
            productInput.IsDropDownOpen = true;
            addProduct.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            var placeholder = (TextBlock)register.FindName("ProductSearchPlaceholder");
            Check(registerModel.Lines.Count == 2 && registerModel.TotalQuantity == 8 && registerModel.QuantityText == "1"
                && registerModel.SelectedMaker == selectedMaker && productInput.SelectedItem == null
                && productInput.Text == "" && !productInput.IsDropDownOpen && placeholder.IsVisible && addProduct.IsEnabled,
                "adding a reselected product merges its quantity and resets the visible product input");
            addProduct.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(productError.IsVisible && Validation.GetHasError(productInput) && registerModel.TotalQuantity == 8,
                "a second click without selecting a product leaves the quantities unchanged");
            productInput.SetCurrentValue(Selector.SelectedItemProperty, registerModel.AvailableProducts.First());
            Pump();
            Check(!productError.IsVisible && !Validation.GetHasError(productInput),
                "selecting an existing product again clears the field error");
            existingLine.QuantityText = originalLineQuantity;
            registerModel.QuantityText = "1";
            Check(Descendants<DataGrid>(register).Single().IsReadOnly, "Registration entry loads with a controlled line template");
            var entryTitles = Descendants<TextBlock>(register).Where(t => Equals(t.Text, "発注情報") || Equals(t.Text, "発注明細")).ToArray();
            var registerButton = (Button)register.FindName("RegisterButton");
            Check(entryTitles.Length == 2 && entryTitles.All(t => t.IsVisible && t.TranslatePoint(new Point(), register).Y < registerButton.TranslatePoint(new Point(), register).Y)
                && register.FindName("RequestedReceiptDateInput") == null
                && Descendants<QuantityUpDown>(register).Any(), "Purchase information, lines and quantity control appear above the footer");
            Check(Descendants<ComboBox>(register).Count(x => AutomationProperties.GetName(x) == "仕入先") == 1
                && Descendants<ComboBox>(register).All(x => AutomationProperties.GetName(x) != "メーカー"),
                "purchase maker is selected once in the information panel");
            (bool Prompted, string Title, string Message, bool SafeDefault) RunDeletePrompt(Button button, bool? confirm)
            {
                var prompted = false;
                var title = "";
                var message = "";
                var safeDefault = false;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
                timer.Tick += (_, _) =>
                {
                    var notice = app.Windows.OfType<F_OrderNotice>().FirstOrDefault(x => x.IsVisible);
                    if (notice == null) return;
                    timer.Stop();
                    prompted = true;
                    var prompt = (OrderNoticeViewModel)notice.DataContext;
                    title = prompt.Title;
                    message = prompt.Message;
                    var cancel = Descendants<Button>(notice).First(x => Equals(x.Content, "キャンセル"));
                    var delete = Descendants<Button>(notice).First(x => Equals(x.Content, "削除する") || Equals(x.Content, "すべて削除する"));
                    safeDefault = cancel.IsDefault && cancel.IsCancel && !delete.IsDefault
                        && notice.InputBindings.OfType<System.Windows.Input.KeyBinding>()
                            .Any(x => x.Key == System.Windows.Input.Key.Escape);
                    if (confirm.HasValue) notice.DialogResult = confirm.Value;
                    else prompt.CloseCommand.Execute(null);
                };
                timer.Start();
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                timer.Stop();
                Pump();
                return (prompted, title, message, safeDefault);
            }
            var singleDelete = Descendants<Button>(register)
                .First(x => AutomationProperties.GetName(x) == "明細を削除");
            var originalQuantity = registerModel.TotalQuantity;
            var cancelledSingle = RunDeletePrompt(singleDelete, false);
            Check(cancelledSingle.Prompted && cancelledSingle.SafeDefault && cancelledSingle.Title == "明細の削除確認"
                && cancelledSingle.Message.Contains(registerModel.Lines[0].Name)
                && cancelledSingle.Message.Contains(registerModel.Lines[0].Code)
                && registerModel.Lines.Count == 2 && registerModel.TotalQuantity == originalQuantity,
                "single delete cancellation preserves both details and shows actual product information");
            var closedSingle = RunDeletePrompt(singleDelete, null);
            Check(closedSingle.Prompted && registerModel.Lines.Count == 2 && registerModel.TotalQuantity == originalQuantity,
                "closing delete confirmation leaves the form unchanged");
            var confirmedSingle = RunDeletePrompt(singleDelete, true);
            Check(confirmedSingle.Prompted && registerModel.Lines.Count == 1
                && registerModel.TotalQuantity == originalQuantity - 2
                && registerModel.DeletionNotice == "発注明細から削除しました。",
                "confirmed single delete updates details, quantity and inline notice");
            registerModel.UndoRemoveCommand.Execute(null);
            Check(registerModel.Lines.Count == 2 && registerModel.TotalQuantity == originalQuantity
                && !registerModel.HasDeletionNotice, "inline undo restores one deleted detail");
            var bulkDelete = (Button)register.FindName("RemoveAllButton");
            var cancelledBulk = RunDeletePrompt(bulkDelete, false);
            Check(cancelledBulk.Prompted && cancelledBulk.SafeDefault && cancelledBulk.Title == "すべて削除の確認"
                && cancelledBulk.Message.Contains("削除対象：2品目 / 合計数量 3個")
                && registerModel.Lines.Count == 2 && registerModel.TotalQuantity == originalQuantity,
                "bulk delete cancellation preserves details and shows actual totals");
            var confirmedBulk = RunDeletePrompt(bulkDelete, true);
            Check(confirmedBulk.Prompted && registerModel.Lines.Count == 0 && registerModel.TotalQuantity == 0
                && registerModel.DeletionNotice == "発注明細をすべて削除しました。"
                && !bulkDelete.IsEnabled && registerModel.HasUnsavedChanges,
                "confirmed bulk delete updates totals and remains an unsaved change");
            Check(!RunDeletePrompt(bulkDelete, true).Prompted && registerModel.Lines.Count == 0,
                "empty detail list does not open another bulk delete confirmation");
            registerModel.UndoRemoveCommand.Execute(null);
            registerModel.Lines[0].QuantityText = "5";
            Check(registerModel.Lines.Count == 2 && registerModel.TotalQuantity == 6
                && registerModel.CanRegister, "bulk undo restores editable details and recalculates quantity");
            registerModel.RemoveAllLinesCommand.Execute(null);
            registerModel.QuantityText = "12";
            registerModel.OrderDate = DateTime.Today.AddDays(-1);
            Check(registerModel.HasUnsavedChanges && registerModel.Lines.Count == 0,
                "changed form requires confirmation even with zero details");
            bool ApproveNavigation(bool discard)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                timer.Tick += (_, _) =>
                {
                    var notice = app.Windows.OfType<F_OrderNotice>().FirstOrDefault();
                    if (notice == null) return;
                    timer.Stop();
                    notice.DialogResult = discard;
                };
                timer.Start();
                var approved = register.TryApproveNavigation();
                timer.Stop();
                return approved;
            }
            Check(!ApproveNavigation(false) && registerModel.QuantityText == "12"
                && registerModel.OrderDate == DateTime.Today.AddDays(-1) && registerModel.SelectedMaker?.Id == 1,
                "return to input prevents navigation and preserves zero-detail inputs");
            Check(ApproveNavigation(true), "discard permits navigation with zero details");
            registerHost.Close();

            var purchase = new PurchaseOrderDetail(orders[0], Enumerable.Range(1, 44)
                .Select(i => new PurchaseOrderLineRecord(i, i, $"P-{i:0000}", "試験商品", 1, 0, 5, 1)).ToArray())
            {
                Receipts = [new(1, 1, new DateTime(2026, 11, 10), "仕入先", "担当者", 1, 0, 3)]
            };
            var detail = new F_HattyuDetail(purchase) { Owner = host };
            var progress = new PurchaseOrderDetailViewModel(purchase with
            {
                Order = purchase.Order with { WarehouseFlag = 1, OrderedQuantity = 10, ReceivedQuantity = 8 },
                Lines = [new(1, 1, "P-0001", "商品A", 5, 8, 0, 0), new(2, 2, "P-0002", "商品B", 5, 0, 0, 0)]
            }, true);
            progress.LineSearch = "P-0002";
            Check(progress.VisibleLines.Count == 1 && progress.VisibleLines[0].ProductId == 2
                && progress.ReceivingProgress == 50, "line search preserves totals and excess receipts do not cover another product's shortage");
            detail.Show();
            Pump();
            Check(Descendants<DataGrid>(detail).Count(g => g.IsReadOnly) == 2, "Detail displays read-only order lines and linked receipts");
            Check(Descendants<Button>(detail).Any(x => x.IsVisible && Equals(x.Content, "発注書印刷"))
                && !Descendants<Button>(detail).Any(x => x.IsVisible && Equals(x.Content, "発注を確定する")),
                "confirmed details show printing and hide confirmation");
            detail.Close();

            var pending = new PurchaseOrderDetail(Order(2, PurchaseOrderService.HiddenFlag, 5, 0), []);
            var restoreDetail = new F_HattyuDetail(pending) { Owner = host };
            restoreDetail.Show();
            Pump();
            Check(!Descendants<Button>(restoreDetail).Any(x => Equals(x.Content, "発注を復元")),
                "purchase detail leaves restore to history management");
            Check(!Descendants<Button>(restoreDetail).Any(x => x.IsVisible && Equals(x.Content, "発注書印刷"))
                && ((DataGridColumn)restoreDetail.FindName("ReceivedColumn")).Visibility == Visibility.Collapsed,
                "unconfirmed details hide printing and receiving quantities");
            restoreDetail.Close();
            var receivedHidden = pending with { Order = pending.Order with { WarehouseFlag = 1, HasLinkedReceipt = true } };
            Check(!new PurchaseOrderDetailViewModel(receivedHidden, canHide: false, canRestore: true).CanRestore,
                "an already received purchase is outside the pending restore workflow");

            var history = new PurchaseReceiptHistoryWindow(purchase.Receipts) { Owner = host };
            history.Show();
            Pump();
            Check(((DataGrid)history.FindName("ReceiptsGrid")).Items.Count == 1, "History shows the supplied receipt only");
            history.Close();

            var printing = typeof(PurchaseOrderService).Assembly.GetType("SalesManagement_SysDev.PurchaseOrderPrintPreview")!;
            var document = (FixedDocument)printing.GetMethod("CreateDocument", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [purchase])!;
            Check(document.Pages.Count == 3 && document.DocumentPaginator.PageSize.Height > document.DocumentPaginator.PageSize.Width,
                "A4 portrait pagination keeps 44 product rows across three pages");
            var printerPreview = (Window)New(printing, purchase);
            printerPreview.Owner = host;
            printerPreview.Show();
            Pump();
            Check(Descendants<DocumentViewer>(printerPreview).Single().Document is FixedDocument, "Print preview hosts the selected purchase document");
            printerPreview.Close();
            var csv = typeof(PurchaseOrderService).Assembly.GetType("SalesManagement_SysDev.PurchaseOrderCsv")!;
            using var output = new StringWriter();
            csv.GetMethod("Write", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [output, new[] { orders[0] with { MakerName = "=危険,\"名称\"" } }]);
            Check(output.ToString().Contains("\"'=危険,\"\"名称\"\"\"") && output.ToString().Contains(orders[0].Code), "CSV escapes values and exports the supplied rows only");

            var inbound = new WarehouseMovementRecord(WarehouseMovementKind.Inbound, 1, 1, 1, "仕入先", "", null, null,
                "担当者", DateTime.Today, 0, 0, null, 1, 3, "");
            var readOnly = new WarehouseMovementDetailViewModel(new(inbound, []), readOnly: true);
            Check(!readOnly.CanConfirm && !readOnly.CanHide, "Linked history detail cannot mutate inventory or visibility");
        }
        finally { host.Close(); app.Shutdown(); }
    }

    private static Application CreateApplication()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var name in new[] { "Colors", "Typography", "Controls", "IconResources", "Layouts", "Search" , "Issue45Buttons" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"/SalesManagement_SysDev;component/Resources/{name}.xaml", UriKind.Relative) });
        return app;
    }

    private static void ShowSamplePrintPreview()
    {
        var app = CreateApplication();
        AppSession.Employee = new MEmployee { EmId = 1, EmFlag = 0, Po = new MPosition { PoName = "管理者" } };
        var detail = new PurchaseOrderDetail(Order(1, 0, 25, 0) with
        {
            MakerName = "印刷レイアウト確認用",
            ProductLineCount = 25
        }, Enumerable.Range(1, 25).Select(i => new PurchaseOrderLineRecord(i, i, $"P-{i:0000}", $"試験商品 {i}", 1, 0, 0, 0)).ToArray());
        var type = typeof(PurchaseOrderService).Assembly.GetType("SalesManagement_SysDev.PurchaseOrderPrintPreview")!;
        var preview = (Window)New(type, detail);
        preview.Title = "発注書 PDF 出力テスト";
        preview.Closed += (_, _) => app.Shutdown();
        app.Run(preview);
    }

    private static void CheckDemoRegistration(string[] args)
    {
        if (!args.Contains("--demo-database", StringComparer.Ordinal))
            throw new InvalidOperationException("--register-demo requires --demo-database.");
        using var db = new SalesManagementContext();
        db.Database.OpenConnection();
        Check(db.Database.GetDbConnection().Database == "SalesManagement_Demo", "connected to the demo catalog");
        AppSession.Employee = db.MEmployees.Include(x => x.Po).Include(x => x.So).Single(x => x.EmId == 9101);

        var app = CreateApplication();
        var shell = new F_Main();
        shell.Show();
        const BindingFlags instancePrivate = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(F_Main).GetMethod("ShowPurchaseList", instancePrivate)!.Invoke(shell, null);
        typeof(F_Main).GetMethod("OpenPurchaseRegistration_Click", instancePrivate)!
            .Invoke(shell, [shell, new RoutedEventArgs()]);
        var pageHost = (ContentControl)shell.FindName("pageHost");
        var view = (F_HattyuRegister)pageHost.Content;
        var model = (PurchaseOrderRegisterViewModel)view.DataContext;
        WaitFor(() => !model.IsLoading, "load real product catalog");
        var draftStore = PurchaseDraftStore.ForCurrentEmployee();
        var originalDraftCount = draftStore.List().Count;
        var originalOrderCount = db.THattyus.Count();
        var emptyDraft = SaveDraftThroughView(view, app);
        Check(emptyDraft.Form.Lines.Count == 0 && draftStore.List().Count == originalDraftCount + 1
            && db.THattyus.Count() == originalOrderCount,
            "an incomplete purchase saves on the device");
        var add = Descendants<Button>(view).Single(x => Equals(x.Content, "＋ 商品を追加"));
        Check(add.IsEnabled, "add is clickable without product selection");
        var supplier = Descendants<ComboBox>(view).Single(x => AutomationProperties.GetName(x) == "仕入先");
        supplier.SetCurrentValue(Selector.SelectedItemProperty, model.Makers.First());
        Pump();
        var productPicker = Descendants<ComboBox>(view).Single(x => AutomationProperties.GetName(x) == "商品を検索・選択");
        var product = model.AvailableProducts.First();
        productPicker.SetCurrentValue(Selector.SelectedItemProperty, product);
        Pump();
        var navy = (SolidColorBrush)view.FindResource("ThemeOrderEntryNavy");
        Check(add.IsEnabled && ((SolidColorBrush)add.Background).Color == navy.Color
            && model.AddLineGuidance.Contains(product.Name), "selecting a real product activates the navy button and shows guidance");
        Click(add);
        Check(add.IsEnabled && model.SelectedProduct == null && productPicker.Text == ""
            && !productPicker.IsDropDownOpen && model.TotalQuantity == 1,
            "first addition clears the product input and leaves the button enabled");
        Click(add);
        Check(model.TotalQuantity == 1 && Validation.GetHasError(productPicker),
            "adding again without selection shows an error and leaves the quantity unchanged");
        productPicker.SetCurrentValue(Selector.SelectedItemProperty, product);
        Pump();
        model.QuantityText = "5";
        Click(add);
        Check(model.TotalLineCount == 1 && model.TotalQuantity == 6 && model.QuantityText == "1",
            "adding the selected product again raises quantity from 1 to 6");

        model.QuantityText = "3";
        productPicker.SetCurrentValue(Selector.SelectedItemProperty, product);
        Pump();
        var updatedDraft = SaveDraftThroughView(view, app);
        Check(updatedDraft.Id == emptyDraft.Id && updatedDraft.Version != emptyDraft.Version
            && draftStore.List().Count == originalDraftCount + 1, "saving edits updates the same draft");
        try
        {
            draftStore.Save(emptyDraft, emptyDraft.Form);
            Check(false, "stale drafts cannot overwrite newer edits");
        }
        catch (PurchaseDraftException) { Check(true, "stale drafts cannot overwrite newer edits"); }

        Click(Descendants<Button>(view).Single(x => Equals(x.Content, "キャンセル")));
        var draftList = (PurchaseOrderManagementView)((F_Hattyu)pageHost.Content).Content;
        ((MenuItem)draftList.FindName("DraftTab")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var grid = (DataGrid)draftList.FindName("DraftsGrid");
        var draftRow = grid.Items.Cast<PurchaseDraftSnapshot>().Single(x => x.Id == updatedDraft.Id);
        Check(((TextBlock)draftList.FindName("DraftCountText")).Text == $"{originalDraftCount + 1:N0}",
            "the draft tab displays its current count");
        var deleteFixture = draftStore.Save(null, emptyDraft.Form);
        draftList.ShowDrafts();
        DeleteFromDraftList(draftList, deleteFixture, confirm: false);
        Check(draftStore.List().Any(x => x.Id == deleteFixture.Id), "cancelling draft deletion preserves the saved draft");
        DeleteFromDraftList(draftList, deleteFixture, confirm: true);
        Check(draftStore.List().All(x => x.Id != deleteFixture.Id)
            && ((TextBlock)draftList.FindName("DraftCountText")).Text == $"{originalDraftCount + 1:N0}",
            "confirmed draft deletion removes the row and updates the tab count");
        OpenPurchaseRowMenu(grid, grid.Items.Cast<PurchaseDraftSnapshot>().Single(x => x.Id == draftRow.Id))
            .Items.OfType<MenuItem>().Single(x => Equals(x.Header, "下書きを開く"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        view = (F_HattyuRegister)pageHost.Content;
        model = (PurchaseOrderRegisterViewModel)view.DataContext;
        WaitFor(() => !model.IsLoading, "restore the saved purchase draft");
        Pump();
        Check(model.Draft?.Id == updatedDraft.Id && model.SelectedMaker?.Id == product.MakerId
            && model.OrderDate == updatedDraft.Form.OrderDate && model.SelectedProduct?.Id == product.Id
            && model.ProductSearchText == updatedDraft.Form.ProductSearch && model.QuantityText == "3"
            && model.TotalLineCount == 1 && model.TotalQuantity == 6 && !model.CanChangeMaker
            && !model.HasUnsavedChanges, "reopening restores supplier, date, selection, search, quantity and lines");
        add = Descendants<Button>(view).Single(x => Equals(x.Content, "＋ 商品を追加"));
        supplier = (ComboBox)view.FindName("SupplierInput");
        productPicker = (ComboBox)view.FindName("ProductInput");

        var rehearsal = draftStore.Save(null, updatedDraft.Form);
        var pending = draftStore.BeginRegistration(rehearsal, rehearsal.Form);
        Check(PurchaseDraftStore.ForCurrentEmployee().Open(rehearsal.Id).RegistrationPending,
            "an interrupted submission stays marked after reopening the local store");
        try
        {
            draftStore.BeginRegistration(rehearsal, rehearsal.Form);
            Check(false, "the pending draft cannot be submitted again");
        }
        catch (PurchaseDraftException) { Check(true, "the pending draft cannot be submitted again"); }
        // No SQL call was made for this fixture. Simulate a definite rejection and remove it.
        draftStore.Delete(draftStore.FinishRegistration(pending, committed: false)!);
        if (args.Contains("--drafts-only"))
        {
            Click(Descendants<Button>(view).Single(x => Equals(x.Content, "キャンセル")));
            draftStore.Delete(updatedDraft);
            Check(db.THattyus.Count() == originalOrderCount, "saving and deleting drafts does not create official purchase records");
            shell.Close();
            return;
        }

        var register = (Button)view.FindName("RegisterButton");
        Check(register.IsEnabled, "valid demo purchase enables registration");
        var before = db.THattyus.Count();
        var stockBefore = StockQuantities();
        var cancelConfirmation = true;
        var continueRegistration = true;
        var printPreviewOpened = false;
        var registerLocked = false;
        var confirmationCount = 0;
        var completionCount = 0;
        var confirmedFields = new Dictionary<string, string>();
        var completedFields = new Dictionary<string, string>();
        var orderNumber = "";
        var handled = new HashSet<Window>();
        string? error = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        timer.Tick += (_, _) =>
        {
            if (app.Windows.OfType<F_OrderNotice>().FirstOrDefault(x => x.IsVisible) is { } notice && handled.Add(notice))
            {
                error = ((OrderNoticeViewModel)notice.DataContext).Message;
                notice.Close();
            }
            if (app.Windows.OfType<PurchaseRegistrationDialog>().FirstOrDefault(x => x.IsVisible) is not { } dialog) return;
            if (dialog.IsConfirmation && handled.Add(dialog))
            {
                confirmationCount++;
                registerLocked = !register.IsEnabled && !view.TryApproveNavigation();
                confirmedFields = dialog.Fields.ToDictionary(x => x.Key, x => x.Value);
                // An extra click while the dialog is open must not start another registration.
                register.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                InvokeAction(dialog, cancelConfirmation ? "キャンセル" : "この内容で登録する");
            }
            else if (dialog.IsCompletion && handled.Add(dialog))
            {
                completionCount++;
                orderNumber = dialog.OrderNumber;
                completedFields = dialog.Fields.ToDictionary(x => x.Key, x => x.Value);
                if (continueRegistration) InvokeAction(dialog, "発注書を出力");
                else InvokeAction(dialog, "発注一覧へ戻る");
            }
            if (app.Windows.Cast<Window>().FirstOrDefault(x => x.IsVisible && x.GetType().Name == "PurchaseOrderPrintPreview")
                is { } preview && handled.Add(preview))
            {
                printPreviewOpened = true;
                preview.Close();
                InvokeAction(dialog, "続けて新規発注を登録");
            }
        };
        timer.Start();
        try
        {
            Click(register);
            Check(confirmationCount == 1 && completionCount == 0 && registerLocked
                && db.THattyus.Count() == before && model.TotalQuantity == 6 && register.IsEnabled,
                "cancelling the confirmation preserves the purchase without saving or opening another confirmation");
            Check(confirmedFields["仕入先（メーカー）"] == model.SelectedMaker!.Name
                && confirmedFields["発注日"] == model.OrderDate!.Value.ToString("yyyy/MM/dd")
                && confirmedFields["発注担当者"] == model.EmployeeName && confirmedFields["営業所"] == model.OfficeName
                && confirmedFields["合計品目数"] == "1 品目" && confirmedFields["合計数量"] == "6 点",
                "the confirmation shows the actual supplier, date, employee, office and totals");

            cancelConfirmation = false;
            var line = model.Lines[0];
            var staleProduct = line.Product with { Id = int.MaxValue };
            var catalogField = typeof(PurchaseOrderRegisterViewModel).GetField("products", instancePrivate)!;
            var catalog = (IReadOnlyList<PurchaseProductOption>)catalogField.GetValue(model)!;
            catalogField.SetValue(model, catalog.Append(staleProduct).ToArray());
            model.Lines[0] = new PurchaseOrderDraftLine(staleProduct, line.Quantity);
            Click(register);
            WaitFor(() => error != null && !model.IsSaving && register.IsEnabled, "display the registration error");
            Check(completionCount == 0 && db.THattyus.Count() == before && model.TotalQuantity == 6,
                "a rejected registration preserves the draft and does not show completion");
            Check(!draftStore.Open(updatedDraft.Id).RegistrationPending,
                "a definite rejection keeps the saved draft editable");
            catalogField.SetValue(model, catalog);
            model.Lines[0] = line;
            error = null;

            Click(register);
            WaitFor(() => (completionCount == 1 && model.TotalLineCount == 0) || error != null, "save and reset the registration form");
            Check(error == null && printPreviewOpened && ReferenceEquals(pageHost.Content, view)
                && model.QuantityText == "1" && !model.HasUnsavedChanges && !register.IsEnabled,
                "the registered order opens the print preview and continues with a clean registration form: " + error);
            var saved = db.THattyus.AsNoTracking().Include(x => x.THattyuDetails).OrderByDescending(x => x.HaId).First();
            Check(db.THattyus.Count() == before + 1 && orderNumber == PurchaseOrderService.FormatCode(saved.HaId)
                && completedFields["仕入先（メーカー）"] == confirmedFields["仕入先（メーカー）"]
                && completedFields["合計品目数"] == "1 品目" && completedFields["合計数量"] == "6 点"
                && saved.WaWarehouseFlag == 0 && saved.THattyuDetails.Single().HaQuantity == 6,
                $"completion shows saved demo order {orderNumber} with six units and pending confirmation");
            Check(draftStore.List().Count == originalDraftCount && draftStore.List().All(x => x.Id != updatedDraft.Id),
                "successful official registration removes the saved draft");

            supplier.SetCurrentValue(Selector.SelectedItemProperty, model.Makers.First());
            Pump();
            productPicker.SetCurrentValue(Selector.SelectedItemProperty, product);
            Pump();
            Click(add);
            continueRegistration = false;
            Click(register);
            WaitFor(() => pageHost.Content is F_Hattyu || error != null, "return to the purchase list");
            var list = (PurchaseOrderManagementView)((F_Hattyu)pageHost.Content).Content;
            var listModel = (PurchaseOrderManagementViewModel)list.DataContext;
            WaitFor(() => listModel.Rows.Any(x => x.Data.Code == orderNumber), "refresh the saved purchase in the list");
            Check(completionCount == 2 && db.THattyus.Count() == before + 2,
                $"return to list reloads the new demo order {orderNumber} exactly once");
            Check(stockBefore.SequenceEqual(StockQuantities()), "registering purchases leaves actual inventory unchanged");
            if (args.Contains("--confirm-demo"))
            {
                var order = PurchaseOrderService.Load().Orders.Single(x => x.Code == orderNumber);
                var actorId = AppSession.Employee!.EmId;
                Check(order.IsUnconfirmed && !db.TWarehousings.Any(x => x.HaId == order.Id),
                    "the newly registered purchase starts unconfirmed with no receipt");
                var failedSave = new FailReceiptSave();
                var options = new DbContextOptionsBuilder<SalesManagementContext>()
                    .UseSqlServer(db.Database.GetConnectionString()).AddInterceptors(failedSave).Options;
                using (var interrupted = new SalesManagementContext(options))
                {
                    Check(!PurchaseOrderService.ConfirmInContext(interrupted, order.Id, actorId).Succeeded
                        && failedSave.Triggered && !db.TWarehousings.Any(x => x.HaId == order.Id)
                        && db.THattyus.AsNoTracking().Single(x => x.HaId == order.Id).WaWarehouseFlag == 0,
                        "a failed receipt save rolls back both purchase confirmation and receipt creation");
                }
                Check(PurchaseOrderService.Confirm(order.Id, actorId).Succeeded,
                    "confirming the new demo purchase generates a receipt");
                var receipt = db.TWarehousings.AsNoTracking().Include(x => x.TWarehousingDetails).Single(x => x.HaId == order.Id);
                Check(receipt.TWarehousingDetails.Single().PrId == product.Id && receipt.TWarehousingDetails.Single().WaQuantity == 1
                    && WarehousingService.Load().Records.Any(x => x.Id == receipt.WaId && x.ReferenceId == order.Id && x.IsUnconfirmed),
                    "the linked receipt copies the detail and appears as unconfirmed in receiving");
                Check(!PurchaseOrderService.Confirm(order.Id, actorId).Succeeded
                    && db.TWarehousings.Count(x => x.HaId == order.Id) == 1 && stockBefore.SequenceEqual(StockQuantities()),
                    "purchase confirmation is single-use and leaves inventory unchanged");
                Check(WarehousingService.ConfirmShelf(actorId, receipt.WaId).Succeeded
                    && StockQuantities().Sum() == stockBefore.Sum() + 1, "shelving confirmation credits stock once");
                var stockAfter = StockQuantities();
                Check(!WarehousingService.ConfirmShelf(actorId, receipt.WaId).Succeeded
                    && stockAfter.SequenceEqual(StockQuantities()), "repeated shelving confirmation cannot credit stock again");
                Console.WriteLine($"Demo workflow: {orderNumber} / IN-{receipt.WaId:000000}");
            }
        }
        finally { timer.Stop(); }
        shell.Close();

        void DeleteFromDraftList(PurchaseOrderManagementView list, PurchaseDraftSnapshot draft, bool confirm)
        {
            var shown = false;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (_, _) =>
            {
                if (app.Windows.OfType<F_OrderNotice>().FirstOrDefault(x => x.IsVisible) is not { } notice) return;
                shown = ((OrderNoticeViewModel)notice.DataContext).Title == "下書きの削除";
                notice.DialogResult = confirm && shown;
            };
            timer.Start();
            try
            {
                var draftGrid = (DataGrid)list.FindName("DraftsGrid");
                OpenPurchaseRowMenu(draftGrid, draftGrid.Items.Cast<PurchaseDraftSnapshot>().Single(x => x.Id == draft.Id))
                    .Items.OfType<MenuItem>().Single(x => Equals(x.Header, "下書きを削除"))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(shown, "draft deletion prompts for confirmation");
            }
            finally { timer.Stop(); }
        }

        int[] StockQuantities() => db.TStocks.Where(x => x.PrId == product.Id).OrderBy(x => x.StId)
            .Select(x => x.StQuantity).ToArray();

        static void InvokeAction(Window dialog, string label)
        {
            var button = Descendants<Button>(dialog).Single(x => x.IsVisible && Equals(x.Content, label));
            ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
        }

        static PurchaseDraftSnapshot SaveDraftThroughView(F_HattyuRegister view, Application app)
        {
            var title = "";
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (_, _) =>
            {
                if (app.Windows.OfType<F_OrderNotice>().FirstOrDefault(x => x.IsVisible) is not { } notice) return;
                title = ((OrderNoticeViewModel)notice.DataContext).Title;
                notice.Close();
            };
            timer.Start();
            try
            {
                Click(Descendants<Button>(view).Single(x => Equals(x.Content, "下書き保存")));
                WaitFor(() => title.Length > 0, "show the draft save notification");
                Check(title == "下書き保存完了", $"draft save completion notice: {title}");
                return ((PurchaseOrderRegisterViewModel)view.DataContext).Draft!;
            }
            finally { timer.Stop(); }
        }

        static void Click(Button button)
        {
            ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
            Pump();
        }

        static void WaitFor(Func<bool> ready, string step)
        {
            var deadline = DateTime.UtcNow.AddSeconds(25);
            while (!ready() && DateTime.UtcNow < deadline) Pump(100);
            if (!ready()) throw new TimeoutException(step);
        }
    }

    private sealed class FailReceiptSave : SaveChangesInterceptor
    {
        public bool Triggered { get; private set; }
        public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            Triggered = true;
            throw new InvalidOperationException("Simulated failure before committing the receipt transaction.");
        }
    }

    private static void CheckDatabase(int employeeId)
    {
        using var db = new SalesManagementContext();
        AppSession.Employee = db.MEmployees.AsNoTracking().Include(x => x.Po)
            .Single(x => x.EmId == employeeId && x.EmFlag == 0 && x.Po.PoFlag == 0);
        var directory = PurchaseOrderService.Load();
        Check(directory.Orders.Select(order => order.Id).Distinct().Count() == directory.Orders.Count,
            "the live purchase query returns one row per purchase ID");
        var receipts = PurchaseOrderService.LoadReceipts();
        Check(directory.Orders.Count > 0 && receipts.Count > 0, "LocalDB purchase directory and related receipts load through the authorized service");
        var order = directory.Orders.First(x => x.ManagementFlag == 0 && receipts.Any(r => r.OrderId == x.Id));
        var detail = PurchaseOrderService.LoadDetail(order.Id)!;
        Check(detail.Order.ReceiptStatus == order.ReceiptStatus && detail.Order.ReceivedQuantity == order.ReceivedQuantity
            && detail.Receipts.All(r => r.OrderId == order.Id), "List and detail agree using actual associated receipts");
        var line = detail.Lines.First();
        Check(PurchaseOrderService.FindProductOrderIds($"P-{line.ProductId:0000}").Contains(order.Id)
            && PurchaseOrderService.FindProductOrderIds(line.ProductName[..Math.Min(2, line.ProductName.Length)]).Contains(order.Id),
            "SQL finds actual product-code and partial product-name matches");
        Check(PurchaseOrderService.LoadRegistrationCatalog().Makers.All(m => m.Id > 0), "Registration catalog shows allowed supplier records");
    }

    private static object New(Type type, params object[] arguments) =>
        Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, arguments, null)!;

    private static void SetField(object target, string name, object value) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is T item) yield return item;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(parent, index))) yield return child;
    }

    private static void Pump(int wait = 50)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(wait) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void CheckRowActionMenus(PurchaseOrderManagementView view, PurchaseOrderManagementViewModel model, DataGrid grid)
    {
        string[] pending = ["詳細を見る", "発注内容を更新", "発注を確定する", "非表示にする"];
        string[] confirmed = ["詳細を見る", "発注書印刷", "非表示にする"];
        Check(Equals(grid.Columns[^1].Header, "操作") && grid.Columns[^1].Width.Value == 52,
            "official purchase rows use the same action column size as sales orders");

        SelectTab("UnconfirmedTab");
        var first = model.Rows.First();
        var menu = OpenPurchaseRowMenu(grid, first);
        CheckMenu(menu, pending, "unconfirmed purchase");
        CancelRowDialog<F_OrderNotice>(menu, "発注を確定する", dialog =>
            dialog.DataContext is OrderNoticeViewModel notice && notice.Title == "発注の確定確認"
                && notice.Message.Contains(first.Code));
        menu = OpenPurchaseRowMenu(grid, first);
        var next = model.Rows[1];
        Check(ReferenceEquals(menu, OpenPurchaseRowMenu(grid, next)) && ReferenceEquals(menu.DataContext, next)
            && model.Rows.All(row => !row.IsSelected), "opening another row reanchors the only popup without changing checkbox selection");
        menu.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(menu), Environment.TickCount, Key.Escape)
        { RoutedEvent = Keyboard.KeyDownEvent });
        Pump();
        Check(!menu.IsOpen, "Escape closes the purchase row menu");

        menu = OpenPurchaseRowMenu(grid, next);
        SelectTab("ConfirmedTab");
        Check(!menu.IsOpen, "switching tabs closes the row menu");
        var confirmedRow = model.Rows.First();
        menu = OpenPurchaseRowMenu(grid, confirmedRow);
        CheckMenu(menu, confirmed, "confirmed purchase");
        CancelRowDialog<F_HattyuHide>(menu, "非表示にする", dialog =>
            dialog.DataContext is PurchaseOrderHideDialogViewModel hide && hide.Order.Id == confirmedRow.Data.Id);
        Check(model.Rows.Contains(confirmedRow) && model.Rows.All(row => !row.IsSelected),
            "cancelling a row operation preserves the row and checkbox selection");

        SelectTab("AllTab");
        CheckMenu(OpenPurchaseRowMenu(grid, model.Rows.First(row => row.Data.IsUnconfirmed)), pending, "all tab pending row");
        CheckMenu(OpenPurchaseRowMenu(grid, model.Rows.First(row => row.Data.HasLinkedReceipt)), confirmed, "all tab row with a linked receipt");
        CheckMenu(OpenPurchaseRowMenu(grid, model.Rows.First(row => !row.Data.IsUnconfirmed && !row.Data.IsConfirmed)),
            ["詳細を見る", "非表示にする"], "all tab purchase requiring review");

        SelectTab("DraftTab");
        var draftGrid = (DataGrid)view.FindName("DraftsGrid");
        var savedDrafts = draftGrid.ItemsSource;
        var form = new PurchaseDraftForm(null, null, "", null, "", "1", []);
        var draft = new PurchaseDraftSnapshot(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.Now, form);
        var unresolved = draft with { Id = Guid.NewGuid(), RegistrationPending = true };
        draftGrid.ItemsSource = new[] { draft, unresolved };
        try
        {
            var draftMenu = OpenPurchaseRowMenu(draftGrid, draft);
            CheckMenu(draftMenu, ["下書きを開く", "下書きを削除"], "purchase draft");
            CancelRowDialog<F_OrderNotice>(draftMenu, "下書きを削除", dialog =>
                dialog.DataContext is OrderNoticeViewModel { Title: "下書きの削除" });
            Check(draftGrid.Items.Count == 2, "cancelling draft deletion preserves the row");
            var unresolvedMenu = OpenPurchaseRowMenu(draftGrid, unresolved);
            Check(!unresolvedMenu.Items.OfType<MenuItem>().Last().IsEnabled,
                "drafts with an unknown registration result retain the deletion restriction");
        }
        finally
        {
            draftGrid.ItemsSource = savedDrafts;
            SelectTab("AllTab");
        }

        void SelectTab(string name)
        {
            ((MenuItem)view.FindName(name)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
        }

        static void CheckMenu(ContextMenu menu, string[] labels, string name)
        {
            var items = menu.Items.OfType<MenuItem>().Where(item => item.IsVisible).ToArray();
            Check(items.Select(item => item.Header).SequenceEqual(labels)
                && items.All(item => item.Height == 38 && item.Icon is Geometry)
                && menu.Items.OfType<Separator>().Single().IsVisible
                && items[^1].Foreground is SolidColorBrush red && red.Color == Color.FromRgb(220, 38, 38),
                $"{name} shows the expected actions, icons and destructive separator");
        }

        static void CancelRowDialog<T>(ContextMenu menu, string action, Func<T, bool> verify) where T : Window
        {
            var expectedDialog = false;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (_, _) =>
            {
                if (Application.Current.Windows.Cast<Window>().FirstOrDefault(x => x.IsVisible && x.Owner != null) is not { } dialog)
                    return;
                expectedDialog = dialog is T target && verify(target);
                dialog.DialogResult = false;
            };
            timer.Start();
            try
            {
                menu.Items.OfType<MenuItem>().Single(x => Equals(x.Header, action))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            finally { timer.Stop(); }
            Check(expectedDialog && !menu.IsOpen, $"{action} closes the menu and opens the existing confirmation for the clicked row");
        }
    }

    private static ContextMenu OpenPurchaseRowMenu(DataGrid grid, object item)
    {
        grid.ScrollIntoView(item, grid.Columns[^1]);
        grid.UpdateLayout();
        Pump();
        var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(item);
        var button = Descendants<Button>(row).Single(control => Equals(control.Content, "⋯"));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        if (button.ContextMenu is not { IsOpen: true, Placement: PlacementMode.Custom } menu
            || !ReferenceEquals(menu.DataContext, item) || !ReferenceEquals(menu.PlacementTarget, button))
            throw new InvalidOperationException("The purchase menu did not open on the requested row.");
        return menu;
    }

    private static PurchaseOrderRecord Order(int id, int flag, int ordered, int received) =>
        new(id, new DateTime(2026, 10, 20), 1, "メーカー", 10, "物流担当者", flag, null, 1, ordered, received) { WarehouseFlag = received == 0 ? 0 : 1 };

    private static MEmployee Employee(string role) => new()
    {
        EmId = 10,
        EmName = "物流担当者",
        EmFlag = 0,
        Po = new MPosition { PoName = role, PoFlag = 0 }
    };

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + name);
        checks++;
        Console.WriteLine("PASS " + name);
    }
}
