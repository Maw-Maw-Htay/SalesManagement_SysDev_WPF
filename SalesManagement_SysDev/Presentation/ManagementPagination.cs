using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

internal static class ManagementPagination
{
    internal static void Arrange(FrameworkElement controls, FrameworkElement range, bool wrap)
    {
        Grid.SetRow(controls, wrap ? 1 : 0);
        Grid.SetColumn(controls, wrap ? 0 : 1);
        Grid.SetColumnSpan(controls, wrap ? 3 : 1);
        Grid.SetColumnSpan(range, wrap ? 2 : 1);
        controls.Margin = new Thickness(0, wrap ? 5 : 0, 0, 0);
    }

    internal static IEnumerable<OrderPageLink> Build(int current, int count)
    {
        var start = Math.Clamp(current - 2, 1, Math.Max(1, count - 4));
        var numbers = Enumerable.Range(start, Math.Min(5, count)).Append(1).Append(count).Distinct().Order();
        var previous = 0;
        foreach (var number in numbers)
        {
            if (number - previous > 1) yield return new OrderPageLink(0, false);
            yield return new OrderPageLink(number, number == current);
            previous = number;
        }
    }
}
