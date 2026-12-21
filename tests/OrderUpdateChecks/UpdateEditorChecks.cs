using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckUpdateEditor()
    {
        SetRole("管理者");
        var original = Sample();
        var source = new UpdateEditorSource();
        var navigation = OrderDraftNavigationChoice.ContinueEditing;
        var prompts = 0;
        var savedId = 0;
        var allowDelete = false;
        using var vm = new OrderRegistrationViewModel(() => { }, () => { prompts++; return navigation; }, source,
            orderToUpdate: original, updated: id => savedId = id, confirmDeleteAll: () => true, confirmDeleteProduct: _ => allowDelete);
        vm.Load();
        Check(vm.IsUpdate && vm.EditingOrderNumber == "ORD-000165" && vm.SelectedOffice?.SoId == 1
            && vm.SelectedClient?.ClId == 1 && vm.OrderDate == original.OrderDate && vm.DeliveryDate == original.DeliveryDate
            && vm.Lines.Count == 2 && vm.Lines[0].SourceDetailId == 1, "update preloads the selected order and detail identities");
        Check(!vm.HasUnsavedChanges && !vm.HasOrderChanges && !vm.CanRegister && !vm.SaveDraftCommand.CanExecute(null)
            && vm.Subtotal == 4936 && vm.Total == 5430, "unchanged update preserves saved prices and disables save/draft creation");
        Check(WaitFor(vm.TryApproveCloseAsync()) && prompts == 0, "unchanged update leaves without a prompt");
        vm.Lines[0].Quantity = 3;
        Check(vm.CanRegister && vm.Subtotal == 6170 && vm.Tax == 617 && vm.Total == 6787,
            "update quantity changes immediately recalculate amounts and enable save");
        Check(!WaitFor(vm.TryApproveCloseAsync()) && prompts == 1 && vm.Lines[0].Quantity == 3,
            "unsaved update cancellation retains all edits");
        navigation = OrderDraftNavigationChoice.DiscardAndLeave;
        Check(WaitFor(vm.TryApproveCloseAsync()) && prompts == 2, "unsaved update can explicitly discard changes");
        vm.Lines[0].QuantityText = "";
        Check(!vm.CanRegister, "invalid update quantity disables save");
        vm.Lines[0].Quantity = 2;
        Check(!vm.HasOrderChanges && !vm.CanRegister, "restoring original quantities clears the persisted change flag");
        vm.SetDateInputText(true, "bad date");
        Check(!vm.CanRegister && vm.DateInputError.Length > 0, "invalid update date blocks save");
        vm.DeliveryDate = original.DeliveryDate!.Value.AddDays(1);
        vm.Remarks = new string('あ', 51);
        Check(!vm.CanRegister, "overlength update remarks block save");
        vm.Remarks = "変更後の備考";
        vm.DetailSearch = "0002";
        Check(vm.VisibleLines.Single().ProductId == 2 && vm.Lines.Count == 2 && vm.Subtotal == 4936,
            "detail search filters visible rows without changing totals or persisted details");
        vm.DetailSearch = "";
        vm.RemoveLineCommand.Execute(vm.Lines[0]);
        Check(vm.Lines.Count == 2 && !vm.HasUndo && vm.Subtotal == 4936,
            "cancelled individual deletion preserves lines, totals and undo history");
        allowDelete = true;
        vm.RemoveLineCommand.Execute(vm.Lines[0]);
        Check(vm.HasOrderChanges && vm.HasUndo && vm.Lines.Count == 1, "update individual deletion is reversible");
        vm.UndoRemoveLineCommand.Execute(null);
        Check(vm.Lines[0].SourceDetailId == 1 && vm.Lines.Count == 2, "update undo retains detail identities");
        vm.RemoveAllLinesCommand.Execute(null);
        Check(vm.Lines.Count == 0 && !vm.CanRegister && vm.HasUndo, "empty update cannot save after deleting all products");
        vm.UndoRemoveLineCommand.Execute(null);
        vm.SelectedClient = source.LoadClients(1)[1];
        vm.SelectedProduct = source.LoadProducts()[2];
        vm.Quantity = "4";
        vm.AddLineCommand.Execute(null);
        Check(vm.SelectedClient?.ClId == 2 && vm.Lines.Count == 3 && vm.Lines[2].SourceDetailId == null
            && vm.CanRegister, "customer change and product addition use existing lookup and stock warning behavior");

        var view = new F_OrderRegistration(() => { }, () => OrderDraftNavigationChoice.ContinueEditing, orderToUpdate: original)
            { DataContext = vm };
        var root = (FrameworkElement)view.Content; view.Content = null;
        var host = new Window { Content = root, DataContext = vm, Width = 1224, Height = 626,
            Left = -30000, Top = -30000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
        host.Show(); host.UpdateLayout(); FlushBindings();
        var deleteApproved = true;
        InteractWithModal(host, () => deleteApproved = F_OrderNotice.ConfirmDeleteProduct(host, vm.Lines[0]), modal =>
        {
            var notice = (OrderNoticeViewModel)modal.DataContext;
            Check(notice.Title == "商品を削除しますか？" && notice.Message.Contains($"『{vm.Lines[0].ProductName}』")
                && notice.Message.Contains("数量：2 個") && notice.Message.Contains("¥2,468")
                && notice.IsDeleteAllPrompt && notice.ConfirmLabel == "削除する" && notice.CancelLabel == "キャンセル",
                "individual deletion reuses bulk deletion design with selected product, quantity and subtotal");
            notice.CancelCommand.Execute(null);
        });
        Check(!deleteApproved && vm.Lines.Count == 3, "individual deletion dialog cancel does not alter the order");
        InteractWithModal(host, () => deleteApproved = F_OrderNotice.ConfirmDeleteProduct(host, vm.Lines[0]), modal =>
            ((OrderNoticeViewModel)modal.DataContext).ConfirmCommand.Execute(null));
        Check(deleteApproved, "individual deletion dialog explicitly approves removal");
        Check(((Button)view.FindName("SaveDraftButton")).Visibility == Visibility.Collapsed
            && ((Button)view.FindName("RegisterButton")).Content.ToString() == "変更を保存"
            && ((DataGrid)view.FindName("OrderItemsGrid")).Columns[0].Visibility == Visibility.Visible,
            "update shares entry components while exposing update-only controls");
        foreach (var (width, height) in new[] { (1224, 626), (1310, 674), (1864, 986), (800, 450) })
        {
            host.Width = width; host.Height = height; host.UpdateLayout(); FlushBindings();
            var footer = (FrameworkElement)view.FindName("RegistrationFooter");
            var button = (Button)view.FindName("RegisterButton");
            var bounds = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
            Check(bounds.Bottom <= root.ActualHeight + 1 && bounds.Right <= root.ActualWidth + 1
                && footer.ActualHeight >= button.ActualHeight, $"update save remains accessible at {width}x{height}");
            Render(root, $"update-{width}x{height}");
        }
        vm.RegisterCommand.Execute(null);
        vm.RegisterCommand.Execute(null);
        Check(vm.IsBusy && !vm.RegisterCommand.CanExecute(null) && !WaitFor(vm.TryApproveCloseAsync())
            && source.RegisterCalls == 0, "pending update blocks duplicate submission and navigation without registration");
        source.Completion.Set();
        for (var i = 0; i < 200 && vm.IsBusy; i++) Wait(Task.Delay(10));
        Check(source.UpdateCalls == 1 && savedId == original.OrderId && vm.IsSuccess && !vm.HasUnsavedChanges
            && !vm.RegisterCommand.CanExecute(null) && !vm.IsCompletionDialogVisible
            && source.SavedDetails!.First().DetailId == 1, "successful update refresh callback uses original ID exactly once");
        host.Close(); view.Dispose();

        var failedSource = new UpdateEditorSource { Fail = true }; failedSource.Completion.Set();
        using var failed = new OrderRegistrationViewModel(() => { }, source: failedSource, orderToUpdate: original);
        failed.Load(); failed.Remarks = "再試行の内容"; failed.RegisterCommand.Execute(null);
        for (var i = 0; i < 200 && failed.IsBusy; i++) Wait(Task.Delay(10));
        Check(!failed.IsSuccess && failed.CanRegister && failed.Remarks == "再試行の内容" && failed.Feedback.Length > 0,
            "update failure preserves input and permits retry");

        var historical = new OrderDetailSnapshot { OrderId = 1, OfficeId = 1, CustomerId = 1, EmployeeId = 1,
            OrderDate = DateTime.Today, Lines = [new OrderDetailLine { DetailId = 1, ProductId = 1, Quantity = 3, UnitPrice = 33, Subtotal = 100 }] };
        using var legacy = new OrderRegistrationViewModel(() => { }, source: new UpdateEditorSource(), orderToUpdate: historical);
        legacy.Load(); legacy.Remarks = "備考のみ";
        Check(legacy.DeliveryDate == null && legacy.Subtotal == 100 && legacy.CanRegister,
            "legacy missing delivery date and non-divisible stored amounts survive header-only edits");
        legacy.Lines[0].Quantity = 4;
        Check(legacy.Subtotal == 132, "changed historical quantity uses the existing rounded unit price");
    }

    private sealed class UpdateEditorSource : IOrderRegistrationDataSource
    {
        public ManualResetEventSlim Completion { get; } = new(false);
        public int UpdateCalls, RegisterCalls;
        public bool Fail;
        public IReadOnlyCollection<OrderDetailUpdate>? SavedDetails;
        public IReadOnlyList<MSalesOffice> LoadOffices() => [new() { SoId = 1, SoName = "北大阪営業所" }];
        public IReadOnlyList<MClient> LoadClients(int officeId) => [new() { ClId = 1, ClName = "INATUGI", SoId = officeId }, new() { ClId = 2, ClName = "変更先顧客", SoId = officeId }];
        public IReadOnlyList<RegistrationProduct> LoadProducts() => Enumerable.Range(1, 3).Select(id => new RegistrationProduct
        { PrId = id, ProductCode = $"PR-{id:0000}", ProductName = $"業務用ワイヤレスキーボード {id}", UnitPrice = 2000, Stock = 0 }).ToArray();
        public bool Update(OrderDetailSnapshot original, int employeeId, int customerId, DateTime orderDate,
            DateTime? deliveryDate, string remarks, IReadOnlyCollection<OrderDetailUpdate> details, out string message)
        {
            Interlocked.Increment(ref UpdateCalls); SavedDetails = details;
            Completion.Wait(TimeSpan.FromSeconds(10)); message = Fail ? "検証用の保存失敗" : "保存しました。"; return !Fail;
        }
        public bool Register(int employeeId, int customerId, int officeId, DateTime orderDate, DateTime deliveryDate,
            string remarks, IReadOnlyCollection<OrderDetailUpdate> details, out int orderId, out string message)
        { RegisterCalls++; throw new InvalidOperationException("Update must never create an order."); }
        public OrderDetailSnapshot? LoadRegisteredOrder(int orderId) => null;
        public void Dispose() => Completion.Dispose();
    }

    private static OrderDetailSnapshot UpdateSnapshot(SalesManagementContext db, int id)
    {
        var order = db.TOrders.AsNoTracking().Include(order => order.TOrderDetails).Single(order => order.OrId == id);
        return new OrderDetailSnapshot { OrderId = id, CustomerId = order.ClId, OfficeId = order.SoId,
            EmployeeId = order.EmId, OrderDate = order.OrDate, DeliveryDate = order.OrDeliveryDate,
            CustomerContact = order.ClCharge, HiddenReason = order.OrHidden, StateFlag = order.OrStateFlag ?? 0,
            ManagementFlag = order.OrFlag, Lines = order.TOrderDetails.Where(line => line.OrQuantity != 0 || line.OrTotalPrice != 0)
                .OrderBy(line => line.OrDetailId).Select(line => new OrderDetailLine { DetailId = line.OrDetailId,
                    ProductId = line.PrId, Quantity = line.OrQuantity, Subtotal = line.OrTotalPrice,
                    UnitPrice = decimal.Round(line.OrTotalPrice / line.OrQuantity, 0) }).ToList() };
    }

    private static void CheckUpdateDatabase()
    {
        using var configuration = new SalesManagementContext();
        var catalog = "SalesManagement_OrderUpdateChecks_" + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder(configuration.Database.GetDbConnection().ConnectionString) { InitialCatalog = catalog };
        if (Environment.GetEnvironmentVariable("ORDER_UPDATE_TEST_SERVER") is { Length: > 0 } server) connection.DataSource = server;
        testConnection = connection.ConnectionString;
        var created = false;
        try
        {
            int id;
            using (var db = TestContext())
            {
                db.Database.EnsureCreated(); created = true; OperationHistoryFixture.Apply(db); Seed(db);
                AppSession.Employee = db.MEmployees.Include(employee => employee.Po).Include(employee => employee.So).Single();
                var existing = db.TOrders.Include(order => order.TOrderDetails).Single();
                var product = db.MProducts.Single();
                var order = new TOrder { ClId = existing.ClId, SoId = existing.SoId, EmId = 1, OrDate = DateTime.Today,
                    TOrderDetails = [new TOrderDetail { PrId = product.PrId, OrQuantity = 3, OrTotalPrice = 100 },
                        new TOrderDetail { PrId = product.PrId, OrQuantity = 2, OrTotalPrice = 60 }] };
                db.TOrders.Add(order); db.SaveChanges(); id = order.OrId;
            }
            OrderDetailSnapshot original;
            using (var db = TestContext()) original = UpdateSnapshot(db, id);
            OrderDetailUpdate[] Edits(OrderDetailSnapshot snapshot) => snapshot.Lines.Select(line => new OrderDetailUpdate(line.DetailId, line.ProductId, line.Quantity, line.UnitPrice)).ToArray();
            bool Save(SalesManagementContext db, OrderDetailSnapshot snapshot, IReadOnlyCollection<OrderDetailUpdate>? edits = null, string? note = "更新メモ") =>
                BusinessService.UpdateOrderCore(db, id, 1, snapshot.CustomerId, snapshot.OfficeId, snapshot.EmployeeId,
                    snapshot.OrderDate, snapshot.DeliveryDate, snapshot.StateFlag, snapshot.ManagementFlag, snapshot.HiddenReason,
                    note, edits ?? Edits(snapshot), snapshot, out _);
            using (var db = TestContext())
                Check(!Save(db, original, note: null) && db.OrderOperationHistories.Count() == 0, "database no-op update produces no audit or duplicate order");
            using (var db = TestContext())
            {
                Check(!Save(db, original, [Edits(original)[0], Edits(original)[0]]), "database rejects duplicate detail identities");
                Check(!Save(db, original, [new OrderDetailUpdate(null, original.Lines[0].ProductId, 1, 1)]),
                    "database rejects a forged current price for a new product");
            }
            SetRole("物流");
            using (var db = TestContext()) Check(!Save(db, original), "database rejects unauthorized update role");
            using (var db = TestContext()) AppSession.Employee = db.MEmployees.Include(employee => employee.Po).Include(employee => employee.So).Single();
            using (var db = TestContext())
            {
                var actor = db.MEmployees.Include(employee => employee.Po).Include(employee => employee.So).Single();
                actor.Po.PoName = "営業"; db.SaveChanges(); AppSession.Employee = actor;
            }
            using (var db = TestContext()) Check(!Save(db, original), "database rejects sales updates outside the assigned office");
            using (var db = TestContext())
            {
                var actor = db.MEmployees.Include(employee => employee.Po).Include(employee => employee.So).Single();
                actor.Po.PoName = "管理者"; db.SaveChanges(); AppSession.Employee = actor;
            }
            using (var db = TestContext())
                Check(Save(db, original), "database header-only update succeeds across offices for administrator");
            using (var db = TestContext())
            {
                Check(db.TOrders.Count() == 2 && db.TOrderDetails.Single(line => line.OrDetailId == original.Lines[0].DetailId).OrTotalPrice == 100
                    && db.TOrders.Single(order => order.OrId == id).EmId == original.EmployeeId && db.TStocks.Single().StQuantity == 50
                    && db.OrderOperationHistories.Count(history => history.OrderId == id && history.Operation == OrderHistoryOperations.Updated) == 1,
                    "database update preserves ID, historical amounts, assigned employee and stock with an audit entry");
            }
            using (var db = TestContext()) Check(!Save(db, original), "database stale editor and repeated request are rejected");
            using (var db = TestContext()) original = UpdateSnapshot(db, id);
            var edits = new[] { Edits(original)[0] with { Quantity = 4 }, new OrderDetailUpdate(null, original.Lines[0].ProductId, 1, 9999) };
            using (var db = TestContext()) Check(Save(db, original, edits, "商品変更"), "database updates quantities and adds/removes detail rows");
            using (var db = TestContext())
            {
                Check(db.TOrderDetails.Single(line => line.OrDetailId == original.Lines[1].DetailId).OrQuantity == 0
                    && db.TOrderDetails.Single(line => line.OrDetailId == original.Lines[0].DetailId).OrTotalPrice == 132
                    && db.TOrderDetails.Count(line => line.OrId == id) == 3 && db.TStocks.Single().StQuantity == 50,
                    "database retains removed transaction rows without changing stock");
                original = UpdateSnapshot(db, id);
                db.Database.ExecuteSqlRaw("CREATE TRIGGER dbo.OrderUpdateCheckReject ON dbo.T_OrderOperationHistory INSTEAD OF INSERT AS THROW 51000, 'Rollback check', 1;");
            }
            using (var db = TestContext()) Check(!Save(db, original, note: "保存失敗"), "database simulated audit failure rejects the update");
            using (var db = TestContext())
            {
                Check(db.TOrders.Single(order => order.OrId == id).ClCharge == "商品変更" && db.OrderOperationHistories.Count() == 2,
                    "database rolls back order changes and audit together");
                db.Database.ExecuteSqlRaw("DROP TRIGGER dbo.OrderUpdateCheckReject;");
            }
            var concurrent = Enumerable.Range(1, 2).Select(index => Task.Run(() =>
            {
                using var db = TestContext(); return Save(db, original, note: "同時更新" + index);
            })).ToArray();
            Task.WaitAll(concurrent);
            Check(concurrent.Count(task => task.Result) == 1, "database serializes concurrent saves and rejects the stale editor");
            using (var db = TestContext())
            {
                Check(db.OrderOperationHistories.Count() == 3 && db.TOrders.Count() == 2 && db.TStocks.Single().StQuantity == 50,
                    "database concurrent update records one audit without creating another order or stock movement");
            }
            CheckUpdateWorkspace(id);
            using (var db = TestContext())
            {
                Check(BusinessService.HideOrderCore(db, id, 1, "更新後の非表示を検証", out var message),
                    "updated order retains the existing reason-required hide workflow: " + message);
            }
            using (var db = TestContext()) Check(!Save(db, original), "database rejects an order hidden while editing");
            using (var db = TestContext())
            {
                var order = db.TOrders.Single(order => order.OrId == id); order.OrFlag = 0; order.OrHidden = null; db.SaveChanges();
            }
            using (var db = TestContext())
            {
                Check(BusinessService.ConfirmOrderCore(db, id, 1, out var message),
                    "updated order retains the existing confirmation workflow: " + message);
                Check(db.TChumonDetails.Where(line => line.Ch.OrId == id).Sum(line => line.ChQuantity) == 5
                    && db.TStocks.Single().StQuantity == 50,
                    "confirmation carries updated quantities to the linked order without changing stock");
            }
            using (var db = TestContext()) Check(!Save(db, original), "database rejects an order confirmed while editing");
        }
        finally
        {
            if (!catalog.StartsWith("SalesManagement_OrderUpdateChecks_", StringComparison.Ordinal) || connection.InitialCatalog != catalog)
                throw new InvalidOperationException("Unsafe cleanup target");
            if (created) { using var db = TestContext(); db.Database.EnsureDeleted(); Console.WriteLine("Disposable update database removed: " + catalog); }
            SetRole("管理者");
        }
    }

    private static void CheckUpdateWorkspace(int orderId)
    {
        const string variable = "SALESMANAGEMENT_CONNECTION_STRING";
        var previous = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, testConnection);
        F_Main? shell = null;
        try
        {
            shell = NewOrderListShell(); shell.Show();
            using var source = new OrderRegistrationDataSource();
            var snapshot = source.LoadRegisteredOrder(orderId)!;
            InteractWithModal(shell, () => new F_OrderDetail(snapshot, shell).ShowDialog(), modal =>
            {
                Check(modal is F_OrderDetail && ((OrderDetailViewModel)modal.DataContext).CanUpdate,
                    "actual selected order detail exposes the authorized update action");
                ((OrderDetailViewModel)modal.DataContext).UpdateCommand.Execute(null);
            });
            var page = (ContentControl)shell.FindName("pageHost");
            WaitUntil(() => page.Content is F_OrderRegistration);
            var view = (F_OrderRegistration)page.Content;
            var editor = (OrderRegistrationViewModel)view.DataContext;
            Check(shell.Title == "受注更新" && editor.IsUpdate && editor.EditingOrderNumber == $"ORD-{orderId:000000}"
                && editor.Lines.Count == snapshot.Lines.Count && !editor.HasUnsavedChanges,
                "actual title-bar update opens the shared shell page preloaded with the selected order");
            editor.Remarks = "画面から変更を保存";
            InteractWithModal(shell, () => editor.CloseCommand.Execute(null), modal =>
                ((OrderNoticeViewModel)modal.DataContext).CancelCommand.Execute(null));
            Check(ReferenceEquals(page.Content, view) && editor.HasUnsavedChanges,
                "actual update cancel route confirms unsaved edits and retains the page when cancelled");
            var reopened = false;
            Exception? modalError = null;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            timer.Tick += (_, _) =>
            {
                var modal = shell.OwnedWindows.Cast<Window>().FirstOrDefault(window => window.IsVisible);
                if (modal is F_OrderNotice notice) ((OrderNoticeViewModel)notice.DataContext).ConfirmCommand.Execute(null);
                else if (modal is F_OrderDetail detail)
                {
                    try
                    {
                        Check(((OrderDetailViewModel)detail.DataContext).Remarks == "画面から変更を保存",
                            "successful update reopens fresh detail data");
                        reopened = true;
                    }
                    catch (Exception exception) { modalError = exception; reopened = true; }
                    detail.Close();
                }
            };
            timer.Start();
            try { editor.RegisterCommand.Execute(null); WaitUntil(() => reopened); }
            finally { timer.Stop(); }
            if (modalError != null) throw modalError;
            Check(shell.IsOrderWorkspaceActive && editor.IsSuccess, "successful update returns to and refreshes the order list");
            var list = (OrderManagementViewModel)Descendants<Grid>((FrameworkElement)page.Content)
                .Single(grid => grid.Name == "orderRoot").DataContext;
            WaitUntil(() => !list.IsLoading && list.Rows.Any(row => row.OrderId == orderId));
            using var db = TestContext();
            Check(db.TOrders.Count() == 2 && db.TOrders.Single(order => order.OrId == orderId).ClCharge == "画面から変更を保存"
                && db.OrderOperationHistories.Count() == 4 && db.TStocks.Single().StQuantity == 50,
                "actual update screen saves the same order once and refreshes its list without stock changes");
        }
        finally
        {
            shell?.Close();
            Environment.SetEnvironmentVariable(variable, previous);
        }
    }
}
