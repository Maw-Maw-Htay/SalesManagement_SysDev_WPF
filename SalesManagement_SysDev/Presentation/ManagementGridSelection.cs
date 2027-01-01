using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

/// <summary>注文管理's native grid/checkbox, keyboard and drag selection; no business commands.</summary>
internal sealed class ManagementGridSelection<T> where T : class
{
    private const double DragEdgeSize = 18;
    private readonly DataGrid grid;
    private readonly Func<IReadOnlyList<T>> rows;
    private readonly Func<T, object> recordId;
    private readonly Func<IReadOnlyList<T>> selectedRows;
    private readonly Action<IEnumerable<T>> apply;
    private readonly Func<T, bool> canSelect;
    private readonly Func<T, bool> isSelected;
    private readonly Action<T, bool> setSelected;
    private readonly Func<bool> canInteract;
    private readonly Func<bool> canSelectAll;
    private readonly Action clearSelection;
    private readonly Func<T, Task> openDetails;
    private bool synchronizing, clickingControl;
    private object? dragAnchorId;
    private Point dragStart;
    private DispatcherTimer? edgeScrollTimer;

    public ManagementGridSelection(DataGrid grid, Func<IReadOnlyList<T>> rows, Func<T, object> recordId,
        Func<IReadOnlyList<T>> selectedRows, Action<IEnumerable<T>> apply,
        Func<T, bool> canSelect, Func<T, bool> isSelected, Action<T, bool> setSelected,
        Func<bool> canInteract, Func<T, Task> openDetails, Func<bool>? canSelectAll = null, Action? clearSelection = null)
    {
        this.grid = grid; this.rows = rows; this.recordId = recordId; this.selectedRows = selectedRows; this.apply = apply;
        this.canSelect = canSelect; this.isSelected = isSelected; this.setSelected = setSelected;
        this.canInteract = canInteract; this.openDetails = openDetails;
        this.canSelectAll = canSelectAll ?? (() => canInteract() && rows().Any(canSelect));
        this.clearSelection = clearSelection ?? (() => apply([]));
        grid.SelectionChanged += SelectionChanged;
        grid.PreviewMouseLeftButtonDown += MouseDown;
        grid.PreviewKeyDown += KeyDown;
        grid.PreviewMouseMove += MouseMove;
        grid.PreviewMouseLeftButtonUp += EndDrag;
        grid.LostMouseCapture += EndDrag;
        grid.Unloaded += (_, _) => EndDrag();
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (synchronizing || clickingControl || !canInteract()
            || !ReferenceEquals(e.OriginalSource, grid)
            // Ignore removal of old containers while ItemsSource is being replaced, even when IDs are unchanged.
            || e.RemovedItems.OfType<T>().Any(row => !rows().Any(current => ReferenceEquals(current, row)))) return;
        synchronizing = true;
        try { apply(grid.SelectedItems.OfType<T>()); }
        finally { synchronizing = false; }
        Synchronize();
    }

    public void Synchronize()
    {
        if (synchronizing || clickingControl) return;
        var desiredIds = selectedRows().Select(recordId).ToHashSet();
        var current = rows().ToDictionary(recordId);
        synchronizing = true;
        try
        {
            foreach (var row in grid.SelectedItems.OfType<T>().ToArray())
                if (!desiredIds.Contains(recordId(row)) || !current.TryGetValue(recordId(row), out var replacement)
                    || !ReferenceEquals(row, replacement)) grid.SelectedItems.Remove(row);
            foreach (var row in current.Values.Where(row => desiredIds.Contains(recordId(row))))
                if (!grid.SelectedItems.Contains(row)) grid.SelectedItems.Add(row);
        }
        finally { synchronizing = false; }
    }

