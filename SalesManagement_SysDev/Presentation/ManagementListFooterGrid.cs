using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

public sealed class ManagementListFooterGrid : Grid
{
    public ManagementListFooterGrid()
    {
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
    }

    protected override Size MeasureOverride(Size constraint)
    {
        // Keep the page controls centered between the range and the page size.
        // When there is only room for the outer groups, put navigation on its own row.
        if (Children.Count == 3)
        {
            var range = Children[0];
            var navigation = Children[1];
            var pageSize = Children[2];
            var unconstrained = new Size(double.PositiveInfinity, double.PositiveInfinity);
            range.Measure(unconstrained);
            navigation.Measure(unconstrained);
            pageSize.Measure(unconstrained);
            var sideWidth = Math.Max(Math.Min(range.DesiredSize.Width, 160), pageSize.DesiredSize.Width);
            var wrap = constraint.Width < navigation.DesiredSize.Width + 2 * (sideWidth + 6);

            SetColumn(navigation, wrap ? 0 : 1);
            SetColumnSpan(navigation, wrap ? 3 : 1);
            SetRow(navigation, wrap ? 1 : 0);
            SetColumn(pageSize, 2);
            if (navigation is FrameworkElement controls)
                controls.Margin = new Thickness(0, wrap ? 4 : 0, 0, 0);
        }

        return base.MeasureOverride(constraint);
    }
}
