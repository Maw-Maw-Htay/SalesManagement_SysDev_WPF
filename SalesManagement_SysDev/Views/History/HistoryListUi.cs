using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace SalesManagement_SysDev;

internal static class HistoryListUi
{
    internal static (DateTime? From, DateTime? To) DateRange(string? shortcut, DateTime today) => shortcut switch
    {
        "0" => (today, today),
        "1" => (today.AddDays(-6), today),
        "2" => (new DateTime(today.Year, today.Month, 1), today),
        _ => (null, null)
    };

    internal static void MarkShortcut(Panel panel, ToggleButton? selected)
    {
        foreach (var button in panel.Children.OfType<ToggleButton>())
            button.IsChecked = button == selected;
    }

    internal static string Range(int total, int index, int size) =>
        $"{total:N0}件中{(total == 0 ? 0 : index * size + 1):N0}～{Math.Min(total, (index + 1) * size):N0}件を表示";

    internal static void SetPages(Panel panel, int index, int pages, Action<int> changePage)
    {
        panel.Children.Clear();
        var start = Math.Max(0, Math.Min(index - 1, pages - 3));
        for (var current = start; current < Math.Min(start + 3, pages); current++)
        {
            var target = current;
            var button = new Button
            {
                Content = current + 1, Width = 32, Style = (Style)panel.FindResource("OrderPageButton"),
                IsTabStop = current != index, Margin = new(2, 0, 2, 0)
            };
            if (current == index)
            {
                button.SetResourceReference(Control.BackgroundProperty, "OrderListTabActive");
                button.SetResourceReference(Control.BorderBrushProperty, "OrderListTabActive");
                button.Foreground = Brushes.White;
            }
            AutomationProperties.SetName(button, $"{current + 1}ページ{(current == index ? "（表示中）" : "")}");
            button.Click += (_, _) => { if (target != index) changePage(target); };
            panel.Children.Add(button);
        }
    }
}
