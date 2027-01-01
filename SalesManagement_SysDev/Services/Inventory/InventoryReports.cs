using System.Data;
using System.IO;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace SalesManagement_SysDev;

internal enum InventoryReportKind { List, CountSheet, Shortage }
internal sealed record InventoryReportRow(InventoryRowData Stock, InventoryReorderMode? Mode, int? Replenishment, bool SettingsAvailable = true);
internal sealed record InventoryReportData(IReadOnlyList<InventoryReportRow> Search, IReadOnlyList<InventoryReportRow> All,
    IReadOnlyList<InventoryReportRow> Selected, bool SettingsAvailable)
{
    internal IReadOnlyList<InventoryReportRow> Rows(OrderExportScope scope, InventoryReportKind kind)
    {
        var rows = scope switch { OrderExportScope.Selected => Selected, OrderExportScope.AllOrders => All, _ => Search };
        return kind == InventoryReportKind.Shortage ? rows.Where(x => x.Stock.Condition is InventoryCondition.Low or InventoryCondition.Empty).ToArray() : rows;
    }
}

internal sealed record InventoryReportActor(MEmployee Session, int Id, int Office, string Role)
{
    internal static InventoryReportActor Capture()
    {
        if (!InventoryService.CanView || AppSession.Employee is not { Po.PoFlag: 0 } employee)
            throw new UnauthorizedAccessException("在庫を出力する権限がありません。");
        return new(employee, employee.EmId, employee.SoId, AppSession.Role);
    }
    internal void EnsureCurrent()
    {
        var current = Capture();
        if (!ReferenceEquals(current.Session, Session) || current.Id != Id || current.Office != Office || current.Role != Role)
            throw new UnauthorizedAccessException("ログイン情報が変更されました。ログインし直してください。");
    }
    internal void Verify(SalesManagementContext db)
    {
        EnsureCurrent();
        if (WarehouseActorResolver.Resolve(db, Id) is not { } actor || actor.OfficeId != Office || actor.RoleName != Role)
            throw new UnauthorizedAccessException("在庫管理の権限を確認できません。ログインし直してください。");
    }
    internal void Verify() { using var db = new SalesManagementContext(); Verify(db); }
}

internal static class InventoryReports
{
    internal static string Title(InventoryReportKind kind) => kind switch
    { InventoryReportKind.CountSheet => "実地棚卸表", InventoryReportKind.Shortage => "在庫不足リスト", _ => "在庫一覧表" };
    internal static IReadOnlyList<string> Headers(InventoryReportKind kind) => kind switch
    {
        InventoryReportKind.CountSheet => ["商品コード", "商品名", "型番", "システム在庫数", "実在庫数", "差異", "備考"],
        InventoryReportKind.Shortage => ["商品コード", "商品名", "メーカー", "現在庫数", "安全在庫数", "不足数量", "未入庫数量", "補充数量", "在庫状態"],
        _ => ["商品コード", "商品名", "カテゴリ", "メーカー", "現在庫数", "安全在庫数", "未入庫数量", "発注方式", "在庫状態", "最終更新日時"]
    };
    internal static int[] Widths(InventoryReportKind kind) => kind switch
    { InventoryReportKind.CountSheet => [17, 38, 22, 16, 16, 16, 35], InventoryReportKind.Shortage => [17, 36, 25, 14, 14, 14, 14, 14, 17], _ => [17, 36, 32, 25, 14, 14, 14, 16, 15, 23] };
    internal static bool Supports(InventoryReportKind kind, OrderExportFormat format) => Enum.IsDefined(kind) && Enum.IsDefined(format)
        && (kind != InventoryReportKind.CountSheet || format == OrderExportFormat.Pdf);

