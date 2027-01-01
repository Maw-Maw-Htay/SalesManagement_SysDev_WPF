using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace SalesManagement_SysDev;

internal sealed record ReportCell(string Text, decimal? Number = null, bool QuoteText = true)
{
    internal static ReportCell Numeric(decimal value) => new(value.ToString(CultureInfo.InvariantCulture), value);
}

internal static class ManagementWorkbook
{
    internal const string Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly UTF8Encoding Utf8 = new(false);
    internal static void WriteTable(Stream output, string title, IReadOnlyList<string> headers, IReadOnlyList<int> widths,
        IReadOnlyList<ReportCell[]> rows, CancellationToken token)
    {
        using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        var names = new List<string>();
        const int limit = 1_048_575;
        for (var offset = 0; offset < Math.Max(1, rows.Count); offset += limit)
        {
            token.ThrowIfCancellationRequested();
            names.Add(offset == 0 ? title : $"{title} {names.Count + 1}");
            using var entry = archive.CreateEntry($"xl/worksheets/sheet{names.Count}.xml", CompressionLevel.Fastest).Open();
            using var xml = XmlWriter.Create(entry, new XmlWriterSettings { Encoding = Utf8, NewLineHandling = NewLineHandling.Entitize });
            StartSheet(xml, headers, widths);
            var count = Math.Min(limit, rows.Count - offset);
            for (var index = 0; index < count; index++)
            {
                token.ThrowIfCancellationRequested();
                var number = (index + 2).ToString(CultureInfo.InvariantCulture);
                xml.WriteStartElement("row", Spreadsheet); xml.WriteAttributeString("r", number);
                for (var column = 0; column < headers.Count; column++)
                {
                    var cell = rows[offset + index][column];
                    if (cell.Number is decimal value) NumberCell(xml, (char)('A' + column), number, value, "4");
                    else TextCell(xml, (char)('A' + column), number, cell.Text, "5");
                }
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
            xml.WriteStartElement("autoFilter", Spreadsheet);
            xml.WriteAttributeString("ref", $"A1:{(char)('A' + headers.Count - 1)}{count + 1}");
            xml.WriteEndElement(); xml.WriteEndElement();
        }
        WritePackageParts(archive, names);
    }
    internal static void StartSheet(XmlWriter xml, IReadOnlyList<string> headers, IReadOnlyList<int> widths)
    {
        xml.WriteStartDocument();
        xml.WriteStartElement("worksheet", Spreadsheet);
        xml.WriteRaw("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\" activeCell=\"A2\" sqref=\"A2\"/></sheetView></sheetViews>");
        xml.WriteStartElement("cols", Spreadsheet);
        for (var i = 0; i < widths.Count; i++)
        {
            xml.WriteStartElement("col", Spreadsheet);
            var column = (i + 1).ToString(CultureInfo.InvariantCulture);
            xml.WriteAttributeString("min", column);
            xml.WriteAttributeString("max", column);
            xml.WriteAttributeString("width", widths[i].ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("customWidth", "1");
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
        xml.WriteStartElement("sheetData", Spreadsheet);
        xml.WriteStartElement("row", Spreadsheet);
        xml.WriteAttributeString("r", "1");
        xml.WriteAttributeString("ht", "25");
        xml.WriteAttributeString("customHeight", "1");
        for (var column = 0; column < headers.Count; column++)
            TextCell(xml, (char)('A' + column), "1", headers[column], "1");
        xml.WriteEndElement();
    }
    internal static void NumberCell(XmlWriter xml, char column, string row, decimal value, string style)
    {
        xml.WriteStartElement("c", Spreadsheet);
        xml.WriteAttributeString("r", column + row);
        xml.WriteAttributeString("s", style);
        xml.WriteElementString("v", Spreadsheet, value.ToString(CultureInfo.InvariantCulture));
        xml.WriteEndElement();
    }
    internal static void TextCell(XmlWriter xml, char column, string row, string value, string? style = null)
    {
        xml.WriteStartElement("c", Spreadsheet);
        xml.WriteAttributeString("r", column + row);
        xml.WriteAttributeString("t", "inlineStr");
        if (style != null) xml.WriteAttributeString("s", style);
        xml.WriteStartElement("is", Spreadsheet);
        xml.WriteStartElement("t", Spreadsheet);
        xml.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
        xml.WriteString(SpreadsheetText(value));
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static string SpreadsheetText(string value)
    {
        StringBuilder? escaped = null;
        var next = 0;
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsSurrogatePair(value, i)) { i++; continue; }
            var ch = value[i];
            var literalEscape = ch == '_' && i + 6 < value.Length && value[i + 1] == 'x' && value[i + 6] == '_'
                && ushort.TryParse(value.AsSpan(i + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);
            if (!literalEscape && XmlConvert.IsXmlChar(ch)) continue;
            escaped ??= new StringBuilder(value.Length + 8);
            escaped.Append(value, next, i - next);
            escaped.Append(char.IsSurrogate(ch) ? "\uFFFD" : $"_x{(int)ch:X4}_");
            next = i + 1;
        }
        return escaped == null ? value : escaped.Append(value, next, value.Length - next).ToString();
    }

    internal static void WritePackageParts(ZipArchive archive, IReadOnlyList<string> names)
    {
        var types = new StringBuilder("""
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
            <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
            <Default Extension="xml" ContentType="application/xml"/>
            <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
            <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
            """);
        var workbook = new StringBuilder($"<workbook xmlns=\"{Spreadsheet}\" xmlns:r=\"{OfficeRelationships}\"><bookViews><workbookView/></bookViews><sheets>");
        var workbookRels = new StringBuilder($"<Relationships xmlns=\"{Relationships}\"><Relationship Id=\"styles\" Type=\"{OfficeRelationships}/styles\" Target=\"styles.xml\"/>");
        for (var i = 1; i <= names.Count; i++)
        {
            types.Append($"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            workbook.Append($"<sheet name=\"{names[i - 1]}\" sheetId=\"{i}\" r:id=\"sheet{i}\"/>");
            workbookRels.Append($"<Relationship Id=\"sheet{i}\" Type=\"{OfficeRelationships}/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>");
        }
        WritePart("[Content_Types].xml", types.Append("</Types>").ToString());
        WritePart("_rels/.rels", $"<Relationships xmlns=\"{Relationships}\"><Relationship Id=\"workbook\" Type=\"{OfficeRelationships}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        WritePart("xl/workbook.xml", workbook.Append("</sheets></workbook>").ToString());
        WritePart("xl/_rels/workbook.xml.rels", workbookRels.Append("</Relationships>").ToString());
        WritePart("xl/styles.xml", Styles);

        void WritePart(string name, string value)
        {
            using var part = new StreamWriter(archive.CreateEntry(name, CompressionLevel.Fastest).Open(), Utf8);
            part.Write(value);
        }
    }

    private const string Styles = """
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <numFmts count="3"><numFmt numFmtId="164" formatCode="yyyy/mm/dd"/><numFmt numFmtId="165" formatCode="&quot;¥&quot;#,##0"/><numFmt numFmtId="166" formatCode="&quot;¥&quot;#,##0.00"/></numFmts>
          <fonts count="2"><font><sz val="11"/><name val="Yu Gothic"/></font><font><b/><sz val="11"/><color rgb="FF0B234A"/><name val="Yu Gothic"/></font></fonts>
          <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFDCE8FC"/><bgColor indexed="64"/></patternFill></fill></fills>
          <borders count="2"><border><left/><right/><top/><bottom/><diagonal/></border><border><left/><right/><top/><bottom style="thin"><color rgb="FFB4C8E4"/></bottom><diagonal/></border></borders>
          <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
          <cellXfs count="7">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
            <xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
            <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="3" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1"><alignment wrapText="1"/></xf>
            <xf numFmtId="166" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
          </cellXfs>
          <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;
}
