using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static Window CreateInventoryDetail(InventoryRowData row, Window host, IReadOnlyList<InventoryMovementHistoryRow>? history = null) =>
        (Window)Create(typeof(InventoryManagementView).Assembly.GetType("SalesManagement_SysDev.InventoryDetailDialog")!, row, host,
            (Func<int, CancellationToken, Task<InventoryRowData?>>)((_, _) => Task.FromResult<InventoryRowData?>(row)),
            (Func<int, CancellationToken, Task<IReadOnlyList<InventoryMovementHistoryRow>>>)((_, _) => Task.FromResult(history ?? (IReadOnlyList<InventoryMovementHistoryRow>)[])));

    private static IReadOnlyList<InventoryMovementHistoryRow> SampleMovements(InventoryRowData row) => Enumerable.Range(1, 5)
        .Select(index => new InventoryMovementHistoryRow(index, row.ProductId, row.ProductName,
            new DateTimeOffset(2027, 1, 10, 14, 30, 0, TimeSpan.FromHours(9)).AddDays(-index),
            index % 2 == 0 ? "入庫" : "在庫調整", index % 2 == 0 ? 10 : -2, 60 + index, "在庫調整", "取引拠点ID: 4")).ToArray();

    private static void CheckInventoryDetailLevels(Window host, InventoryRowData original)
    {
        var type = typeof(InventoryManagementView).Assembly.GetType("SalesManagement_SysDev.InventoryDetailPresentation")!;
        foreach (var (quantity, safety, shortage) in new (long?, int?, string)[]
        { (15, 10, ""), (5, 10, "5個不足"), (0, 10, "10個不足"), (0, 0, ""), (null, 10, ""), (10, null, ""), (-1, 10, ""), (long.MaxValue, 1, "") })
        {
            var presentation = Create(type, original with { Quantity = quantity, SafetyStock = safety }, new RelayCommand(() => { }));
            Check((string)type.GetProperty("ShortageText")!.GetValue(presentation)! == shortage,
                $"detail shortage uses only trusted stock: quantity={quantity}, safety={safety}");
        }
        foreach (var row in new[] { original with { Quantity = 15, SafetyStock = 10 }, original with { Quantity = 5, SafetyStock = 10 },
            original with { Quantity = 0, SafetyStock = 10 }, original with { StockId = null, Quantity = null, SafetyStock = 10 } })
        {
            var detail = CreateInventoryDetail(row, host, SampleMovements(row));
            detail.Show(); detail.UpdateLayout();
            Check(!Descendants(detail).OfType<TextBox>().Any() && !Descendants(detail).OfType<ProgressBar>().Any(),
                "inventory detail has no editing inputs, percentages or progress bar");
            var table = (DataGrid)detail.FindName("MovementsGrid");
            Check(table.Items.Count == 5 && table.IsReadOnly && table.RowHeight == 34,
                "detail presents five recent movements with the common read-only table style");
            Check(!Descendants(table).OfType<Button>().Any(button => button.Command != null && button.DataContext is InventoryMovementHistoryRow), "movements without supported document references have no generated document links");
            var information = (Expander)detail.FindName("ProductInformation");
            Check(!information.IsExpanded, "product and management information starts collapsed");
            information.IsExpanded = true; detail.UpdateLayout();
            Check(information.IsExpanded, "product information can expand without enabling editing");
            if (row.Condition == InventoryCondition.Normal)
            {
                var contentScroll = Descendants(detail).OfType<ScrollViewer>().First();
                contentScroll.ScrollToBottom(); detail.UpdateLayout();
                SavePreview(detail, "inventory-detail-expanded");
                contentScroll.ScrollToTop();
            }
            information.IsExpanded = false;
            foreach (var width in new[] { 650d, 930d })
            {
                detail.Width = width; detail.Height = 550; detail.UpdateLayout();
                foreach (var name in new[] { "HideInventoryButton", "CloseInventoryButton", "UpdateInventoryButton" })
                {
                    var button = (Button)detail.FindName(name);
                    var at = button.TransformToAncestor(detail).Transform(new Point());
                    Check(at.X >= 0 && at.X + button.ActualWidth <= detail.ActualWidth + 1
                        && at.Y + button.ActualHeight <= detail.ActualHeight + 1, $"{name} remains inside the fixed footer at width {width}");
                }
            }
            detail.Width = 930; detail.Height = 620; detail.UpdateLayout();
            SavePreview(detail, "inventory-detail-" + row.Condition);
            detail.Close();
        }
        var empty = CreateInventoryDetail(original, host);
        empty.Show(); empty.UpdateLayout();
        Check(Descendants(empty).OfType<TextBlock>().Any(text => text.Text == "在庫移動履歴はありません" && text.IsVisible),
            "empty movement history has an explicit message");
        empty.Close();
        CheckInventoryDetailActions(host, original);
    }

    private static void CheckInventoryDetailActions(Window host, InventoryRowData original)
    {
        var type = typeof(InventoryManagementView).Assembly.GetType("SalesManagement_SysDev.InventoryDetailDialog")!;
        var snapshot = original;
        int refreshes = 0;
        var detail = (Window)Create(type, original, host,
            (Func<int, CancellationToken, Task<InventoryRowData?>>)((_, _) => Task.FromResult<InventoryRowData?>(snapshot)),
            (Func<int, CancellationToken, Task<IReadOnlyList<InventoryMovementHistoryRow>>>)((_, _) => Task.FromResult(SampleMovements(snapshot))));
        type.GetProperty("RefreshListAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(detail,
            (Func<bool, Task>)(_ => { refreshes++; return Task.CompletedTask; }));
        detail.Show(); detail.UpdateLayout();
        int historyProduct = 0;
        type.GetProperty("ShowHistory", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(detail,
            (Action<Window, int>)((_, id) => historyProduct = id));
        ((Button)detail.FindName("AllMovementsButton")).Command.Execute(null);
        Check(historyProduct == original.ProductId, "all-history navigation passes the selected product to the existing history viewer");
        var historyType = typeof(InventoryManagementView).Assembly.GetType("SalesManagement_SysDev.BusinessHistoryWindow")!;
        var historyWindow = (Window)Create(historyType, host, "在庫管理", true, null, (int?)original.ProductId);
        var search = (TextBox)historyType.GetField("search", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(historyWindow)!;
        Check(search.Text == original.DisplayCode && historyWindow.Title.Contains("履歴管理"),
            "existing movement history starts with the product-code filter");
        historyWindow.Close();
        type.GetProperty("ShowAdjustment", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(detail,
            (Func<Window, InventoryRowData, bool>)((_, _) => false));
        ((Button)detail.FindName("UpdateInventoryButton")).Command.Execute(null);
        Check(refreshes == 0 && !(bool)type.GetProperty("HasChanges", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(detail)!,
            "cancelled or unapproved adjustments are not treated as committed changes");
        type.GetProperty("ShowAdjustment", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(detail,
            (Func<Window, InventoryRowData, bool>)((_, _) => { snapshot = original with { Quantity = original.Quantity + 2 }; return true; }));
        ((Button)detail.FindName("UpdateInventoryButton")).Command.Execute(null);
        WaitFor(() => refreshes == 1, "finalized adjustment refreshes the inventory list");
        var displayed = (InventoryRowData)detail.DataContext.GetType().GetProperty("Row")!.GetValue(detail.DataContext)!;
        Check(displayed.Quantity == snapshot.Quantity, "finalized adjustment reloads the detail quantities");
        type.GetProperty("ShowHide", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(detail,
            (Func<Window, InventoryRowData, bool>)((_, _) => false));
        ((Button)detail.FindName("HideInventoryButton")).Command.Execute(null);
        Check(detail.IsVisible && refreshes == 1, "cancelling hide keeps the detail open without list changes");
        type.GetProperty("ShowHide", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(detail,
            (Func<Window, InventoryRowData, bool>)((_, _) => true));
        ((Button)detail.FindName("HideInventoryButton")).Command.Execute(null);
        WaitFor(() => !detail.IsVisible && refreshes == 2, "successful hide refreshes the list and automatically closes details");
        var missing = CreateInventoryDetail(original with { StockId = null, Quantity = null }, host);
        missing.Show(); missing.UpdateLayout();
        Check(!((Button)missing.FindName("HideInventoryButton")).IsEnabled && !((Button)missing.FindName("UpdateInventoryButton")).IsEnabled,
            "unregistered inventory cannot be hidden or adjusted by the detail UI");
        missing.Close();
    }

    private static void CheckInventoryDialogs(Window host, InventoryRowData row)
    {
        var assembly = typeof(InventoryManagementView).Assembly;
        var adjustment = (Window)Create(assembly.GetType("SalesManagement_SysDev.InventoryAdjustmentDialog")!, row, host);
        adjustment.Show(); adjustment.UpdateLayout();
        var frame = Descendants(adjustment).OfType<ManagementDialogFrame>().Single();
        var after = (TextBox)adjustment.FindName("QuantityInput");
        var before = (TextBlock)adjustment.FindName("BeforeQuantity");
        var delta = (TextBlock)adjustment.FindName("DeltaQuantity");
        var submit = (Button)adjustment.FindName("ConfirmButton");
        Check(before.Text == row.QuantityText + " 個" && !submit.IsEnabled, "adjustment displays the actual starting quantity and rejects an unchanged value");
        after.Text = (row.Quantity!.Value + 7).ToString();
        Check(delta.Text == "+7 個", "adjustment calculates an increase from the entered target quantity");
        after.Text = "0";
        Check(delta.Text == $"-{row.Quantity:N0} 個", "adjustment supports zero stock and calculates a decrease");
        foreach (var invalid in new[] { "", "-1", "abc", "2147483648" })
        {
            after.Text = invalid;
            Check(delta.Text == "—" && !submit.IsEnabled, $"adjustment rejects invalid target quantity '{invalid}'");
        }
        after.Text = (row.Quantity.Value + 7).ToString();
        ((TextBox)adjustment.FindName("ReasonInput")).Text = "棚卸差異の調整";
        ((TextBox)adjustment.FindName("ApproverInput")).Text = "2";
        Check(!submit.IsEnabled, "quantity preview cannot bypass the administrator password requirement");
        ((PasswordBox)adjustment.FindName("ApproverPassword")).Password = "test-only-input";
        Check(submit.IsEnabled && ((TextBox)adjustment.FindName("ReasonInput")).MaxLength == InventoryService.MaximumAdjustmentReasonLength,
            "adjustment retains the reason limit and separate administrator approval inputs");
        adjustment.UpdateLayout();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        SavePreview(adjustment, "inventory-adjustment");
        frame.CloseCommand!.Execute(null);
        Check(!adjustment.IsVisible, "shared adjustment close command cancels without submitting the service");

        var fixedPolicy = new InventoryReorderPolicy(InventoryReorderMode.FixedQuantity, 12, 45, null, null, null);
        var date = new DateTime(2027, 1, 15);
        foreach (var policy in new[] { fixedPolicy,
            new InventoryReorderPolicy(InventoryReorderMode.Periodic, null, null, 14, 80, date) })
        {
            var reorder = (Window)Create(assembly.GetType("SalesManagement_SysDev.InventoryReorderDialog")!, row,
                new InventoryReorderSnapshot(policy, new byte[] { 1, 2, 3 }, 9), host);
            reorder.Show(); reorder.UpdateLayout();
            var method = reorder.GetType().GetMethod("TryReadPolicy", BindingFlags.Instance | BindingFlags.NonPublic)!;
            (bool Valid, InventoryReorderPolicy? Policy) Read()
            {
                object?[] args = { null, null };
                var valid = (bool)method.Invoke(reorder, args)!;
                return (valid, args[0] as InventoryReorderPolicy);
            }
            var restored = Read();
            Check(restored.Valid && restored.Policy == policy, $"{policy.Mode} restores every persisted policy field without substituting mockup samples");
            if (policy.Mode == InventoryReorderMode.FixedQuantity)
            {
                var point = (TextBox)reorder.FindName("reorderPoint");
                point.Text = "-1"; Check(!Read().Valid, "fixed reorder rejects a negative reorder point");
                point.Text = "0"; Check(Read().Valid, "fixed reorder still permits a zero reorder point");
                var amount = (TextBox)reorder.FindName("orderQuantity");
                amount.Text = "0"; Check(!Read().Valid, "fixed reorder rejects a zero order quantity");
                point.Text = "12"; amount.Text = "45";
            }
            else
            {
                var days = (TextBox)reorder.FindName("intervalDays");
                Check(days.Text == "14" && ((DatePicker)reorder.FindName("nextOrderDate")).SelectedDate == date,
                    "periodic reorder retains day intervals and the saved next order date");
                days.Text = "0"; Check(!Read().Valid, "periodic reorder rejects a zero interval"); days.Text = "14";
                var target = (TextBox)reorder.FindName("targetQuantity");
                target.Text = "0"; Check(!Read().Valid, "periodic reorder rejects a zero target"); target.Text = "80";
                var next = (DatePicker)reorder.FindName("nextOrderDate");
                next.SelectedDate = null; Check(!Read().Valid, "periodic reorder still requires a date"); next.SelectedDate = date;
            }
            Check(Descendants(reorder).OfType<ManagementDialogFrame>().Count() == 1, "reorder uses the same navy dialog frame as inventory detail and adjustment");
            SavePreview(reorder, "inventory-reorder-" + policy.Mode);
            reorder.Close();
        }
    }
}
