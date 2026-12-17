using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

internal enum OrderExportFormat { Excel, Pdf, Csv }
internal enum OrderExportScope { Selected, SearchResults, AllOrders }
internal enum OrderExportContent { List, Details, Combined }

internal sealed class OrderExportException(string message) : Exception(message);

internal sealed record OrderExportRow(int? OrderId, DateTime? OrderDate, DateTime? DeliveryDate, string CustomerName,
    int LineCount, string EmployeeName, string OfficeName, decimal Subtotal, string Status)
{
    public int? CustomerId { get; init; }
    public Guid? DraftId { get; init; }
    public IReadOnlyList<OrderExportLine> Lines { get; init; } = [];
    public string Number => OrderId is int id ? FormattableString.Invariant($"ORD-{id:000000}")
        : DraftId is Guid draft ? $"未採番（{draft:D}）" : "未採番";
    public string CustomerCode => CustomerId is int id ? CustomerInput.FormatCode(id) : "";
    public string Customer => OrderId == null && string.IsNullOrWhiteSpace(CustomerName) ? "未入力" : CustomerName;
    public string Office => OrderId == null && string.IsNullOrWhiteSpace(OfficeName) ? "未入力" : OfficeName;
    public string OrderDateText => OrderDate?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) ?? "未入力";
    public string DeliveryDateText => DeliveryDate?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) ?? "未設定";
    public decimal Total => Subtotal + OrderTax.Calculate(Subtotal);
}

internal sealed record OrderExportLine(string ProductCode, string ProductName, int Quantity, decimal Subtotal, decimal? DraftUnitPrice)
{
    public decimal? UnitPrice => DraftUnitPrice ?? (Quantity == 0 ? null : Subtotal / Quantity);
}

internal sealed record OrderExportActor(MEmployee Session, int Id, int OfficeId, string Role)
{
    private const string Denied = "受注一覧を保存する権限がありません。";

    public static OrderExportActor Capture()
    {
        if (AppSession.Employee is not { EmFlag: 0, Po: { PoFlag: 0 } position } employee
            || position.PoName is not ("管理者" or "営業")) throw new OrderExportException(Denied);
        return new(employee, employee.EmId, employee.SoId, position.PoName);
    }

    public int? OfficeScope => Role == "管理者" ? null : OfficeId;

    internal async Task VerifyAsync(SalesManagementContext db, CancellationToken token)
    {
        EnsureCurrent();
        var employee = await db.MEmployees.AsNoTracking()
            .Where(e => e.EmId == Id && e.EmFlag == 0 && e.Po.PoFlag == 0)
            .Select(e => new { e.SoId, e.Po.PoName }).SingleOrDefaultAsync(token).ConfigureAwait(false);
        EnsureCurrent();
        if (employee == null || employee.SoId != OfficeId || employee.PoName != Role)
            throw new OrderExportException("ログイン情報が変更されました。ログインし直してください。");
    }

    public void EnsureCurrent()
    {
        var current = Capture();
        if (!ReferenceEquals(current.Session, Session) || current.Id != Id || current.OfficeId != OfficeId || current.Role != Role)
            throw new OrderExportException("ログイン情報が変更されました。ログインし直してください。");
    }
}

internal sealed record OrderExportRequest(OrderListRequest List, OrderExportScope Scope,
    IReadOnlyList<int> OrderIds, IReadOnlyList<Guid> DraftIds, OrderExportActor Actor)
{
    public OrderListRequest EffectiveList => Scope == OrderExportScope.AllOrders
        ? List with { Criteria = new OrderSearchCriteria(), Tab = OrderStatusTab.All }
        : List;
    public string ReportScope => Scope switch
    {
        OrderExportScope.Selected => $"選択した行（{TabLabel(List.Tab)}）",
        OrderExportScope.AllOrders => "すべての受注",
        _ => $"現在の検索結果（{TabLabel(List.Tab)}）"
    };

    internal static string TabLabel(OrderStatusTab tab) => tab switch
    {
        OrderStatusTab.Pending => "未確定",
        OrderStatusTab.Confirmed => "確定済み",
        OrderStatusTab.Hidden => "非表示",
        OrderStatusTab.Draft => "下書き",
        _ => "すべて"
    };
}

