using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

internal static class ManagementToolbarLayout
{
    // Use the same breakpoint and spacing as the order management toolbar.
    internal static void Reflow(Grid toolbar, FrameworkElement search, FrameworkElement actions)
    {
        var wrapped = toolbar.ActualWidth < 560;
        Grid.SetRow(actions, wrapped ? 1 : 0);
        Grid.SetColumn(actions, wrapped ? 0 : 1);
        Grid.SetColumnSpan(actions, wrapped ? 2 : 1);
        Grid.SetColumnSpan(search, wrapped ? 2 : 1);
        actions.Margin = wrapped ? new Thickness(0, 6, 0, 0) : new Thickness(8, 0, 0, 0);
    }
}
