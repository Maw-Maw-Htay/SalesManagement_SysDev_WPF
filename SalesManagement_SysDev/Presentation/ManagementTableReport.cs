using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SalesManagement_SysDev;

internal sealed record ManagementTableDefinition(string Title, IReadOnlyList<string> Headers, IReadOnlyList<int> Widths,
    IReadOnlyList<ReportCell[]> Rows, DateTime Created, string Scope, string? EntryFields, string Note, double MinimumRowHeight = 23);
internal sealed record ReportText(string Text, double X, double Y, double Size, bool White = false);
internal sealed record ReportRule(double X1, double Y1, double X2, double Y2);
internal sealed class ReportPage
{
    internal List<ReportText> Texts { get; } = [];
    internal List<ReportRule> Rules { get; } = [];
    internal Rect Header { get; set; }
}

// One layout model drives both PDF and the existing WPF printer preview.
internal static class ManagementTableReport
{
    private const double Width = 841.89, Height = 595.276, Scale = 96d / 72;
    private const string Navy = "0.024 0.102 0.239";
    private static IReadOnlyList<ReportPage> Layout(ManagementTableDefinition report, Rect area, CancellationToken token)
    {
        using var measureStream = new MemoryStream();
        var text = new OrderPdfText(new PdfDocumentWriter(measureStream));
        var left = area.Left / Scale; var top = area.Top / Scale;
        var width = area.Width / Scale; var bottom = area.Bottom / Scale - 22;
        var widths = report.Widths.Select(w => width * w / report.Widths.Sum()).ToArray();
        var pages = new List<ReportPage>();
        ReportPage page = null!; double y = 0;
        void Begin()
        {
            page = new ReportPage(); pages.Add(page);
            page.Texts.Add(new(report.Title, left, top, 16));
            page.Texts.Add(new($"作成日：{report.Created:yyyy/MM/dd HH:mm}　{report.Scope}　{report.Rows.Count:N0}件", left, top + 25, 9));
            page.Texts.Add(new(report.Note, left, top + 40, 8));
            y = top + 59;
            if (report.EntryFields is string fields)
            {
                page.Texts.Add(new(fields, left, y, 10));
                y += 27;
            }
            page.Header = new Rect(left, y, width, 30);
            double x = left;
            for (var i = 0; i < report.Headers.Count; i++)
            {
                var lines = text.Wrap(report.Headers[i], 8, widths[i] - 8);
                for (var j = 0; j < lines.Count; j++) page.Texts.Add(new(lines[j].Text, x + 4, y + 4 + j * 10, 8, true));
                x += widths[i];
            }
            y += 30;
        }
        Begin();
        foreach (var row in report.Rows)
        {
            token.ThrowIfCancellationRequested();
            var lines = row.Select((cell, i) => text.Wrap(cell.Text, 8, widths[i] - 8)).ToArray();
            var height = Math.Max(report.MinimumRowHeight, lines.Max(x => x.Count) * 11 + 10);
            if (y + height > bottom) Begin();
            if (y + height > bottom) throw new InvalidOperationException("1行の内容が用紙に収まりません。出力内容を確認してください。");
            var x = left;
            for (var i = 0; i < row.Length; i++)
            {
                for (var j = 0; j < lines[i].Count; j++)
                {
                    var line = lines[i][j];
                    var at = row[i].Number.HasValue ? x + widths[i] - 4 - line.Width * 8 : x + 4;
                    page.Texts.Add(new(line.Text, at, y + 5 + j * 11, 8));
                }
                page.Rules.Add(new(x, y, x, y + height)); x += widths[i];
            }
            page.Rules.Add(new(x, y, x, y + height));
            y += height; page.Rules.Add(new(left, y, left + width, y));
        }
        for (var i = 0; i < pages.Count; i++)
            pages[i].Texts.Add(new($"{i + 1} / {pages.Count} ページ", left + width - 85, area.Bottom / Scale - 12, 9));
        return pages;
    }

    internal static FixedDocument Create(ManagementTableDefinition report, Rect area, CancellationToken token = default)
    {
        var document = new FixedDocument(); document.DocumentPaginator.PageSize = OrderListReport.Paper;
        foreach (var model in Layout(report, area, token))
        {
            var page = new FixedPage { Width = OrderListReport.Paper.Width, Height = OrderListReport.Paper.Height,
                Background = Brushes.White, Language = XmlLanguage.GetLanguage("ja-JP") };
            var header = new Rectangle { Width = model.Header.Width * Scale, Height = model.Header.Height * Scale, Fill = AppTheme.Primary };
            FixedPage.SetLeft(header, model.Header.X * Scale); FixedPage.SetTop(header, model.Header.Y * Scale); page.Children.Add(header);
            foreach (var item in model.Texts)
            {
                var label = new TextBlock { Text = item.Text, FontFamily = new FontFamily("Meiryo"), FontSize = item.Size * Scale,
                    Foreground = item.White ? Brushes.White : AppTheme.Primary };
                FixedPage.SetLeft(label, item.X * Scale); FixedPage.SetTop(label, item.Y * Scale); page.Children.Add(label);
            }
            foreach (var line in model.Rules) page.Children.Add(new Line { X1 = line.X1 * Scale, Y1 = line.Y1 * Scale,
                X2 = line.X2 * Scale, Y2 = line.Y2 * Scale, Stroke = Brushes.LightGray, StrokeThickness = .6 });
            var content = new PageContent(); ((IAddChild)content).AddChild(page); document.Pages.Add(content);
        }
        return document;
    }

    internal static void WritePdf(Stream output, ManagementTableDefinition report, CancellationToken token)
    {
        var pages = Layout(report, OrderListReport.DefaultArea, token);
        var pdf = new PdfDocumentWriter(output); var text = new OrderPdfText(pdf);
        var parent = pdf.ReserveObject(); var resources = pdf.ReserveObject(); var ids = new List<int>();
        foreach (var page in pages)
        {
            token.ThrowIfCancellationRequested();
            var data = new StringBuilder(); var h = page.Header;
            data.AppendLine(FormattableString.Invariant($"{Navy} rg {h.X:0.###} {Height - h.Bottom:0.###} {h.Width:0.###} {h.Height:0.###} re f"));
            foreach (var line in page.Rules)
                data.AppendLine(FormattableString.Invariant($"0.78 0.82 0.88 RG 0.4 w {line.X1:0.###} {Height - line.Y1:0.###} m {line.X2:0.###} {Height - line.Y2:0.###} l S"));
            foreach (var item in page.Texts) text.Draw(data, item.Text, item.Size, item.X, Height - item.Y - item.Size, item.White ? "1 1 1" : Navy);
            var stream = pdf.ReserveObject(); pdf.WriteStream(stream, "", Encoding.ASCII.GetBytes(data.ToString()));
            var id = pdf.ReserveObject(); ids.Add(id);
            pdf.WriteObject(id, FormattableString.Invariant($"<< /Type /Page /Parent {pdf.Reference(parent)} /MediaBox [0 0 {Width} {Height}] /Resources {pdf.Reference(resources)} /Contents {pdf.Reference(stream)} >>"));
        }
        text.WriteFonts(token);
        pdf.WriteObject(resources, $"<< {text.FontResources} >>");
        pdf.WriteObject(parent, $"<< /Type /Pages /Count {ids.Count} /Kids [{string.Join(' ', ids.Select(pdf.Reference))}] >>");
        pdf.Finish(parent, report.Title);
    }
}
