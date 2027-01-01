using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckInventorySelection()
    {
        SetRole("管理者");
        var catalog = Enumerable.Range(1, 45).Select(id => new InventoryRowData(id, id, "", $"商品 {id}",
            "メーカー", "分類", "型番", "白", new DateTime(2026, 1, 1), id, 10, 0)).ToArray();
        Task<InventoryPage> Page(InventoryFilters filters, int page, int size, bool summary, CancellationToken token)
        {
            IEnumerable<InventoryRowData> query = catalog;
            if (filters.Condition.HasValue) query = query.Where(row => row.Condition == filters.Condition);
            if (filters.QuickSearch.Length > 0) query = query.Where(row => row.ProductName.Contains(filters.QuickSearch));
            query = filters.Descending ? query.OrderByDescending(row => row.ProductId) : query.OrderBy(row => row.ProductId);
            var matches = query.ToArray();
            return Task.FromResult(new InventoryPage(matches.Skip((page - 1) * size).Take(size)
                .Select(row => row with { }).ToArray(), matches.Length, page, new InventorySummary(45, 36, 9, 0, 1035)));
        }
        var vm = new InventoryManagementViewModel(Page);
        var view = new InventoryManagementView(vm);
        var host = new Window { Content = view, Width = 1180, Height = 700, Left = -30000, Top = -30000,
            ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        host.Show(); WaitUntil(() => vm.CanOpenReports); FlushBindings();
        try
        {
            var grid = (DataGrid)view.FindName("InventoryGrid");
            CheckInventoryPointerSelection(host, view, vm, grid);
            var summary = (ManagementSelectionSummary)view.FindName("SelectionSummary");
            var clear = (Button)summary.FindName("ClearSelectionButton");
            var count = (TextBlock)summary.FindName("SelectionCount");
            var hide = (Button)view.FindName("HideSelectedButton");
            var header = Descendants<CheckBox>(grid).Single(box =>
                System.Windows.Automation.AutomationProperties.GetName(box) == "表示中の在庫をすべて選択／解除");
            Check(grid.SelectionMode == DataGridSelectionMode.Extended && grid.Columns[0].Width.Value == 40,
                "inventory reuses the order extended selection and 40px checkbox column");
            Check(hide.IsEnabled && hide.IsVisible && summary.Visibility == Visibility.Collapsed && vm.PageSelectionState == false,
                "empty selection allows inline hide validation and collapses the count and clear summary");
            Check(hide.Height == 36 && clear.Height == 28 && count.FontSize == 12 && clear.FontSize == 13,
                "inventory uses the order bulk button, clear button and count dimensions");
            var gridTop = grid.TranslatePoint(new Point(), view).Y;
            hide.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
            var toolbar = (ManagementSelectionToolbar)view.FindName("SelectionToolbar");
            Check(toolbar.ValidationText == "非表示にする在庫を選択してください。" && Math.Abs(grid.TranslatePoint(new Point(), view).Y - gridTop) < .1,
                "inventory empty-hide validation never changes the DataGrid position");
            vm.Rows[0].IsMarked = true; FlushBindings();
            Check(toolbar.ValidationText.Length == 0, "eligible inventory selection clears inline validation");
            Check(vm.SelectedCount == 1 && vm.SelectionText == "1件選択中" && vm.PageSelectionState == null
                && grid.SelectedItems.Count == 1 && hide.IsEnabled && summary.IsVisible,
                "checkbox selection synchronizes the native grid, count, mixed header and action eligibility");
            var selectedRow = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(vm.Rows[0]);
            Check(((SolidColorBrush)selectedRow.Background).Color == ((SolidColorBrush)view.FindResource("OrderTableSelected")).Color
                && Math.Abs(grid.TranslatePoint(new Point(), view).Y - gridTop) < .1,
                "selected inventory rows reuse the order background without moving the table");
            grid.SelectedItems.Add(vm.Rows[1]);
            Check(vm.SelectedCount == 2 && vm.Rows[1].IsMarked, "native range or Ctrl selection updates inventory checkboxes");
            grid.SelectedItems.Remove(vm.Rows[0]);
            Check(vm.SelectedCount == 1 && !vm.Rows[0].IsMarked, "native deselection clears the corresponding checkbox");
            header.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
            Check(vm.SelectedCount == 20 && vm.PageSelectionState == true && grid.SelectedItems.Count == 20,
                "mixed header selects exactly the current inventory page");
            vm.ApplyPageSelection(vm.Rows); vm.ApplyPageSelection(vm.Rows);
            Check(vm.SelectedCount == 20, "repeated select-all remains selected instead of toggling off");
            header.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
            Check(!vm.HasSelection && grid.SelectedItems.Count == 0 && vm.PageSelectionState == false,
                $"checked header clears the whole current page (selected={vm.SelectedCount}, grid={grid.SelectedItems.Count}, header={vm.PageSelectionState})");
            vm.Rows[0].IsMarked = true; vm.Rows[1].IsMarked = true;
            vm.RemoveSelection([vm.Rows[0].ProductId]);
            Check(vm.SelectedRows.Single().ProductId == 2, "successful hide IDs are removed without removing failed IDs");
            clear.Command.Execute(null); FlushBindings();
            Check(!vm.HasSelection && grid.SelectedItems.Count == 0 && hide.IsEnabled && summary.Visibility == Visibility.Collapsed,
                "shared clear command removes native and checkbox selection immediately");
            grid.CurrentItem = vm.Rows[0];
            Keyboard.Focus(grid);
            grid.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(grid), Environment.TickCount, Key.Space)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Check(vm.SelectedCount == 1 && vm.Rows[0].IsMarked, "Space toggles the focused inventory row through the shared keyboard handler");
            grid.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(grid), Environment.TickCount, Key.Escape)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Check(!vm.HasSelection && grid.SelectedItems.Count == 0, "Escape clears inventory selection through the shared keyboard handler");
            vm.Rows[0].IsMarked = true; Wait(vm.GoToPageAsync(2)); FlushBindings();
            Check(vm.CurrentPage == 2 && !vm.HasSelection && grid.SelectedItems.Count == 0,
                "inventory page navigation clears model and native selection like orders");
            vm.Rows[0].IsMarked = true; Wait(vm.SortAsync(InventorySort.Code, false)); FlushBindings();
            Check(vm.CurrentPage == 2 && vm.SelectedRows.Single().ProductId == 21 && grid.SelectedItems.Count == 1,
                "sorting retains the same page and selected IDs still on that page");
            Wait(vm.SortAsync(InventorySort.Code, true)); FlushBindings();
            Check(vm.CurrentPage == 2 && vm.SelectedRows.Single().ProductId == 21,
                "sort selection survives replacement row objects by product identity");
            Wait(vm.GoToPageAsync(1)); vm.Rows[0].IsMarked = true;
            Wait(vm.SortAsync(InventorySort.Code, false)); FlushBindings();
            Check(!vm.HasSelection, "sorting drops a selected record that moves outside the displayed page");
            vm.Rows[0].IsMarked = true; Wait(vm.LoadAsync()); FlushBindings();
            Check(!vm.HasSelection && grid.SelectedItems.Count == 0, "reload clears selection without changing business data");
            vm.Rows[0].IsMarked = true; Wait(vm.SelectConditionAsync(InventoryCondition.Low)); FlushBindings();
            Check(!vm.HasSelection && vm.CurrentPage == 1, "status filtering clears selection and resets paging");
            vm.Rows[0].IsMarked = true; vm.QuickSearch = "商品";
            Check(!vm.HasSelection && !vm.CanSelectAll && !vm.CanHideSelected, "pending search clears selection and blocks stale actions");
            WaitUntil(() => vm.CanOpenReports); FlushBindings();
            vm.Rows[0].IsMarked = true; vm.PageSize = 10; WaitUntil(() => vm.CanOpenReports); FlushBindings();
            Check(!vm.HasSelection && vm.Rows.Count == 9, "changing page size clears selection");
            vm.Rows[0].IsMarked = true;
            host.Width = 620; FlushBindings();
            Check(hide.IsVisible && hide.IsEnabled && summary.IsVisible && hide.ActualWidth > 0 && grid.ActualHeight > 0,
                "selection header and bulk hide remain usable at narrow width");
            Check(!Descendants<Button>(view).Any(button => Equals(button.Content, "選択を更新") || Equals(button.Content, "選択を調整")),
                "inventory offers no unsupported bulk update or adjustment");
            Render(view, "inventory-shared-selection-narrow");
            host.Width = 1180; FlushBindings();
            Render(view, "inventory-shared-selection");
        }
        finally { host.Close(); vm.StopRequests(); }

        // Selection eligibility is independent of the module's business commands.
        var allowed = new SelectionTestRow(true, 1); var denied = new SelectionTestRow(false, 2);
        var rows = new[] { allowed, denied };
        var selection = new ManagementPageSelection<SelectionTestRow>(() => rows, row => row.Id, row => row.Allowed,
            row => row.Selected, (row, value) => row.Selected = value, () => { });
        selection.SelectAll(true);
        Check(selection.Count == 1 && selection.State == true && allowed.Selected && !denied.Selected,
            "common select-all ignores ineligible rows when computing the all-selected state");
        selection.Apply([denied]);
        Check(selection.Count == 0 && selection.State == false, "common selection rejects ineligible records");
        var original = allowed;
        rows = [new SelectionTestRow(true, 1), new SelectionTestRow(true, 3)];
        selection.Apply([original]);
        Check(selection.SelectedRows.Single().Id == 1 && !ReferenceEquals(selection.SelectedRows[0], original),
            "selection resolves replacement row instances by stable record ID");
        rows = [new SelectionTestRow(false, 1), new SelectionTestRow(true, 3)];
        selection.Apply([original]);
        Check(!selection.HasSelection, "ID-based replacement still checks the current record eligibility");
        rows = [new SelectionTestRow(true, 4), new SelectionTestRow(true, 3)];
        selection.Apply([original]);
        Check(!selection.HasSelection, "selection never transfers to a different record at the same row index");
        var empty = new ManagementPageSelection<SelectionTestRow>(() => [], row => row.Id, _ => true, row => row.Selected,
            (row, value) => row.Selected = value, () => { });
        Check(!empty.CanSelectAll && empty.State == false && !empty.HasSelection, "empty pages disable select-all and have no indeterminate state");
        SetRole("営業");
        var deniedVm = new InventoryManagementViewModel((_, _, _, _, _) => Task.FromException<InventoryPage>(new UnauthorizedAccessException("権限がありません")));
        Wait(deniedVm.LoadAsync());
        Check(!deniedVm.CanSelectAll && !deniedVm.CanHideSelected && !deniedVm.HasSelection, "unauthorized inventory access cannot enable bulk operations");
        SetRole("管理者");
    }

    private sealed class SelectionTestRow(bool allowed, int id = 0)
    {
        public int Id { get; } = id;
        public bool Allowed { get; } = allowed;
        public bool Selected { get; set; }
    }
}