internal sealed record OrderExportCounts(int SearchResults, int AllOrders = 0);

internal static class OrderExportService
{
    private static readonly JsonSerializerOptions CacheJson = new() { IgnoreReadOnlyProperties = true };

    internal static IReadOnlyList<string> Headers { get; } =
        ["受注番号", "受注日", "納品希望日", "顧客ID", "顧客名", "明細数", "担当者", "営業所", "受注合計金額（税込）", "受注状態"];
    internal static IReadOnlyList<string> DetailHeaders { get; } =
        ["受注番号", "受注日", "顧客名", "商品コード", "商品名", "数量", "販売単価", "小計"];

    internal static string Extension(OrderExportFormat format) => format switch
    {
        OrderExportFormat.Excel => ".xlsx",
        OrderExportFormat.Pdf => ".pdf",
        OrderExportFormat.Csv => ".csv",
        _ => throw new OrderExportException("Excel、PDF、CSV のいずれかを選んでください。")
    };

    internal static string FormatName(OrderExportFormat format) => format == OrderExportFormat.Excel ? "Excel" : format.ToString().ToUpperInvariant();

    internal static string ValidatePath(string path, OrderExportFormat format)
    {
        var extension = Extension(format);
        if (!Path.IsPathFullyQualified(path) || Path.GetFileName(path).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new OrderExportException("有効な保存場所とファイル名を指定してください。");
        if (!string.Equals(extension, Path.GetExtension(path), StringComparison.OrdinalIgnoreCase))
            throw new OrderExportException($"選択した形式の拡張子（{extension}）をファイル名に指定してください。");
        return Path.GetFullPath(path);
    }

    internal static void ValidateSettings(OrderExportRequest request, OrderExportFormat format, OrderExportContent content)
    {
        ValidateOutput(format, content);
        if (request.List.Tab == OrderStatusTab.History || !Enum.IsDefined(request.List.Tab) || !Enum.IsDefined(request.Scope)
            || request.Scope == OrderExportScope.AllOrders && request.List.Tab == OrderStatusTab.Draft)
            throw new OrderExportException("保存する受注一覧を表示し直してください。");
        if (request.Scope == OrderExportScope.Selected && (request.List.Tab == OrderStatusTab.Draft
            ? request.DraftIds.Count == 0 : request.OrderIds.Count == 0))
            throw new OrderExportException("保存する行を選択してください。");
    }

    private static void ValidateOutput(OrderExportFormat format, OrderExportContent content)
    {
        _ = Extension(format);
        if (!Enum.IsDefined(content) || (format == OrderExportFormat.Csv && content == OrderExportContent.Combined))
            throw new OrderExportException("選択した形式で保存できる出力内容を選んでください。");
    }

    internal static async Task<OrderExportCounts> ReadCountsAsync(OrderListRequest list, OrderExportActor actor, CancellationToken token)
    {
        using var db = new SalesManagementContext();
        await actor.VerifyAsync(db, token).ConfigureAwait(false);
        if (list.Tab != OrderStatusTab.Draft)
        {
            var filtered = OrderListQuery.FilterForExport(db, list, actor.OfficeScope);
            var currentCount = await filtered.CountAsync(token).ConfigureAwait(false);
            var allOrders = OrderListQuery.FilterForExport(db,
                list with { Criteria = new OrderSearchCriteria(), Tab = OrderStatusTab.All }, actor.OfficeScope);
            return new(currentCount, await allOrders.CountAsync(token).ConfigureAwait(false));
        }

        var drafts = await OrderDraftService.ReadExportQueryAsync(db, list, actor.Id, actor.OfficeScope, null, token).ConfigureAwait(false);
        return new(drafts == null ? 0 : await drafts.CountAsync(token).ConfigureAwait(false), 0);
    }

    internal static async Task SaveAsync(OrderExportRequest request, string path, OrderExportFormat format, bool overwrite,
        DateTime exportDate, CancellationToken token, OrderExportContent content = OrderExportContent.List)
    {
        token.ThrowIfCancellationRequested();
        ValidateSettings(request, format, content);
        var destination = ValidatePath(path, format);
        var rows = ReadRowsAsync(request, includeDetails: content != OrderExportContent.List,
            includeSummary: content != OrderExportContent.Details || format == OrderExportFormat.Pdf, token);
        await WriteAtomicallyAsync(destination, overwrite,
            stream => WriteAsync(stream, format, rows, exportDate, token, content, request.ReportScope),
            request.Actor.EnsureCurrent, token).ConfigureAwait(false);
    }

    private static async IAsyncEnumerable<OrderExportRow> ReadRowsAsync(OrderExportRequest request, bool includeDetails,
        bool includeSummary, [EnumeratorCancellation] CancellationToken token)
    {
        using var db = new SalesManagementContext();
        await request.Actor.VerifyAsync(db, token).ConfigureAwait(false);
        var list = request.EffectiveList;
        var selected = request.Scope == OrderExportScope.Selected;
        if (list.Tab != OrderStatusTab.Draft)
        {
            var filtered = OrderListQuery.FilterForExport(db, list, request.Actor.OfficeScope, selected ? request.OrderIds : null);
            var rows = OrderListQuery.ExportRows(db, list, filtered, includeDetails, includeSummary);
            await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(token).ConfigureAwait(false)) yield return row;
            yield break;
        }

        var drafts = await OrderDraftService.ReadExportQueryAsync(db, list, request.Actor.Id, request.Actor.OfficeScope,
            selected ? request.DraftIds : null, token).ConfigureAwait(false);
        if (drafts == null) yield break;
        var draftRows = OrderDraftListQuery.Sort(drafts, list).Select(row => new
        {
            row.DraftId, row.OrderDate, row.DeliveryDate, row.CustomerId, row.CustomerName, row.LineCount,
            row.EmployeeName, row.OfficeName, row.Subtotal,
            Form = includeDetails ? db.OrderDrafts.Where(draft => draft.DraftId == row.DraftId).Select(draft => draft.FormJson).FirstOrDefault() : null
        });
        await foreach (var row in draftRows.AsAsyncEnumerable().WithCancellation(token).ConfigureAwait(false))
        {
            var form = row.Form == null ? null : JsonSerializer.Deserialize<OrderDraftForm>(row.Form);
            yield return new OrderExportRow(null, row.OrderDate, row.DeliveryDate, row.CustomerName,
                row.LineCount, row.EmployeeName, row.OfficeName, row.Subtotal, "下書き")
            {
                CustomerId = row.CustomerId,
                DraftId = row.DraftId,
                Lines = form?.Lines.Select(line => new OrderExportLine(line.ProductCode, line.ProductName,
                    line.Quantity, line.UnitPrice * line.Quantity, line.UnitPrice)).ToArray() ?? []
            };
        }
    }

