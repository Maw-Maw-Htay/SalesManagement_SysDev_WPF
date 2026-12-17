using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace SalesManagement_SysDev;

/// <summary>Dependency-free responsive home bar chart, including zero-value dates.</summary>
public sealed class HomeSalesChart : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points),
        typeof(IReadOnlyList<HomeSalesPoint>), typeof(HomeSalesChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public IReadOnlyList<HomeSalesPoint>? Points { get => (IReadOnlyList<HomeSalesPoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        ToolTip = null;
        var navy = new SolidColorBrush(Color.FromRgb(12, 30, 60));
        void Label(string text, double x, double y, double size = 11, bool bold = false)
        {
            var formatted = new FormattedText(text, CultureInfo.GetCultureInfo("ja-JP"), FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Yu Gothic UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal,
                    FontStretches.Normal), size, navy, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(formatted, new Point(x, y));
        }
        if (ActualWidth < 80 || ActualHeight < 60) return;
        if (Points is not { Count: > 0 } points) { Label("表示できる売上データがありません", 8, ActualHeight / 2 - 8); return; }
        var left = 47d; var top = 23d; var bottom = ActualHeight - 25; var width = ActualWidth - left - 8;
        var height = Math.Max(1, bottom - top);
        var maximum = Math.Max(1m, points.Max(p => p.Amount));
        string Amount(decimal n) => n >= 10000 ? $"{n / 10000:0.#}万" : n.ToString("N0");
        for (var i = 0; i <= 3; i++)
        {
            var y = bottom - height * i / 3;
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(220, 228, 238)), 1) { DashStyle = DashStyles.Dash }, new Point(left, y), new Point(ActualWidth - 8, y));
            Label(Amount(maximum * i / 3), 0, y - 8);
        }
        var step = width / points.Count;
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i]; var barHeight = Math.Max(0, (double)(p.Amount / maximum) * height);
            var x = left + step * i + step * .15;
            dc.DrawRoundedRectangle(new SolidColorBrush(i == points.Count - 1 ? Color.FromRgb(0, 97, 171) : Color.FromRgb(149, 199, 241)),
                null, new Rect(x, bottom - barHeight, step * .7, barHeight), 3, 3);
            if (points.Count <= 7) Label(Amount(p.Amount), x, bottom - barHeight - 20, 11, i == points.Count - 1);
            if (points.Count <= 7 || i % 5 == 0 || i == points.Count - 1) Label(p.Date.ToString("M/d"), x, bottom + 5, 10);
        }
        if (points.All(p => p.Amount == 0)) Label("この期間の売上はありません", left + 8, top);
        ToolTip = string.Join("\n", points.Select(p => $"{p.Date:M/d}　¥{p.Amount:N0}"));
    }
}
