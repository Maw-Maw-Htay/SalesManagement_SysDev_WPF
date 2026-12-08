using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckInventoryOperationDialogs(Window host, InventoryRowData first, InventoryRowData second)
    {
        var adjustment = new InventoryAdjustmentDialogModel([first, second]);
        var adjust = new InventoryOperationDialog(adjustment, host);
        adjust.Show();
        adjust.UpdateLayout();
        var save = (Button)adjust.FindName("SaveAction");
        Check(!save.IsEnabled && adjustment.Rows.All(row => row.Delta == 0), "adjustment opens with zero quantities and save disabled");
        var numeric = Descendants(adjust).OfType<InventoryNumberBox>().First();
        Descendants(numeric).OfType<Button>().Single(button => Equals(button.Content, "−"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(adjustment.Rows[0].Delta == -1 && adjustment.Net == -1 && adjustment.Decrease == 1,
            "signed spinner decrements and updates totals");
        adjustment.Rows[1].DeltaText = "3";
        adjustment.Reason = "棚卸差異";
        adjustment.Approver = "92";
        ((PasswordBox)adjust.FindName("ApprovalPassword")).Password = "test-only";
        Check(adjustment.Increase == 3 && adjustment.TargetCount == 2 && adjustment.Net == 2 && save.IsEnabled,
            "valid signed quantities, a shared reason and manager entry enable the save action");
        adjustment.Rows[0].DeltaText = "-9999";
        Check(!save.IsEnabled && adjustment.Rows[0].Error.Length > 0, "negative final stock disables saving");
        adjustment.Rows[0].DeltaText = "2.5";
        Check(!save.IsEnabled, "decimal quantities cannot be saved");
        adjustment.Rows[0].DeltaText = "-1";
        adjustment.Reason = new string('あ', 201);
        Check(!save.IsEnabled, "a reason over 200 characters cannot be saved");
        RespondToClose(adjust, approveDiscard: false);
        Check(adjust.IsVisible, "declining to discard keeps an edited adjustment open");
        RespondToClose(adjust, approveDiscard: true);
        Check(!adjust.IsVisible, "confirming discard closes an edited adjustment");

        var hide = new InventoryVisibilityDialogModel([first, second], true);
        var hideWindow = new InventoryOperationDialog(hide, host);
        hideWindow.Show();
        hideWindow.UpdateLayout();
        var hideSave = (Button)hideWindow.FindName("SaveAction");
        Check(!hideSave.IsEnabled && Descendants(hideWindow).OfType<DataGrid>().Single().Items.Count == 2,
            "bulk hide lists the selected products and requires a reason");
        var reasons = Descendants(hideWindow).OfType<ComboBox>().Single();
        Check(reasons.Items.Count == 4, "hide dialog offers all four requested reasons");
        reasons.SelectedItem = "取扱終了";
        Check(hideSave.IsEnabled, "choosing a hide reason enables confirmation");
        RespondToClose(hideWindow, approveDiscard: true);

        var policy = new InventoryReorderDialogModel(first, new(null, null, 3));
        var policyWindow = new InventoryOperationDialog(policy, host);
        policyWindow.Show();
        policyWindow.UpdateLayout();
        var policySave = (Button)policyWindow.FindName("SaveAction");
        policy.OrderQuantity = "100";
        Check(policySave.IsEnabled && policy.Advice.Contains("未入庫の発注"), "fixed policy validates and accounts for open purchases");
        policy.IsPeriodic = true;
        policy.IntervalDays = "7";
        policy.TargetQuantity = "100";
        policy.NextOrderDate = DateTime.Today;
        Check(policySave.IsEnabled && !policy.IsFixed && policy.Advice.Contains($"{Math.Max(0, 100 - first.Quantity!.Value - 3):N0}個"),
            "periodic fields switch dynamically and calculate a net recommendation");
        RespondToClose(policyWindow, approveDiscard: true);

        var filtered = false;
        var history = new InventoryHistoryDialogModel((productSearch, from, to, actor, page) =>
        {
            filtered = productSearch == first.DisplayCode && from == DateTime.Today && actor == 1;
            InventoryHistoryEntry Entry(InventoryRowData product) => new(DateTimeOffset.Now, product.ProductId,
                product.ProductName, InventoryActivityKind.Adjustment, 60, 58, "棚卸差異", 1, "試験担当者");
            InventoryHistoryEntry[] entries = filtered ? [Entry(first)] : [Entry(first), Entry(second)];
            return Task.FromResult(new InventoryHistoryPage(entries, [new(1, "試験担当者")], page, entries.Length, 50));
        });
        var historyWindow = new InventoryOperationDialog(history, host);
        historyWindow.Show();
        historyWindow.UpdateLayout();
        Check(history.Entries.Select(entry => entry.ProductCode).SequenceEqual(new[] { first.DisplayCode, second.DisplayCode })
            && ((Button)historyWindow.FindName("SaveAction")).Visibility == Visibility.Collapsed,
            "central inventory history shows read-only rows with product codes across products");
        history.ProductSearch = first.DisplayCode;
        history.From = DateTime.Today;
        history.SelectedActorId = 1;
        history.LoadAsync().GetAwaiter().GetResult();
        Check(filtered && history.Entries.Single().ProductId == first.ProductId,
            "central inventory history forwards its product search, dates and operator to the reader");
        historyWindow.Close();
    }

    private static void RespondToClose(Window window, bool approveDiscard)
    {
        var opened = false;
        var response = window.Dispatcher.InvokeAsync(() =>
        {
            var confirmation = window.OwnedWindows.OfType<F_OrderNotice>().SingleOrDefault(child => child.IsVisible);
            if (confirmation == null) return;
            opened = true;
            confirmation.DialogResult = approveDiscard;
        }, DispatcherPriority.Background);
        window.Close();
        response.Abort();
        Check(opened, "closing with edits asks whether to discard them");
    }
}

