using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SalesManagement_SysDev;

/// <summary>Shared lifecycle and screen-constrained placement for management menus.</summary>
internal sealed class ManagementMenuController
{
    private ContextMenu? current;

    internal void Open(ContextMenu menu, FrameworkElement anchor, FrameworkElement client)
    {
        if (!anchor.IsVisible || !anchor.IsLoaded) return;
        Close();
        menu.Closed -= OnClosed;
        menu.Closed += OnClosed;
        menu.QueryCursor -= QueryCursor;
        menu.QueryCursor += QueryCursor;
        menu.PlacementTarget = anchor;
        menu.DataContext = anchor.DataContext;
        OrderRowMenuPlacement.Configure(menu, anchor, client);
        current = menu;
        menu.IsOpen = true;
    }

    internal void Close()
    {
        if (current is { IsOpen: true } menu) menu.IsOpen = false;
    }

    internal void InvalidateAnchor(object anchor)
    {
        if (ReferenceEquals(current?.PlacementTarget, anchor)) Close();
    }

    private void OnClosed(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu { IsOpen: false } menu || !ReferenceEquals(menu, current)) return;
        current = null;
        menu.PlacementTarget = null;
        menu.CustomPopupPlacementCallback = null;
        menu.Closed -= OnClosed;
        menu.QueryCursor -= QueryCursor;
    }

    private static void QueryCursor(object sender, QueryCursorEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var hit = VisualTreeHelper.HitTest(menu, e.GetPosition(menu))?.VisualHit;
        if (hit == null || ItemsControl.ContainerFromElement(menu, hit) is not MenuItem { IsEnabled: false }) return;
        e.Cursor = Cursors.No;
        e.Handled = true;
    }
}

internal static class OrderRowMenuPlacement
{
    private const double Inset = 4;

    internal static void Configure(ContextMenu menu, FrameworkElement anchor, FrameworkElement client)
    {
        var origin = anchor.PointToScreen(new Point());
        var center = anchor.PointToScreen(new Point(anchor.ActualWidth / 2, anchor.ActualHeight / 2));
        var clientArea = new Rect(client.PointToScreen(new Point()), client.PointToScreen((Point)client.RenderSize));
        var workArea = Rect.Intersect(clientArea, RegistrationWindowPlacement.ReadWorkAreaAt(center));
        var bounds = workArea.IsEmpty ? clientArea : workArea;
        var dpi = VisualTreeHelper.GetDpi(anchor);
        menu.MaxWidth = Math.Max(1, Math.Floor(bounds.Width / dpi.DpiScaleX) - 2 * Inset);
        menu.MaxHeight = Math.Max(1, Math.Floor(bounds.Height / dpi.DpiScaleY) - 2 * Inset);
        // WPF passes the callback sizes in screen pixels and applies the anchor origin to the result.
        var gap = new Size(Inset * dpi.DpiScaleX, Inset * dpi.DpiScaleY);
        menu.CustomPopupPlacementCallback = (menuSize, anchorSize, _) =>
            [new CustomPopupPlacement(Calculate(bounds, new Rect(origin, anchorSize), menuSize, gap), PopupPrimaryAxis.None)];
    }

    internal static Point Calculate(Rect bounds, Rect anchor, Size menuSize, Size gap)
    {
        var left = bounds.Left + gap.Width;
        var top = bounds.Top + gap.Height;
        var maxLeft = Math.Max(left, bounds.Right - gap.Width - menuSize.Width);
        var maxTop = Math.Max(top, bounds.Bottom - gap.Height - menuSize.Height);
        var below = anchor.Bottom + gap.Height;
        var above = anchor.Top - gap.Height - menuSize.Height;
        var preferBelow = below <= maxTop || above < top && bounds.Bottom - anchor.Bottom >= anchor.Top - bounds.Top;
        return new Point(Math.Clamp(anchor.Right - menuSize.Width, left, maxLeft) - anchor.Left,
            Math.Clamp(preferBelow ? below : above, top, maxTop) - anchor.Top);
    }
}
