using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace SalesManagement_SysDev;

/// <summary>Responsive home bar chart with rounded currency ticks and measured date labels.</summary>
public sealed class HomeSalesChart : FrameworkElement
{
    private readonly List<(Rect Bounds, HomeSalesPoint Point)> bars = [];
    private readonly ToolTip barTip = new() { Placement = PlacementMode.Mouse, IsHitTestVisible = false };
    private HomeSalesPoint? hoveredPoint;

    public HomeSalesChart()
    {
        barTip.PlacementTarget = this;
        Unloaded += (_, _) => ClearHover();
    }

    private void ClearHover()
    {
        hoveredPoint = null;
        barTip.IsOpen = false;
    }

    private void UpdateHover(Point position)
    {
        var point = bars.FirstOrDefault(bar => bar.Bounds.Contains(position)).Point;
        if (Equals(point, hoveredPoint)) return;
        ClearHover();
        if (point == null) return;
        hoveredPoint = point;
        barTip.Content = $"{point.Date:yyyy/MM/dd}\n売上：¥{point.Amount:#,0.############################}";
        barTip.IsOpen = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UpdateHover(e.GetPosition(this));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        ClearHover();
    }

    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points),
        typeof(IReadOnlyList<HomeSalesPoint>), typeof(HomeSalesChart), new FrameworkPropertyMetadata(null,
            FrameworkPropertyMetadataOptions.AffectsRender, (d, _) =>
            {
                var chart = (HomeSalesChart)d;
                chart.bars.Clear();
                chart.ClearHover();
            }));
    public IReadOnlyList<HomeSalesPoint>? Points { get => (IReadOnlyList<HomeSalesPoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        bars.Clear();
        ClearHover();
        // Make the full chart surface receive mouse movement, including zero-height bars.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var navy = new SolidColorBrush(Color.FromRgb(12, 30, 60));
        FormattedText Text(string text, double size = 11, bool bold = false) => new(text,
            CultureInfo.GetCultureInfo("ja-JP"), FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Yu Gothic UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal,
                FontStretches.Normal), size, navy, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        void Label(string text, double x, double y, double size = 11, bool bold = false) =>
            dc.DrawText(Text(text, size, bold), new Point(x, y));
        if (ActualWidth < 100 || ActualHeight < 80) return;
        if (Points is not { Count: > 0 } points) { Label("表示できる売上データがありません", 8, ActualHeight / 2 - 8); return; }
        var peak = Math.Max(0, (double)points.Max(p => p.Amount));
        var targetStep = Math.Max(1, peak / 3);
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(targetStep)));
        var interval = new[] { 1d, 2d, 5d, 10d }.First(n => n * magnitude >= targetStep) * magnitude;
        var ticks = Math.Max(1, (int)Math.Ceiling(peak / interval));
        var maximum = interval * ticks;
        string Amount(double n) => n >= 10000 ? $"{n / 10000:0.##}万" : n.ToString("N0");
        var left = Math.Max(40, Text(Amount(maximum)).Width + 10);
        var top = 23d; var bottom = ActualHeight - 25; var right = ActualWidth - 8;
        var width = Math.Max(1, right - left); var height = Math.Max(1, bottom - top);
        for (var i = 0; i <= ticks; i++)
        {
            var y = bottom - height * i / ticks;
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(220, 228, 238)), 1) { DashStyle = DashStyles.Dash }, new Point(left, y), new Point(right, y));
            var label = Text(Amount(interval * i));
            dc.DrawText(label, new Point(left - label.Width - 8, y - label.Height / 2));
        }
        var step = width / points.Count;
        // Reserve the last date, then fit earlier dates using their actual text widths.
        var dates = points.Select((p, i) =>
        {
            var label = Text(p.Date.ToString("M/d"), 10);
            var x = Math.Clamp(left + step * (i + .5) - label.Width / 2, left, Math.Max(left, right - label.Width));
            return (Label: label, X: x);
        }).ToArray();
        var previousRight = double.NegativeInfinity;
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i]; var barHeight = Math.Max(0, (double)p.Amount / maximum * height);
            var x = left + step * (i + .15);
            bars.Add((new Rect(x, bottom - Math.Max(4, barHeight), step * .7, Math.Max(4, barHeight)), p));
            dc.DrawRoundedRectangle(new SolidColorBrush(i == points.Count - 1 ? Color.FromRgb(0, 97, 171) : Color.FromRgb(149, 199, 241)),
                null, new Rect(x, bottom - barHeight, step * .7, barHeight), 3, 3);
            var amount = Text(Amount((double)p.Amount), 11, i == points.Count - 1);
            if (step >= amount.Width + 8 && (points.Count <= 7 || p.Amount > 0))
                dc.DrawText(amount, new Point(left + step * (i + .5) - amount.Width / 2, bottom - barHeight - 20));
            var date = dates[i];
            var last = i == points.Count - 1;
            if (date.X >= previousRight + 10 && (last || date.X + date.Label.Width + 10 <= dates[^1].X))
            {
                dc.DrawText(date.Label, new Point(date.X, bottom + 5));
                previousRight = date.X + date.Label.Width;
            }
        }
        if (points.All(p => p.Amount == 0)) Label("この期間の売上はありません", left + 8, top);
    }
}