    internal static async Task WriteAtomicallyAsync(string destination, bool overwrite, Func<Stream, Task> write,
        Action beforeCommit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                await write(stream).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
            }
            beforeCommit();
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    internal static async Task WriteAsync(Stream stream, OrderExportFormat format, IAsyncEnumerable<OrderExportRow> rows,
        DateTime exportDate, CancellationToken token, OrderExportContent content = OrderExportContent.List, string scopeLabel = "すべての受注")
    {
        ValidateOutput(format, content);
        if (format != OrderExportFormat.Csv || content != OrderExportContent.List)
            rows = RequireRows(rows, requireLines: content == OrderExportContent.Details, token);
        if (content != OrderExportContent.Combined)
        {
            if (format == OrderExportFormat.Csv)
                await WriteCsvAsync(stream, rows, content == OrderExportContent.Details, token).ConfigureAwait(false);
            else
                await WriteReportAsync(content == OrderExportContent.List ? rows : null,
                    content == OrderExportContent.Details ? rows : null).ConfigureAwait(false);
            return;
        }

        // Replay the same database result for the second section without holding every order in memory.
        var directory = stream is FileStream file ? Path.GetDirectoryName(file.Name)! : Path.GetTempPath();
        var cachePath = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        await using var cache = new FileStream(cachePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536,
            FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
        await WriteReportAsync(CacheRows(rows, cache, token), ReadCache(cache, token)).ConfigureAwait(false);

        Task WriteReportAsync(IAsyncEnumerable<OrderExportRow>? list, IAsyncEnumerable<OrderExportRow>? details)
            => format == OrderExportFormat.Excel
                ? OrderExportWorkbook.WriteAsync(stream, list, details, token)
                : OrderExportPdf.WriteAsync(stream, list, details, exportDate, scopeLabel, token);
    }

    private static async IAsyncEnumerable<OrderExportRow> RequireRows(IAsyncEnumerable<OrderExportRow> rows, bool requireLines,
        [EnumeratorCancellation] CancellationToken token)
    {
        var any = false;
        var hasLines = false;
        await foreach (var row in rows.WithCancellation(token).ConfigureAwait(false))
        {
            any = true;
            hasLines |= row.Lines.Count > 0;
            yield return row;
        }
        if (!any) throw new OrderExportException("保存対象の受注がありません。一覧と保存対象を確認してください。");
        if (requireLines && !hasLines) throw new OrderExportException("保存対象の受注に出力できる明細がありません。");
    }

    private static async IAsyncEnumerable<OrderExportRow> CacheRows(IAsyncEnumerable<OrderExportRow> rows, Stream cache,
        [EnumeratorCancellation] CancellationToken token)
    {
        await using var writer = new StreamWriter(cache, new UTF8Encoding(false), 16384, leaveOpen: true);
        await foreach (var row in rows.WithCancellation(token).ConfigureAwait(false))
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(row, CacheJson).AsMemory(), token).ConfigureAwait(false);
            yield return row;
        }
    }

    private static async IAsyncEnumerable<OrderExportRow> ReadCache(Stream cache, [EnumeratorCancellation] CancellationToken token)
    {
        cache.Position = 0;
        using var reader = new StreamReader(cache, Encoding.UTF8, false, 16384, leaveOpen: true);
        while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
            yield return JsonSerializer.Deserialize<OrderExportRow>(line, CacheJson)!;
    }

    private static async Task WriteCsvAsync(Stream stream, IAsyncEnumerable<OrderExportRow> rows, bool details, CancellationToken token)
    {
        await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), 8192, leaveOpen: true);
        await writer.WriteLineAsync(string.Join(",", details ? DetailHeaders : Headers).AsMemory(), token).ConfigureAwait(false);
        await foreach (var row in rows.WithCancellation(token).ConfigureAwait(false))
        {
            var number = SpreadsheetCsv.EscapeText(row.Number);
            var customer = SpreadsheetCsv.EscapeText(row.Customer);
            if (details)
            {
                foreach (var item in row.Lines)
                {
                    var line = string.Join(",", number, row.OrderDateText, customer, SpreadsheetCsv.EscapeText(item.ProductCode),
                        SpreadsheetCsv.EscapeText(item.ProductName), item.Quantity.ToString(CultureInfo.InvariantCulture),
                        item.UnitPrice?.ToString(CultureInfo.InvariantCulture) ?? "", item.Subtotal.ToString(CultureInfo.InvariantCulture));
                    await writer.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
                }
            }
            else
            {
                var line = string.Join(",", number, row.OrderDateText, row.DeliveryDateText, SpreadsheetCsv.EscapeText(row.CustomerCode),
                    customer, row.LineCount.ToString(CultureInfo.InvariantCulture), SpreadsheetCsv.EscapeText(row.EmployeeName),
                    SpreadsheetCsv.EscapeText(row.Office), row.Total.ToString(CultureInfo.InvariantCulture), SpreadsheetCsv.EscapeText(row.Status));
                await writer.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
            }
        }
        await writer.FlushAsync(token).ConfigureAwait(false);
    }
}
