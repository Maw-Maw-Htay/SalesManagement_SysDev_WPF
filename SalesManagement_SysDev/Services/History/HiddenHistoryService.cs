using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public sealed record HiddenHistoryRow(string Module, int Id, string Number, string Name, string Reason, DateTimeOffset? HiddenAt,
    int? ActorId = null, string? RecordedActorName = null, string? RecordedOfficeName = null)
{
    public string Timestamp => HiddenAt?.ToOffset(TimeSpan.FromHours(9)).ToString("yyyy/MM/dd HH:mm:ss") ?? "未記録";
    public string ActorName => !string.IsNullOrWhiteSpace(RecordedActorName) ? RecordedActorName
        : ActorId is int id ? $"E-{id:0000}" : "未記録";
    public string OfficeName => string.IsNullOrWhiteSpace(RecordedOfficeName) ? "未記録" : RecordedOfficeName;
}

/// <summary>Read-only current hidden records. Identifiers below are a fixed trusted catalog.</summary>
public static class HiddenHistoryService
{
    public static bool CanRestoreAny => GetRestorableModules(AppSession.Role).Count > 0;

    public static IReadOnlyList<string> GetRestorableModules(string role) => role switch
    {
        "管理者" => ["受注管理", "発注管理", "入庫管理", "在庫管理", "顧客管理", "商品管理"],
        "営業" => CustomerService.CanViewHidden ? ["顧客管理"] : [],
        "物流" => ProductService.CanViewHidden ? ["商品管理"] : [],
        _ => []
    };

    // Only modules with an existing restore operation are selectable. The operation itself
    // rechecks permissions, current state and business constraints in its owning service.
    public static IReadOnlySet<(string Module, int Id)> RestorableRows(IReadOnlyList<HiddenHistoryRow> visibleRows)
    {
        var keys = new HashSet<(string, int)>();
        bool Has(string module) => visibleRows.Any(x => x.Module == module);
        static void TryLoad(Action action)
        {
            try { action(); }
            catch (Exception error) { System.Diagnostics.Trace.TraceError("復元可能な非表示データを確認できませんでした: {0}", error); }
        }
        if (AppSession.IsAdmin)
        {
            // Order restoration is already guarded by BusinessService.SetOrderVisibility.
            foreach (var row in visibleRows.Where(x => x.Module == "受注管理")) keys.Add((row.Module, row.Id));
            if (Has("発注管理") && PurchaseOrderService.CanRestore)
                TryLoad(() => { foreach (var row in PurchaseOrderService.Load().Orders.Where(x => x.ManagementFlag == PurchaseOrderService.HiddenFlag
                    && x.WarehouseFlag == 0 && !x.HasLinkedReceipt)) keys.Add(("発注管理", row.Id)); });
            if (Has("入庫管理") && WarehousingService.CanRestore)
                TryLoad(() => { foreach (var row in WarehousingService.Load().Records.Where(WarehousingService.IsRestorable)) keys.Add(("入庫管理", row.Id)); });
            if (Has("在庫管理") && InventoryService.CanRestore)
                TryLoad(() => { foreach (var row in InventoryService.LoadHiddenStocks()) keys.Add(("在庫管理", row.Id)); });
        }
        if (Has("顧客管理") && CustomerService.CanViewHidden)
            TryLoad(() => { foreach (var row in CustomerService.Load().Customers.Where(x => CustomerService.IsRestorable(x.ManagementFlag, x.HiddenReason)))
                keys.Add(("顧客管理", row.Id)); });
        if (Has("商品管理") && ProductService.CanViewHidden)
            TryLoad(() => { foreach (var row in ProductService.Load().Products.Where(x => ProductService.IsRestorable(x.ManagementFlag)))
                keys.Add(("商品管理", row.Id)); });
        return keys;
    }

