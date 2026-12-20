using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

public partial class OrderManagementView
{
    private const double DragEdgeSize = 18;
    private bool synchronizingSelection;
    private bool clickingRowControl;
    private OrderManagementRow? dragStartRow;
    private Point dragStart;
    private DispatcherTimer? edgeScrollTimer;

    private void OrdersGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (synchronizingSelection || clickingRowControl || DataContext is not ChumonManagementViewModel model
            || !ReferenceEquals(e.OriginalSource, OrdersGrid)
            || e.RemovedItems.OfType<OrderManagementRow>().Any(row => !model.Rows.Contains(row))) return;

        synchronizingSelection = true;
        try { model.ApplyPageSelection(OrdersGrid.SelectedItems.OfType<OrderManagementRow>()); }
        finally { synchronizingSelection = false; }
    }

    private void UpdateGridSelection()
    {
        if (synchronizingSelection || clickingRowControl) return;
        var desired = ViewModel.SelectedRows.ToHashSet();
        synchronizingSelection = true;
        try
        {
            foreach (var row in OrdersGrid.SelectedItems.OfType<OrderManagementRow>().ToArray())
                if (!desired.Contains(row)) OrdersGrid.SelectedItems.Remove(row);
            foreach (var row in desired)
                if (!OrdersGrid.SelectedItems.Contains(row)) OrdersGrid.SelectedItems.Add(row);
        }
        finally { synchronizingSelection = false; }
    }

    private async void Grid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source
            || FindAncestor<DataGridRow>(source)?.Item is not OrderManagementRow row
            || !ViewModel.Rows.Contains(row)) return;

        if (FindAncestor<ButtonBase>(source) != null)
        {
            // DataGridCell handles mouse-down even when its button handled the same input.
            clickingRowControl = true;
            _ = Dispatcher.InvokeAsync(() =>
            {
                clickingRowControl = false;
                UpdateGridSelection();
            }, DispatcherPriority.Input);
            if (e.ClickCount > 1) e.Handled = true;
            return;
        }

        if (e.ClickCount == 2)
        {
            e.Handled = true;
            await OpenDetailsAsync(row);
            return;
        }

        dragStartRow = row;
        dragStart = e.GetPosition(OrdersGrid);
        // Let the grid start its native drag even when the pressed cell already has focus.
        if (FindAncestor<DataGridCell>(source) is { IsKeyboardFocusWithin: true, IsSelected: true })
            OrdersGrid.Focus();
    }

    private async void OrdersGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!OrdersGrid.IsKeyboardFocusWithin || e.OriginalSource is not DependencyObject source
            || FindAncestor<DataGridColumnHeader>(source) != null || FindAncestor<ScrollBar>(source) != null) return;

        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (ViewModel.CanSelectAll) ViewModel.ToggleSelectVisible(true);
        }
        else if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            ViewModel.ClearSelection();
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && FindAncestor<Button>(source) == null)
        {
            if (e.Key == Key.Space)
            {
                var focused = FindAncestor<DataGridRow>(source)?.Item ?? OrdersGrid.CurrentItem;
                if (focused is not OrderManagementRow { CanSelect: true } row || !ViewModel.Rows.Contains(row)) return;
                e.Handled = true;
                if (!e.IsRepeat) row.IsSelected = !row.IsSelected;
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (!e.IsRepeat && ViewModel.SelectedRows is [var row]) await OpenDetailsAsync(row);
            }
        }
    }

    private void OrdersGrid_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (dragStartRow == null || !OrdersGrid.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed
            || Keyboard.Modifiers != ModifierKeys.None) return;
        var delta = e.GetPosition(OrdersGrid) - dragStart;
        if (Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance
            && Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance) return;
        if (edgeScrollTimer == null)
        {
            edgeScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            edgeScrollTimer.Tick += (_, _) => ExtendSelectionAtEdge();
        }
        edgeScrollTimer.Start();
    }

    private void ExtendSelectionAtEdge()
    {
        if (dragStartRow == null || !OrdersGrid.IsMouseCaptured || Mouse.LeftButton != MouseButtonState.Pressed)
        {
            EndSelectionDrag();
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.None
            || OrdersGrid.Template.FindName("DG_ScrollViewer", OrdersGrid) is not ScrollViewer viewer
            || viewer.Template.FindName("PART_ScrollContentPresenter", viewer) is not ScrollContentPresenter viewport) return;

        var mouse = Mouse.GetPosition(viewport);
        if (mouse.X < 0 || mouse.X >= viewport.ActualWidth || mouse.Y < 0 || mouse.Y >= viewport.ActualHeight) return;
        var direction = mouse.Y < DragEdgeSize ? -1 : mouse.Y > viewport.ActualHeight - DragEdgeSize ? 1 : 0;
        if (direction == 0 || viewport.InputHitTest(mouse) is not DependencyObject hit
            || FindAncestor<DataGridRow>(hit)?.Item is not OrderManagementRow edgeRow) return;

        var anchor = ViewModel.Rows.IndexOf(dragStartRow);
        var edge = ViewModel.Rows.IndexOf(edgeRow);
        if (anchor < 0 || edge < 0) return;
        var target = Math.Clamp(edge + direction, 0, ViewModel.Rows.Count - 1);
        OrdersGrid.ScrollIntoView(ViewModel.Rows[target]);
        ViewModel.ApplyPageSelection(ViewModel.Rows.Skip(Math.Min(anchor, target)).Take(Math.Abs(anchor - target) + 1));
    }

    private void OrdersGrid_EndDrag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Released || !OrdersGrid.IsMouseCaptured) EndSelectionDrag();
    }

    private void OrdersGrid_Unloaded(object sender, RoutedEventArgs e) => EndSelectionDrag();

    private void EndSelectionDrag()
    {
        dragStartRow = null;
        edgeScrollTimer?.Stop();
    }
}
