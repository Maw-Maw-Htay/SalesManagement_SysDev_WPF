using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using static SalesManagement_SysDev.ManagementWorkbook;

namespace SalesManagement_SysDev;

internal static class OrderExportWorkbook
{
    private const string Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const int SheetRowLimit = 1_048_576;
    private static readonly int[] ListWidths = [20, 14, 15, 12, 38, 10, 20, 22, 26, 14];
    private static readonly int[] DetailWidths = [20, 14, 36, 22, 42, 10, 17, 19];
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    internal static async Task WriteAsync(Stream output, IAsyncEnumerable<OrderExportRow>? list,
        IAsyncEnumerable<OrderExportRow>? details, CancellationToken token)
    {
        using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        var names = new List<string>(2);
        if (list != null)
            await WriteSheetsAsync(archive, names, list, details: false, canSplit: details == null, token).ConfigureAwait(false);
        if (details != null)
            await WriteSheetsAsync(archive, names, details, details: true, canSplit: list == null, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        WritePackageParts(archive, names);
    }

    private static async Task WriteSheetsAsync(ZipArchive archive, List<string> names, IAsyncEnumerable<OrderExportRow> rows,
        bool details, bool canSplit, CancellationToken token)
    {
        var sheetName = details ? "受注明細" : "受注一覧";
        var headers = details ? OrderExportService.DetailHeaders : OrderExportService.Headers;
        await using var records = SheetRows(rows, details, token).GetAsyncEnumerator(token);
        var hasRow = await records.MoveNextAsync().ConfigureAwait(false);
        var sectionSheet = 0;
        do
        {
            token.ThrowIfCancellationRequested();
            names.Add(++sectionSheet == 1 ? sheetName : $"{sheetName} {sectionSheet}");
            using var entry = archive.CreateEntry($"xl/worksheets/sheet{names.Count}.xml", CompressionLevel.Fastest).Open();
            using var xml = XmlWriter.Create(entry, new XmlWriterSettings { Encoding = Utf8, NewLineHandling = NewLineHandling.Entitize });
            StartSheet(xml, headers, details ? DetailWidths : ListWidths);
            var lastRow = 1;
            while (hasRow && lastRow < SheetRowLimit)
            {
                token.ThrowIfCancellationRequested();
                var (row, line) = records.Current;
                var number = (++lastRow).ToString(CultureInfo.InvariantCulture);
                if (line == null) WriteListRow(xml, row, number);
                else WriteDetailRow(xml, row, line, number);
                hasRow = await records.MoveNextAsync().ConfigureAwait(false);
            }
            if (hasRow && !canSplit)
                throw new OrderExportException("Excel のシートに保存できる行数を超えました。保存対象を絞るか、一覧または明細のみを選んでください。");
            xml.WriteEndElement(); // sheetData
            xml.WriteStartElement("autoFilter", Spreadsheet);
            xml.WriteAttributeString("ref", FormattableString.Invariant($"A1:{(char)('A' + headers.Count - 1)}{lastRow}"));
            xml.WriteEndElement();
            xml.WriteEndElement(); // worksheet
        } while (hasRow);
    }

    private static async IAsyncEnumerable<(OrderExportRow Order, OrderExportLine? Line)> SheetRows(
        IAsyncEnumerable<OrderExportRow> rows, bool details, [EnumeratorCancellation] CancellationToken token)
    {
        await foreach (var row in rows.WithCancellation(token).ConfigureAwait(false))
        {
            if (!details) yield return (row, null);
            else
                foreach (var line in row.Lines) yield return (row, line);
        }
    }



    private static void WriteListRow(XmlWriter xml, OrderExportRow row, string number)
    {
        xml.WriteStartElement("row", Spreadsheet);
        xml.WriteAttributeString("r", number);
        TextCell(xml, 'A', number, row.Number, "5");
        DateCell(xml, 'B', number, row.OrderDate, row.OrderDateText);
        DateCell(xml, 'C', number, row.DeliveryDate, row.DeliveryDateText);
        TextCell(xml, 'D', number, row.CustomerCode, "5");
        TextCell(xml, 'E', number, row.Customer, "5");
        NumberCell(xml, 'F', number, row.LineCount, "4");
        TextCell(xml, 'G', number, row.EmployeeName, "5");
        TextCell(xml, 'H', number, row.Office, "5");
        NumberCell(xml, 'I', number, row.Total, "3");
        TextCell(xml, 'J', number, row.Status);
        xml.WriteEndElement();
    }

    private static void WriteDetailRow(XmlWriter xml, OrderExportRow row, OrderExportLine line, string number)
    {
        xml.WriteStartElement("row", Spreadsheet);
        xml.WriteAttributeString("r", number);
        TextCell(xml, 'A', number, row.Number, "5");
        DateCell(xml, 'B', number, row.OrderDate, row.OrderDateText);
        TextCell(xml, 'C', number, row.Customer, "5");
        TextCell(xml, 'D', number, line.ProductCode, "5");
        TextCell(xml, 'E', number, line.ProductName, "5");
        NumberCell(xml, 'F', number, line.Quantity, "4");
        if (line.UnitPrice is decimal price) NumberCell(xml, 'G', number, price, "6");
        else TextCell(xml, 'G', number, "");
        NumberCell(xml, 'H', number, line.Subtotal, "3");
        xml.WriteEndElement();
    }

    private static void DateCell(XmlWriter xml, char column, string row, DateTime? value, string label)
    {
        if (value is not DateTime date || date.Year < 1900)
        {
            TextCell(xml, column, row, label);
            return;
        }
        // Excel's 1900 calendar includes the fictitious 1900/02/29.
        var serial = (int)date.Date.ToOADate() - (date < new DateTime(1900, 3, 1) ? 1 : 0);
        NumberCell(xml, column, row, serial, "2");
    }



}
