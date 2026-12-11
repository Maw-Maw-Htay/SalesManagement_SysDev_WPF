using System.Globalization;
using System.IO;
using System.Text;

namespace SalesManagement_SysDev;

internal static class OrderExportPdf
{
    internal static async Task WriteAsync(Stream output, IAsyncEnumerable<OrderExportRow>? list,
        IAsyncEnumerable<OrderExportRow>? details, DateTime exportDate, string scopeLabel, CancellationToken token)
    {
        var report = new Report(output);
        if (list != null)
        {
            report.StartSection(details: false);
            await foreach (var row in list.WithCancellation(token).ConfigureAwait(false)) report.AddListRow(row, token);
        }
        if (details != null)
        {
            report.StartSection(details: true);
            await foreach (var row in details.WithCancellation(token).ConfigureAwait(false)) report.AddOrderDetails(row, token);
        }
        token.ThrowIfCancellationRequested();
        var title = list == null ? "受注明細表" : details == null ? "受注一覧表" : "受注一覧・受注明細";
        report.Finish(title, exportDate, scopeLabel, token);
    }

    private sealed class Report
    {
        private const double Margin = 29;
        private const double TableWidth = 784;
        private const double TableTop = 509;
        private const double TableBottom = 44;
        private const double HeaderHeight = 25;
        private const double LineHeight = 13;
        private const double FontSize = 9.25;
        private const string Navy = "0.024 0.102 0.239";
        private const string Ink = "0.10 0.16 0.25";
        private static readonly double[] ListWidths = [91, 70, 74, 62, 139, 44, 68, 77, 101, 58];
        private static readonly double[] DetailWidths = [138, 351, 67, 106, 122];
        private static readonly string[] DetailHeaders = ["商品コード", "商品名", "数量", "販売単価", "小計"];

        private readonly PdfDocumentWriter pdf;
        private readonly OrderPdfText text;
        private readonly int pagesId;
        private readonly int resourcesId;
        private readonly int summaryId;
        private readonly List<int> pages = [];
        private readonly StringBuilder content = new(16384);
        private bool pageStarted;
        private bool details;
        private string[]? groupHeading;
        private int listCount;
        private int detailOrderCount;
        private int rowCount;
        private double top;
        private double[] Widths => details ? DetailWidths : ListWidths;

        public Report(Stream output)
        {
            pdf = new PdfDocumentWriter(output);
            text = new OrderPdfText(pdf);
            pagesId = pdf.ReserveObject();
            resourcesId = pdf.ReserveObject();
            summaryId = pdf.ReserveObject();
        }

        public void StartSection(bool details)
        {
            if (pageStarted) EndPage();
            this.details = details;
            groupHeading = null;
            rowCount = 0;
            StartPage();
            pageStarted = true;
        }

        public void AddListRow(OrderExportRow row, CancellationToken token)
        {
            DrawRow([row.Number, row.OrderDateText, row.DeliveryDateText, row.CustomerCode, row.Customer,
                row.LineCount.ToString("N0", CultureInfo.InvariantCulture), row.EmployeeName, row.Office, Yen(row.Total), row.Status], token);
            listCount++;
        }

        public void AddOrderDetails(OrderExportRow row, CancellationToken token)
        {
            groupHeading = null;
            var identity = $"{row.Number}　受注日 {row.OrderDateText}　顧客 {row.CustomerCode} {row.Customer}";
            var totals = $"営業所 {row.Office}　担当者 {row.EmployeeName}　税抜小計 {Yen(row.Subtotal)}　受注合計（税込） {Yen(row.Total)}";
            var heading = text.Wrap(identity, FontSize, TableWidth - 16).Select(line => line.Text).Take(3).Append(totals).ToArray();
            if (AvailableLines < heading.Length + 3) NextPage();
            groupHeading = heading;
            DrawGroupHeading();
            if (row.Lines.Count == 0)
                DrawRow(["", "出力対象の明細はありません。", "", "", ""], token, keepTogether: false);
            else
            {
                var first = true;
                foreach (var line in row.Lines)
                {
                    DrawRow([line.ProductCode, line.ProductName, line.Quantity.ToString("N0", CultureInfo.InvariantCulture),
                        line.UnitPrice is decimal price ? Yen(price, unitPrice: true) : "", Yen(line.Subtotal)], token, keepTogether: !first);
                    first = false;
                }
            }
            detailOrderCount++;
        }

        private static string Yen(decimal value, bool unitPrice = false) => value.ToString(unitPrice
            ? "¥#,##0.00;-¥#,##0.00;¥0.00" : "¥#,##0;-¥#,##0;¥0", CultureInfo.InvariantCulture);

