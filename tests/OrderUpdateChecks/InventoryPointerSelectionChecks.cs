using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckInventoryPointerSelection(Window host, InventoryManagementView view,
        InventoryManagementViewModel vm, DataGrid grid)
    {
        using var input = new SelectionWindowInput(host);
        FrameworkElement RowTarget(int index)
        {
            grid.ScrollIntoView(vm.Rows[index]); host.UpdateLayout(); FlushBindings();
            var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(vm.Rows[index]);
            return Descendants<DataGridCell>(row).First(cell => cell.Column.DisplayIndex == 1);
        }
        void Click(int index, ModifierKeys modifiers = ModifierKeys.None) => input.Click(RowTarget(index), modifiers);
        bool Selected(params int[] ids) => vm.SelectedRows.Select(row => row.ProductId).Order().SequenceEqual(ids.Order())
            && grid.SelectedItems.Cast<InventoryRowData>().Select(row => row.ProductId).Order().SequenceEqual(ids.Order());

        Click(0);
        Check(Selected(1), "WPF single click selects one row and its checkbox");
        Click(3, ModifierKeys.Control);
        Check(Selected(1, 4), "WPF Ctrl+Click adds an individual row");
        Click(0, ModifierKeys.Control);
        Check(Selected(4), "WPF Ctrl+Click toggles an individual row off");
        Click(1);
        Check(Selected(2), "single click replaces a previous multiple selection");
        Click(5, ModifierKeys.Shift);
        Check(Selected(2, 3, 4, 5, 6), "WPF Shift+Click selects a continuous range");
        Click(0);
        Click(5, ModifierKeys.Control);
        Click(8, ModifierKeys.Control | ModifierKeys.Shift);
        Check(Selected(1, 6, 7, 8, 9), "WPF Ctrl+Shift+Click adds a range without dropping an existing row");
        Click(7);
        Click(3, ModifierKeys.Shift);
        Check(Selected(4, 5, 6, 7, 8), "WPF Shift+Click supports reverse ranges");

        var checkbox = Descendants<CheckBox>((DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(vm.Rows[0])).Single();
        input.Click(checkbox);
        Check(Selected(1, 4, 5, 6, 7, 8), "WPF checkbox click adds a row without clearing the range");
        input.Click(checkbox);
        Check(Selected(4, 5, 6, 7, 8), "WPF checkbox click removes just the clicked row");
        var rowButton = Descendants<Button>((DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(vm.Rows[0]))
            .Single(button => Equals(button.Content, "⋯"));
        input.Click(rowButton);
        Check(Selected(4, 5, 6, 7, 8) && rowButton.ContextMenu?.IsOpen == true,
            $"WPF operation-menu click opens the menu without changing the selection (IDs={string.Join(",", vm.SelectedRows.Select(row => row.ProductId))}, menu={rowButton.ContextMenu?.IsOpen})");
        rowButton.ContextMenu!.IsOpen = false; FlushBindings();

        var header = Descendants<CheckBox>(grid).Single(box =>
            System.Windows.Automation.AutomationProperties.GetName(box) == "表示中の在庫をすべて選択／解除");
        input.Click(header);
        Check(vm.SelectedCount == 20 && vm.PageSelectionState == true, "WPF mixed header click selects the entire eligible page");
        input.Click(header);
        Check(Selected() && vm.PageSelectionState == false, "WPF checked header click deselects the current page");
        Keyboard.Focus(grid);
        input.Key(Key.A, ModifierKeys.Control);
        Check(vm.SelectedCount == 20 && vm.PageSelectionState == true, "WPF Ctrl+A selects all records on the current page");
        input.Key(Key.A, ModifierKeys.Control);
        Check(vm.SelectedCount == 20, "WPF repeated Ctrl+A does not toggle select-all off");
        input.Key(Key.Escape);
        Check(Selected(), "WPF Esc clears both checkbox and grid selection");

        input.Drag(RowTarget(1), RowTarget(6));
        Check(Selected(2, 3, 4, 5, 6, 7), $"WPF mouse drag selects multiple consecutive rows (IDs={string.Join(",", vm.SelectedRows.Select(row => row.ProductId))})");
        var beforeChrome = vm.SelectedRows.Select(row => row.ProductId).ToArray();
        var scrollbar = Descendants<ScrollBar>(grid).First(bar => bar.Orientation == Orientation.Vertical);
        input.Click(scrollbar);
        Check(Selected(beforeChrome), "scrollbar input never selects or deselects records");
        var sortHeading = Descendants<DataGridColumnHeader>(grid).First(heading => heading.Column?.SortMemberPath == "Code");
        input.Click(sortHeading);
        Check(vm.SelectedRows.All(row => beforeChrome.Contains(row.ProductId)), "sorting-header input never adds a row selection");
        Wait(vm.SortAsync(InventorySort.Code, false)); FlushBindings();
        var behavior = (ManagementGridSelection<InventoryRowData>)typeof(InventoryManagementView)
            .GetField("selection", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view)!;
        Check(!behavior.ScrollDragAtEdge(vm.Rows[0], 1), "released drag cannot continue edge selection");
        vm.ClearSelection();
        var height = host.Height;
        host.Height = 450; host.UpdateLayout(); FlushBindings();
        input.Drag(RowTarget(0), RowTarget(1), () =>
        {
            var scroll = Descendants<ScrollViewer>(grid).First();
            var edge = Descendants<DataGridRow>(grid).Where(row => row.Item is InventoryRowData
                && row.TranslatePoint(new Point(), grid).Y < grid.ActualHeight - 20)
                .OrderBy(row => row.TranslatePoint(new Point(), grid).Y).Last();
            var edgeRow = (InventoryRowData)edge.Item;
            var before = scroll.VerticalOffset;
            Check(behavior.ScrollDragAtEdge(edgeRow, 1), "active drag advances from a visible edge row");
            host.UpdateLayout(); FlushBindings();
            Check(scroll.VerticalOffset > before && vm.SelectedRows.Any(row => row.ProductId == edgeRow.ProductId + 1),
                "drag edge scrolling moves the viewport and includes the next stable record ID");
            Check(behavior.ScrollDragAtEdge(vm.Rows[^1], 1) && vm.SelectedRows.All(row => row.ProductId <= 20),
                "drag edge scrolling stays within the current page");
            var count = vm.SelectedCount;
            Check(!behavior.ScrollDragAtEdge(vm.Rows[0] with { ProductId = 999 }, 1) && vm.SelectedCount == count,
                "drag ignores an edge record outside the current page");
        });
        host.Height = height; host.UpdateLayout(); FlushBindings();
        vm.ClearSelection();
        var viewer = Descendants<ScrollViewer>(grid).First();
        viewer.ScrollToTop(); host.UpdateLayout(); FlushBindings();
        grid.Items.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(InventoryRowData.ProductId),
            System.ComponentModel.ListSortDirection.Descending));
        FlushBindings();
        input.Drag(RowTarget(2), RowTarget(1), () =>
        {
            Check(behavior.ScrollDragAtEdge(vm.Rows[1], 1) && Selected(1, 2, 3),
                "drag edge ranges follow native display sorting rather than source row indexes");
        });
        grid.Items.SortDescriptions.Clear(); vm.ClearSelection(); FlushBindings();
        viewer.ScrollToTop(); grid.ScrollIntoView(vm.Rows[0]); host.UpdateLayout(); FlushBindings();
    }

    // Drives WPF's routed input and framework controls in the off-screen test window.
    // Modifier state is local to this UI thread and restored after every gesture.
    private sealed class SelectionWindowInput : IDisposable
    {
        private readonly Window host;
        private readonly DataGrid? targetGrid;
        private readonly byte[] saved = new byte[256];
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetKeyboardState(byte[] keys);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetKeyboardState(byte[] keys);

        public SelectionWindowInput(Window host, DataGrid? targetGrid = null)
        {
            this.host = host; this.targetGrid = targetGrid;
            if (!GetKeyboardState(saved)) throw new InvalidOperationException("Could not save test-thread keyboard state.");
        }

        private void State(ModifierKeys modifiers, bool pressed = false)
        {
            var state = (byte[])saved.Clone();
            foreach (var key in new[] { 0x10, 0x11, 0xA0, 0xA1, 0xA2, 0xA3, 0x01 }) state[key] = 0;
            if (modifiers.HasFlag(ModifierKeys.Control)) state[0x11] = state[0xA2] = 0x80;
            if (modifiers.HasFlag(ModifierKeys.Shift)) state[0x10] = state[0xA0] = 0x80;
            if (pressed) state[0x01] = 0x80;
            if (!SetKeyboardState(state)) throw new InvalidOperationException("Could not set test-thread keyboard state.");
        }

        private static void MouseEvent(FrameworkElement element, RoutedEvent routedEvent) =>
            element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = routedEvent });

        public void Click(FrameworkElement element, ModifierKeys modifiers = ModifierKeys.None)
        {
            var clicked = false;
            RoutedEventHandler observed = (_, _) => clicked = true;
            if (element is ButtonBase observedButton) observedButton.Click += observed;
            try
            {
                State(modifiers, true);
                MouseEvent(element, Mouse.PreviewMouseDownEvent);
                MouseEvent(element, Mouse.MouseDownEvent);
                State(modifiers);
                MouseEvent(element, Mouse.PreviewMouseUpEvent);
                MouseEvent(element, Mouse.MouseUpEvent);
                if (!clicked && element is CheckBox check)
                {
                    var peer = new System.Windows.Automation.Peers.CheckBoxAutomationPeer(check);
                    ((System.Windows.Automation.Provider.IToggleProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Toggle)!).Toggle();
                    // Automation toggles IsChecked but does not raise the physical click event.
                    check.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
                else if (!clicked && element is ButtonBase button)
                    button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                FlushBindings();
            }
            finally
            {
                if (element is ButtonBase button) button.Click -= observed;
                SetKeyboardState(saved);
            }
        }

        public void Key(Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            try
            {
                State(modifiers);
                var target = Keyboard.FocusedElement as UIElement ?? host;
                target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(host), Environment.TickCount, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                FlushBindings();
            }
            finally { SetKeyboardState(saved); }
        }

        public void Drag(FrameworkElement start, FrameworkElement finish, Action? duringDrag = null)
        {
            try
            {
                State(ModifierKeys.None, true);
                MouseEvent(start, Mouse.PreviewMouseDownEvent);
                MouseEvent(start, Mouse.MouseDownEvent);
                // WPF's drag path invokes this same cell-input routine. Its screen-position hit test
                // cannot target an off-screen window, so supply the crossed cell directly here.
                var grid = targetGrid ?? Descendants<DataGrid>(host).Single();
                var dragCell = typeof(DataGrid).GetMethod("HandleSelectionForCellInput",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                dragCell.Invoke(grid, [finish, false, true, false]);
                finish.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                    { RoutedEvent = Mouse.PreviewMouseMoveEvent });
                finish.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                    { RoutedEvent = Mouse.MouseMoveEvent });
                duringDrag?.Invoke();
                State(ModifierKeys.None);
                MouseEvent(finish, Mouse.PreviewMouseUpEvent);
                MouseEvent(finish, Mouse.MouseUpEvent);
                FlushBindings();
            }
            finally { Mouse.Capture(null); SetKeyboardState(saved); }
        }

        public void Dispose() { Mouse.Capture(null); SetKeyboardState(saved); }
    }
}
