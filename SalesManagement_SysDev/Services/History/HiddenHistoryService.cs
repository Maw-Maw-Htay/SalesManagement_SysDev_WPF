using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public sealed record HiddenHistoryRow(string Module, int Id, string Number, string Name, string Reason, DateTimeOffset? HiddenAt)
{
    public string Timestamp => HiddenAt?.ToOffset(TimeSpan.FromHours(9)).ToString("yyyy/MM/dd HH:mm:ss") ?? "未記録";
}

/// <summary>Read-only current hidden records. Identifiers below are a fixed trusted catalog.</summary>
public static class HiddenHistoryService
{
    private sealed record Source(string Module, string Table, string Prefix, string Code, int Digits, string Name,
        string Join = "", string? Office = null);
    private static readonly Source[] Sources =
    [
        new("受注管理", "T_Order", "Or", "ORD-", 6, "c.ClName", "LEFT JOIN dbo.M_Client c ON c.ClID=x.ClID", "x.SoID"),
        new("注文管理", "T_Chumon", "Ch", "CH-", 6, "c.ClName", "LEFT JOIN dbo.M_Client c ON c.ClID=x.ClID", "x.SoID"),
        new("売上管理", "T_Sale", "Sa", "SL-", 4, "c.ClName", "LEFT JOIN dbo.M_Client c ON c.ClID=x.ClID", "x.SoID"),
        new("在庫管理", "T_Stock", "St", "ST-", 6, "p.PrName", "LEFT JOIN dbo.M_Product p ON p.PrID=x.PrID"),
        new("発注管理", "T_Hattyu", "Ha", "PO-", 6, "m.MaName", "LEFT JOIN dbo.M_Maker m ON m.MaID=x.MaID"),
        new("入庫管理", "T_Warehousing", "Wa", "IN-", 6, "m.MaName", "LEFT JOIN dbo.T_Hattyu h ON h.HaID=x.HaID LEFT JOIN dbo.M_Maker m ON m.MaID=h.MaID"),
        new("出庫管理", "T_Syukko", "Sy", "OUT-", 6, "c.ClName", "LEFT JOIN dbo.M_Client c ON c.ClID=x.ClID"),
        new("入荷管理", "T_Arrival", "Ar", "AR-", 6, "c.ClName", "LEFT JOIN dbo.M_Client c ON c.ClID=x.ClID"),
        new("出荷管理", "T_Shipment", "Sh", "SH-", 6, "c.ClName", "LEFT JOIN dbo.M_Client c ON c.ClID=x.ClID"),
        new("顧客管理", "M_Client", "Cl", "C-", 4, "x.ClName", Office: "x.SoID"),
        new("商品管理", "M_Product", "Pr", "P-", 4, "x.PrName"),
        new("社員管理", "M_Employee", "Em", "E-", 4, "x.EmName")
    ];

    // Mirrors the current business screens' permission to view hidden records.
    public static IReadOnlyList<string> GetModules(string role) => Sources.Where(x => role == "管理者"
        || role == "営業" && x.Module is "受注管理" or "注文管理" or "売上管理" or "顧客管理"
        || role == "物流" && x.Module == "商品管理").Select(x => x.Module).ToArray();

    public static async Task<IReadOnlyList<HiddenHistoryRow>> ReadAsync(string module, string keyword = "", CancellationToken token = default)
    {
        using var db = new SalesManagementContext();
        var viewer = await HistoryManagementService.GetAuthorizedViewerAsync(db, token, allowLogistics: true);
        if (module is "" or "すべて")
        {
            var combined = new List<HiddenHistoryRow>();
            foreach (var allowed in GetModules(viewer.Po.PoName))
                combined.AddRange(await ReadAsync(allowed, keyword, token));
            return combined.OrderByDescending(x => x.HiddenAt).ThenBy(x => x.Module).ThenByDescending(x => x.Id).ToArray();
        }
        if (!GetModules(viewer.Po.PoName).Contains(module))
            throw new UnauthorizedAccessException("この業務の非表示データを参照する権限がありません。");
        var source = Sources.Single(x => x.Module == module);
        await db.Database.OpenConnectionAsync(token);
        try
        {
            using var command = db.Database.GetDbConnection().CreateCommand();
            async Task<bool> HasTable(string name)
            {
                command.CommandText = "SELECT CASE WHEN OBJECT_ID(@table, N'U') IS NULL THEN 0 ELSE 1 END";
                command.Parameters.Clear();
                var parameter = command.CreateParameter(); parameter.ParameterName = "@table"; parameter.Value = "dbo." + name;
                command.Parameters.Add(parameter);
                return Convert.ToInt32(await command.ExecuteScalarAsync(token)) == 1;
            }
            var audit = "";
            var date = "CAST(NULL AS datetimeoffset)";
            var reason = module == "在庫管理" ? "CAST(NULL AS nvarchar(max))" : $"x.{source.Prefix}Hidden";
            if (module == "受注管理" && await HasTable("T_OrderOperationHistory"))
            {
                audit = "OUTER APPLY (SELECT TOP(1) RecordedAt FROM dbo.T_OrderOperationHistory WHERE OrderId=x.OrID AND Operation=N'受注非表示' ORDER BY RecordedAt DESC, Id DESC) a";
                date = "a.RecordedAt";
            }
            if (module == "在庫管理" && await HasTable("T_StockHideHistory"))
            {
                audit = "OUTER APPLY (SELECT TOP(1) RecordedAt, Reason FROM dbo.T_StockHideHistory WHERE StID=x.StID ORDER BY RecordedAt DESC, Id DESC) a";
                date = "TODATETIMEOFFSET(a.RecordedAt, '+00:00')"; reason = "a.Reason";
            }
            var flag = $"x.{source.Prefix}Flag";
            var condition = module is "商品管理" or "顧客管理" ? $"{flag} IN (1,2)" : $"{flag}=2";
            var scope = viewer.Po.PoName == "営業" ? $" AND {source.Office}=@office" : "";
            var id = $"x.{source.Prefix}ID";
            var code = $"CONCAT(N'{source.Code}', FORMAT({id}, 'D{source.Digits}'))";
            command.Parameters.Clear();
            foreach (var (name, value) in new (string, object)[] { ("@office", viewer.SoId), ("@keyword", keyword.Trim()) })
            {
                var parameter = command.CreateParameter(); parameter.ParameterName = name; parameter.Value = value; command.Parameters.Add(parameter);
            }
            command.CommandText = $"""
                SELECT {id}, {code}, COALESCE({source.Name}, N'未記録'), {reason}, {date}
                FROM dbo.{source.Table} x {source.Join} {audit}
                WHERE {condition} {scope}
                  AND (@keyword=N'' OR CHARINDEX(@keyword, {code})>0 OR CONVERT(nvarchar(12), {id})=@keyword
                    OR CHARINDEX(@keyword, {source.Name})>0 OR CHARINDEX(@keyword, {reason})>0)
                ORDER BY {(audit.Length == 0 ? "" : date + " DESC, ")}{id} DESC
                """;
            var rows = new List<HiddenHistoryRow>();
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
                rows.Add(new(module, reader.GetInt32(0), reader.GetString(1), reader.GetString(2),
                    reader.IsDBNull(3) || string.IsNullOrWhiteSpace(reader.GetString(3)) ? "未記録" : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4)));
            return rows;
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }
}