        private void DrawRow(string[] fields, CancellationToken token, bool keepTogether = true)
        {
            var widths = Widths;
            var cells = fields.Select((field, index) => text.Wrap(field, FontSize, widths[index] - 10)).ToArray();
            var lines = cells.Max(cell => cell.Count);
            var groupHeight = groupHeading == null ? 0 : groupHeading.Length * LineHeight + 9;
            if (keepTogether && lines > AvailableLines && lines <= (TableTop - HeaderHeight - TableBottom - 8 - groupHeight) / LineHeight)
                NextPage();

            var offset = 0;
            while (offset < lines)
            {
                token.ThrowIfCancellationRequested();
                if (AvailableLines == 0) NextPage();
                var count = Math.Min(AvailableLines, lines - offset);
                var height = count * LineHeight + 8;
                var bottom = top - height;
                if (rowCount % 2 == 1)
                    content.AppendLine(FormattableString.Invariant($"0.957 0.972 0.992 rg {Margin} {bottom} {TableWidth} {height} re f"));

                var left = Margin;
                for (var column = 0; column < cells.Length; column++)
                {
                    var linesInCell = cells[column];
                    var last = Math.Min(linesInCell.Count, offset + count);
                    for (var index = offset; index < last; index++)
                    {
                        var line = linesInCell[index];
                        var rightAlign = details ? column >= 2 : column is 5 or 8;
                        var x = rightAlign ? left + widths[column] - 5 - line.Width * FontSize : left + 5;
                        text.Draw(content, line.Text, FontSize, x, top - 13 - (index - offset) * LineHeight, Ink);
                    }
                    left += widths[column];
                }
                Rule(bottom);
                top = bottom;
                offset += count;
            }
            rowCount++;
        }

        private int AvailableLines => Math.Max(0, (int)((top - TableBottom - 8) / LineHeight));

        private void StartPage()
        {
            text.Draw(content, details ? "受注明細表" : "受注一覧表", 21, Margin, 554, Navy);
            content.AppendLine(FormattableString.Invariant($"q 1 0 0 1 {Margin} 531 cm /Summary Do Q"));
            top = TableTop - HeaderHeight;
            content.AppendLine(FormattableString.Invariant($"{Navy} rg {Margin} {top} {TableWidth} {HeaderHeight} re f"));
            var left = Margin;
            var widths = Widths;
            var headers = details ? DetailHeaders : OrderExportService.Headers;
            for (var i = 0; i < widths.Length; i++)
            {
                var size = Math.Min(FontSize, (widths[i] - 10) / text.Measure(headers[i]));
                text.Draw(content, headers[i], size, left + 5, top + 9, "1 1 1");
                left += widths[i];
            }
            if (groupHeading != null) DrawGroupHeading();
        }

        private void DrawGroupHeading()
        {
            var lines = groupHeading!;
            var height = lines.Length * LineHeight + 9;
            var bottom = top - height;
            content.AppendLine(FormattableString.Invariant($"0.86 0.91 0.98 rg {Margin} {bottom} {TableWidth} {height} re f"));
            for (var i = 0; i < lines.Length; i++)
                text.Draw(content, lines[i], FontSize, Margin + 6, top - 14 - i * LineHeight, Navy);
            top = bottom;
        }

        private void NextPage()
        {
            EndPage();
            StartPage();
        }

        private void Rule(double y) => content.AppendLine(FormattableString.Invariant($"0.82 0.87 0.92 RG 0.4 w {Margin} {y} m {Margin + TableWidth} {y} l S"));

        private void EndPage()
        {
            Rule(37);
            var pageLabel = $"{pages.Count + 1} ページ";
            text.Draw(content, pageLabel, 9, Margin + TableWidth - text.Measure(pageLabel) * 9, 23, Ink);
            var contentsId = pdf.ReserveObject();
            pdf.WriteStream(contentsId, "", Encoding.ASCII.GetBytes(content.ToString()));
            var pageId = pdf.ReserveObject();
            pdf.WriteObject(pageId, $"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 841.89 595.28] /Resources {resourcesId} 0 R /Contents {contentsId} 0 R >>");
            pages.Add(pageId);
            content.Clear();
        }

        public void Finish(string title, DateTime exportDate, string scopeLabel, CancellationToken token)
        {
            EndPage();
            // Every page refers to this form, with the count from the actual exported orders.
            var count = Math.Max(listCount, detailOrderCount);
            text.Draw(content, FormattableString.Invariant($"出力日時  {exportDate:yyyy/MM/dd HH:mm}     対象  {scopeLabel}     件数  {count:N0} 件"), 10, 0, 0, Ink);
            text.WriteFonts(token);
            pdf.WriteStream(summaryId, $"/Type /XObject /Subtype /Form /BBox [0 -4 {TableWidth} 15] /Resources << {text.FontResources} >>",
                Encoding.ASCII.GetBytes(content.ToString()));
            pdf.WriteObject(resourcesId, $"<< {text.FontResources} /XObject << /Summary {summaryId} 0 R >> >>");
            pdf.WriteObject(pagesId, $"<< /Type /Pages /Count {pages.Count} /Kids [{string.Join(' ', pages.Select(pdf.Reference))}] >>");
            pdf.Finish(pagesId, title);
        }
    }
}