    private async void MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!canInteract() || e.OriginalSource is not DependencyObject source
            || Ancestor<DataGridRow>(source)?.Item is not T row || !rows().Contains(row)) return;
        if (Ancestor<ButtonBase>(source) != null)
        {
            clickingControl = true;
            _ = grid.Dispatcher.InvokeAsync(() => { clickingControl = false; Synchronize(); }, DispatcherPriority.Input);
            if (e.ClickCount > 1) e.Handled = true;
            return;
        }
        if (e.ClickCount == 2) { e.Handled = true; await openDetails(row); return; }
        dragAnchorId = recordId(row);
        dragStart = e.GetPosition(grid);
        if (Ancestor<DataGridCell>(source) is { IsKeyboardFocusWithin: true, IsSelected: true }) grid.Focus();
    }

    private async void KeyDown(object sender, KeyEventArgs e)
    {
        if (!canInteract() || !grid.IsKeyboardFocusWithin || e.OriginalSource is not DependencyObject source
            || Ancestor<DataGridColumnHeader>(source) != null || Ancestor<ScrollBar>(source) != null) return;
        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
        { e.Handled = true; if (canSelectAll()) apply(rows()); }
        else if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        { e.Handled = true; clearSelection(); }
        else if (Keyboard.Modifiers == ModifierKeys.None && Ancestor<Button>(source) == null)
        {
            if (e.Key == Key.Space)
            {
                var focused = Ancestor<DataGridRow>(source)?.Item ?? grid.CurrentItem;
                if (focused is not T row || !canSelect(row) || !rows().Contains(row)) return;
                e.Handled = true;
                if (!e.IsRepeat) setSelected(row, !isSelected(row));
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (!e.IsRepeat && selectedRows() is [var row]) await openDetails(row);
            }
        }
    }

    private void MouseMove(object sender, MouseEventArgs e)
    {
        if (dragAnchorId == null || !grid.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed
            || Keyboard.Modifiers != ModifierKeys.None) return;
        var delta = e.GetPosition(grid) - dragStart;
        if (Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance
            && Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance) return;
        if (edgeScrollTimer == null)
        {
            edgeScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            edgeScrollTimer.Tick += (_, _) => ExtendAtEdge();
        }
        edgeScrollTimer.Start();
    }

    private void ExtendAtEdge()
    {
        if (dragAnchorId == null || !grid.IsMouseCaptured || Mouse.LeftButton != MouseButtonState.Pressed || !canInteract())
        { EndDrag(); return; }
        if (Keyboard.Modifiers != ModifierKeys.None
            || grid.Template.FindName("DG_ScrollViewer", grid) is not ScrollViewer viewer
            || viewer.Template.FindName("PART_ScrollContentPresenter", viewer) is not ScrollContentPresenter viewport) return;
        var mouse = Mouse.GetPosition(viewport);
        if (mouse.X < 0 || mouse.X >= viewport.ActualWidth || mouse.Y < 0 || mouse.Y >= viewport.ActualHeight) return;
        var direction = mouse.Y < DragEdgeSize ? -1 : mouse.Y > viewport.ActualHeight - DragEdgeSize ? 1 : 0;
        if (direction == 0 || viewport.InputHitTest(mouse) is not DependencyObject hit
            || Ancestor<DataGridRow>(hit)?.Item is not T edgeRow) return;
        ScrollDragAtEdge(edgeRow, direction);
    }

    internal bool ScrollDragAtEdge(T edgeRow, int direction)
    {
        if (dragAnchorId == null || !canInteract() || direction is not (-1 or 1)) return false;
        // Native sorting can change the display order without replacing the module's rows.
        var page = grid.Items.OfType<T>().ToList();
        var anchor = page.FindIndex(row => Equals(recordId(row), dragAnchorId));
        var edge = page.FindIndex(row => Equals(recordId(row), recordId(edgeRow)));
        if (anchor < 0 || edge < 0) return false;
        var target = Math.Clamp(edge + direction, 0, page.Count - 1);
        grid.ScrollIntoView(page[target]);
        apply(page.Skip(Math.Min(anchor, target)).Take(Math.Abs(anchor - target) + 1));
        return true;
    }

    private void EndDrag(object sender, MouseEventArgs e)
    { if (e.LeftButton == MouseButtonState.Released || !grid.IsMouseCaptured) EndDrag(); }
    public void EndDrag() { dragAnchorId = null; edgeScrollTimer?.Stop(); }

    private static TElement? Ancestor<TElement>(DependencyObject? node) where TElement : DependencyObject
    {
        while (node != null)
        {
            if (node is TElement match) return match;
            node = node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        return null;
    }
}