    public static (bool Succeeded, string Message) Restore(HiddenHistoryRow row)
    {
        if (AppSession.Employee is not { } actor) return (false, "ログイン状態を確認してください。");
        if (!GetModules(AppSession.Role).Contains(row.Module)
            || !GetRestorableModules(AppSession.Role).Contains(row.Module)
            || !RestorableRows([row]).Contains((row.Module, row.Id)))
            return (false, "このデータを復元する権限がありません。");
        try
        {
            switch (row.Module)
            {
                case "発注管理":
                    var purchase = PurchaseOrderService.Load().Orders.SingleOrDefault(x => x.Id == row.Id);
                    if (purchase == null) break;
                    var purchaseResult = PurchaseOrderService.Restore(actor.EmId, purchase);
                    return (purchaseResult.Succeeded, purchaseResult.Message);
                case "入庫管理":
                    var receipt = WarehousingService.Load().Records.SingleOrDefault(x => x.Id == row.Id);
                    if (receipt == null) break;
                    var receiptResult = WarehousingService.Restore(actor.EmId, receipt);
                    return (receiptResult.Succeeded, receiptResult.Message);
                case "在庫管理":
                    var stock = InventoryService.LoadHiddenStocks().SingleOrDefault(x => x.Id == row.Id);
                    if (stock == null) break;
                    return InventoryService.Restore(stock);
                case "顧客管理":
                    var customer = CustomerService.ReadDetail(row.Id);
                    if (customer == null) break;
                    var customerResult = CustomerService.Restore(actor.EmId, customer);
                    return (customerResult.Succeeded, customerResult.Message);
                case "商品管理":
                    var product = ProductService.ReadDetail(row.Id);
                    if (product == null) break;
                    var productResult = ProductService.Restore(actor.EmId, product);
                    return (productResult.Succeeded, productResult.Message);
            }
            return (false, "このデータは現在の管理状態では復元できません。再読込してください。");
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("非表示データの復元に失敗しました: {0}", error);
            return (false, "復元できませんでした。状態と権限を確認して再読込してください。");
        }
    }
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
        new("入荷管理", "T_Arrival", "Ar", "AR-", 6, "c.ClName", "LEFT JOIN dbo.M_Client c ON c.ClID=x.ClID", "x.SoID"),
        new("出荷管理", "T_Shipment", "Sh", "SH-", 6, "c.ClName", "LEFT JOIN dbo.M_Client c ON c.ClID=x.ClID", "x.SoID"),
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
            var isSales = viewer.Po.PoName == "営業";
            var date = "CAST(NULL AS datetimeoffset)";
            var actorId = "CAST(NULL AS int)";
            var actorName = "CAST(NULL AS nvarchar(100))";
            var officeName = "CAST(NULL AS nvarchar(100))";
            var reason = module == "在庫管理" ? "CAST(NULL AS nvarchar(max))" : $"x.{source.Prefix}Hidden";
            if (module == "受注管理" && await HasTable("T_OrderOperationHistory"))
            {
                var orderScope = isSales ? " AND OfficeId=@office" : "";
                audit = $"OUTER APPLY (SELECT TOP(1) RecordedAt, ActorEmployeeId, ActorName, ActorOfficeName FROM dbo.T_OrderOperationHistory WHERE OrderId=x.OrID AND Operation=N'受注非表示'{orderScope} ORDER BY RecordedAt DESC, Id DESC) a";
                date = "a.RecordedAt";
                actorId = "a.ActorEmployeeId"; actorName = "a.ActorName"; officeName = "a.ActorOfficeName";
            }
            if (module == "在庫管理" && await HasTable("T_StockHideHistory"))
            {
                audit = "OUTER APPLY (SELECT TOP(1) RecordedAt, Reason, EmID FROM dbo.T_StockHideHistory WHERE StID=x.StID ORDER BY RecordedAt DESC, Id DESC) a";
                date = "TODATETIMEOFFSET(a.RecordedAt, '+00:00')"; reason = "a.Reason";
                actorId = "a.EmID";
            }
            var flag = $"x.{source.Prefix}Flag";
            var condition = module is "商品管理" or "顧客管理" ? $"{flag} IN (1,2)" : $"{flag}=2";
            var scope = isSales ? $" AND {source.Office}=@office" : "";
            var id = $"x.{source.Prefix}ID";
            var code = $"CONCAT(N'{source.Code}', FORMAT({id}, 'D{source.Digits}'))";
            if (await HasTable("T_OperationHistory"))
            {
                var eventScope = isSales ? " AND ScopeOfficeId=@office" : "";
                audit += " " + $"""
                     OUTER APPLY (
                         SELECT TOP(1) RecordedAt, ActorEmployeeId, ActorName, ActorOfficeName, Reason
                         FROM dbo.T_OperationHistory
                         WHERE ModuleCode=@module AND OperationCode='hide'
                             AND TargetKey=CONVERT(varchar(64), {id}){eventScope}
                         ORDER BY RecordedAt DESC, Id DESC
                     ) shared
                     """;
                var useShared = $"shared.RecordedAt IS NOT NULL AND ({date} IS NULL OR shared.RecordedAt >= {date})";
                actorId = $"CASE WHEN {useShared} THEN shared.ActorEmployeeId ELSE {actorId} END";
                actorName = $"CASE WHEN {useShared} THEN shared.ActorName ELSE {actorName} END";
                officeName = $"CASE WHEN {useShared} THEN shared.ActorOfficeName ELSE {officeName} END";
                reason = $"CASE WHEN {useShared} THEN COALESCE(NULLIF(shared.Reason, N''), {reason}) ELSE {reason} END";
                date = $"CASE WHEN {useShared} THEN shared.RecordedAt ELSE {date} END";
            }
            command.Parameters.Clear();
            foreach (var (name, value) in new (string, object)[] { ("@office", viewer.SoId), ("@keyword", keyword.Trim()),
                ("@module", HistoryManagementService.GetSharedModuleCode(module)) })
            {
                var parameter = command.CreateParameter(); parameter.ParameterName = name; parameter.Value = value; command.Parameters.Add(parameter);
            }
            command.CommandText = $"""
                SELECT {id}, {code}, COALESCE({source.Name}, N'未記録'), {reason}, {date}, {actorId}, {actorName}, {officeName}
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
                    reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4),
                    reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7)));
            return rows;
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }
}