    internal static async Task<InventoryReportData> ReadAsync(InventoryFilters filters, IReadOnlyCollection<int> selected,
        InventoryReportActor actor, CancellationToken token)
    {
        using var db = new SalesManagementContext();
        actor.Verify(db);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var allFilters = filters with { QuickSearch = "", Code = "", Name = "", Maker = "", Category = "", Minimum = null, Maximum = null, Condition = null };
        var all = await InventoryService.ReadPageAsync(db, allFilters, 1, int.MaxValue, false, token);
        var search = await InventoryService.ReadPageAsync(db, filters, 1, int.MaxValue, false, token);
        var outstanding = await PurchaseOrderService.ReadOutstandingPurchaseQuantitiesAsync(db, all.Rows.Select(x => x.ProductId).ToArray());
        token.ThrowIfCancellationRequested();
        using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = tx.GetDbTransaction();
        command.CommandText = "SELECT CASE WHEN COL_LENGTH(N'dbo.T_InventorySetting',N'ProductId') IS NOT NULL AND COL_LENGTH(N'dbo.T_InventorySetting',N'Mode') IS NOT NULL AND COL_LENGTH(N'dbo.T_InventorySetting',N'OrderQuantity') IS NOT NULL THEN 1 ELSE 0 END";
        var available = (int)(await command.ExecuteScalarAsync(token))! == 1;
        var settings = available ? await db.InventorySettings.AsNoTracking().Select(x => new { x.ProductId, x.Mode, x.OrderQuantity }).ToDictionaryAsync(x => x.ProductId, token) : [];
        InventoryReportRow Map(InventoryRowData row)
        {
            settings.TryGetValue(row.ProductId, out var setting);
            return new(row with { OutstandingPurchaseQuantity = outstanding.GetValueOrDefault(row.ProductId) }, setting?.Mode,
                setting?.Mode == InventoryReorderMode.FixedQuantity ? setting.OrderQuantity : null, available);
        }
        var searchRows = search.Rows.Select(Map).ToArray();
        var selectedIds = selected.ToHashSet();
        actor.Verify(db);
        await tx.CommitAsync(token);
        return new(searchRows, all.Rows.Select(Map).ToArray(), searchRows.Where(x => selectedIds.Contains(x.Stock.ProductId)).ToArray(), available);
    }

    internal static ReportCell[] Cells(InventoryReportRow row, InventoryReportKind kind)
    {
        var s = row.Stock;
        ReportCell Text(string value) => new(value);
        ReportCell Number(long? value) => value is long quantity ? ReportCell.Numeric(quantity) : new("未設定");
        var mode = !row.SettingsAvailable ? "取得不可（設定未準備）" : row.Mode switch { InventoryReorderMode.FixedQuantity => "定量発注", InventoryReorderMode.Periodic => "定期発注", _ => "未設定" };
        return kind switch
        {
            InventoryReportKind.CountSheet => [Text(s.DisplayCode), Text(s.ProductName), Text(s.ModelNumber), Number(s.Quantity), Text(""), Text(""), Text("")],
            InventoryReportKind.Shortage => [Text(s.DisplayCode), Text(s.ProductName), Text(s.Maker), Number(s.Quantity), Number(s.SafetyStock),
                Number(s.SafetyStock is int safety && s.Quantity is long quantity ? Math.Max(0L, safety - quantity) : null),
                Number(s.OutstandingPurchaseQuantity), row.SettingsAvailable ? Number(row.Replenishment) : Text("取得不可"), Text(s.ConditionLabel)],
            _ => [Text(s.DisplayCode), Text(s.ProductName), Text(s.Classification), Text(s.Maker), Number(s.Quantity), Number(s.SafetyStock),
                Number(s.OutstandingPurchaseQuantity), Text(mode), Text(s.ConditionLabel), Text(s.LastUpdatedText)]
        };
    }

    internal static async Task WriteAsync(Stream stream, InventoryReportKind kind, OrderExportFormat format,
        IReadOnlyList<InventoryReportRow> rows, DateTime created, string scope, CancellationToken token)
    {
        if (!Supports(kind, format)) throw new OrderExportException("実地棚卸表はPDFのみ対応しています。");
        if (rows.Count == 0) throw new OrderExportException("出力できる在庫がありません。対象範囲を変更してください。");
        if (kind == InventoryReportKind.Shortage && rows.Any(x => x.Stock.Condition is not (InventoryCondition.Low or InventoryCondition.Empty)))
            throw new OrderExportException("在庫不足リストの対象を確認してください。");
        token.ThrowIfCancellationRequested();
        var cells = rows.Select(x => Cells(x, kind)).ToArray();
        if (format == OrderExportFormat.Excel) ManagementWorkbook.WriteTable(stream, Title(kind), Headers(kind), Widths(kind), cells, token);
        else if (format == OrderExportFormat.Csv) await ManagementExportFiles.WriteCsvAsync(stream, Headers(kind), ManagementExportFiles.AsAsyncRows(cells), token);
        else ManagementTableReport.WritePdf(stream, Definition(kind, cells, created, scope), token);
    }
    internal static ManagementTableDefinition Definition(InventoryReportKind kind, IReadOnlyList<ReportCell[]> rows, DateTime created, string scope) =>
        new(Title(kind), Headers(kind), Widths(kind), rows, created, scope,
            kind == InventoryReportKind.CountSheet ? "棚卸日：________________　担当者：________________　確認者：________________" : null,
            "在庫は商品単位（倉庫・営業所別残高の記録なし）", kind == InventoryReportKind.CountSheet ? 36 : 23);
}
