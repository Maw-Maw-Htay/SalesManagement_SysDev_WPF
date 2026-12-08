using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace SalesManagement_SysDev;

internal sealed class HiddenDataFilter
{
    public string Module { get; init; } = "";
    public string Keyword { get; init; } = "";
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public string Reason { get; init; } = "";
    public int PageIndex { get; init; }
    public int PageSize { get; init; } = 20;
    public string SortBy { get; init; } = nameof(HiddenDataRow.HiddenAt);
    public bool Descending { get; init; } = true;
}

internal sealed record HiddenDataKey(string Module, int Id);

internal sealed record HiddenDataRow(string Module, int Id, string Code, string Name, string Reason,
    DateTimeOffset? HiddenAt, string Actor, string Comment, bool CanRestore)
{
    public HiddenDataKey Key => new(Module, Id);
    internal string? StoredReason { get; init; }
    internal int Flag { get; init; }
    internal int? State { get; init; }
    internal int? OfficeId { get; init; }
    internal int? RelatedId { get; init; }
    internal long? EventId { get; init; }
    internal byte[]? RowVersion { get; init; }
    internal string? VersionText { get; init; }
    internal bool CanRecordRestore { get; init; }
}

internal sealed record HiddenDataPage(IReadOnlyList<HiddenDataRow> Rows, int Total, int PageIndex, int PageSize);
internal sealed record HiddenDataRestoreResult(bool Succeeded, int Count, string Message);

internal static class HiddenDataService
{
    private const string Orders = "受注管理";
    private const string Inventory = "在庫管理";
    private const string Customers = "顧客管理";
    private const string Products = "商品管理";
    private const string Shipments = "出荷管理";
    private const string Employees = "社員管理";
    private const string Incoming = "入庫管理";
    private const string Outgoing = "出庫管理";
    private const string Arrivals = "入荷管理";
    private const string Sales = "売上管理";
    private const string Purchases = "発注管理";
    private const string Chumon = "注文管理";

    // The catalog contains trusted table/column identifiers only. All data values are parameters.
    private static readonly ModuleSource[] Sources =
    [
        new(Orders, "ORD-", "T_Order", "Or", "c.ClName", "JOIN dbo.M_Client c ON c.ClID = x.ClID", Office: "x.SoID", State: "x.OrStateFlag", Related: "x.ClID"),
        new(Chumon, "CH-", "T_Chumon", "Ch", "c.ClName", "JOIN dbo.M_Client c ON c.ClID = x.ClID", Office: "x.SoID", State: "x.ChStateFlag", Related: "x.OrID"),
        new(Sales, "SL-", "T_Sale", "Sa", "c.ClName", "JOIN dbo.M_Client c ON c.ClID = x.ClID", Office: "x.SoID", Related: "x.OrID", CodeDigits: 4),
        new(Inventory, "P-", "T_InventorySetting", "", "p.PrName", "JOIN dbo.M_Product p ON p.PrID = x.ProductId", CodeDigits: 4),
        new(Purchases, "PO-", "T_Hattyu", "Ha", "m.MaName", "JOIN dbo.M_Maker m ON m.MaID = x.MaID", State: "x.WaWarehouseFlag", Related: "x.MaID"),
        new(Incoming, "IN-", "T_Warehousing", "Wa", "m.MaName", "JOIN dbo.T_Hattyu po ON po.HaID = x.HaID JOIN dbo.M_Maker m ON m.MaID = po.MaID", State: "x.WaShelfFlag", Related: "x.HaID"),
        new(Outgoing, "OUT-", "T_Syukko", "Sy", "c.ClName", "JOIN dbo.M_Client c ON c.ClID = x.ClID", Office: "x.SoID", State: "x.SyStateFlag", Related: "x.OrID"),
        new(Arrivals, "AR-", "T_Arrival", "Ar", "c.ClName", "JOIN dbo.M_Client c ON c.ClID = x.ClID", Office: "x.SoID", State: "x.ArStateFlag", Related: "x.OrID"),
        new(Shipments, "SH-", "T_Shipment", "Sh", "c.ClName", "JOIN dbo.M_Client c ON c.ClID = x.ClID", Office: "x.SoID", State: "x.ShStateFlag", Related: "x.OrID"),
        new(Customers, "C-", "M_Client", "Cl", "x.ClName", Office: "x.SoID", CodeDigits: 4),
        new(Products, "P-", "M_Product", "Pr", "x.PrName", CodeDigits: 4),
        new(Employees, "E-", "M_Employee", "Em", "x.EmName", Office: "x.SoID", Related: "x.PoID", CodeDigits: 4)
    ];

    public static IReadOnlyList<string> GetModules(string role) => Sources.Where(source => CanRead(source.Module, role))
        .Select(source => source.Module).ToArray();

    public static Task<HiddenDataPage> ReadAsync(HiddenDataFilter filter, CancellationToken token = default) =>
        ReadAsync(filter, countOnly: false, token);

    internal static async Task<int> ReadTotalAsync(CancellationToken token) =>
        (await ReadAsync(new(), countOnly: true, token)).Total;

    private static async Task<HiddenDataPage> ReadAsync(HiddenDataFilter filter, bool countOnly, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.From?.Date > filter.To?.Date) throw new ArgumentException("開始日は終了日以前を指定してください。");
        var size = filter.PageSize is 10 or 20 or 50 or 100 ? filter.PageSize : 20;
        using var db = new SalesManagementContext();
        var actor = await GetActorAsync(db, token);
        var modules = AllowedSources(actor, filter.Module);
        var storage = await ReadStorageAsync(db, modules, token);
        var cte = BuildQuery(modules, storage, actor.Po.PoName, batch: false);
        if (cte.Length == 0) return new([], 0, 0, size);

        await db.Database.OpenConnectionAsync(token);
        try
        {
            const string criteria = """
                FROM Hidden AS h
                WHERE (@keyword = N'' OR CHARINDEX(@keyword, h.Code) > 0 OR CHARINDEX(@keyword, h.Name) > 0
                    OR CHARINDEX(@keyword, CONVERT(nvarchar(12), h.Id)) > 0)
                  AND (@from IS NULL OR h.HiddenAt >= @from) AND (@to IS NULL OR h.HiddenAt < @to)
                  AND (@reason = N'' OR h.ReasonGroup = @reason)
                """;
            await using var command = CreateCommand(db);
            AddParameter(command, "@officeId", DbType.Int32, actor.SoId);
            AddParameter(command, "@keyword", DbType.String, filter.Keyword.Trim());
            AddParameter(command, "@reason", DbType.String, filter.Reason == "すべて" ? "" : filter.Reason.Trim());
            AddParameter(command, "@from", DbType.DateTimeOffset,
                filter.From is { } from ? AtStartOfDay(from) : null);
            AddParameter(command, "@to", DbType.DateTimeOffset,
                filter.To is { } to && to.Date < DateTime.MaxValue.Date ? AtStartOfDay(to.Date.AddDays(1)) : null);
            command.CommandText = cte + "\nSELECT COUNT(*) " + criteria;
            var total = (int)(await command.ExecuteScalarAsync(token))!;
            if (countOnly || total == 0) return new([], total, 0, size);
            var page = Math.Clamp(filter.PageIndex, 0, (total - 1) / size);

            var column = filter.SortBy switch
            {
                nameof(HiddenDataRow.Module) => "h.Module",
                nameof(HiddenDataRow.Id) or nameof(HiddenDataRow.Code) => "h.Code",
                nameof(HiddenDataRow.Name) => "h.Name",
                nameof(HiddenDataRow.Reason) => "h.Reason",
                nameof(HiddenDataRow.Actor) => "h.Actor",
                nameof(HiddenDataRow.Comment) => "h.Comment",
                _ => "h.HiddenAt"
            };
            var direction = filter.Descending ? "DESC" : "ASC";
            AddParameter(command, "@offset", DbType.Int32, page * size);
            AddParameter(command, "@size", DbType.Int32, size);
            command.CommandText = cte + "\nSELECT h.* " + criteria +
                $"\nORDER BY {column} {direction}, h.Module, h.Id OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;";
            return new(await ReadRowsAsync(command, actor.Po.PoName, storage, token), total, page, size);
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    public static async Task<HiddenDataRestoreResult> RestoreAsync(IReadOnlyList<HiddenDataRow> rows, string reason,
        CancellationToken token = default)
    {
        if (rows.Count == 0 || rows.Any(row => row.Id <= 0) || rows.Select(row => row.Key).Distinct().Count() != rows.Count)
            return Failed("復元するデータを選択してください。");
        reason = reason.Trim();
        if (reason.Length > 200) return Failed("復元理由は200文字以内で入力してください。");

        using var db = new SalesManagementContext();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            var actor = await GetActorAsync(db, token);
            var role = actor.Po.PoName;
            if (rows.Any(row => !CanRestore(row.Module, role))) return Failed("選択したデータを復元する権限がありません。");
            var selectedModules = rows.Select(row => row.Module).ToHashSet(StringComparer.Ordinal);
            var modules = Sources.Where(source => selectedModules.Contains(source.Module)).ToArray();
            var storage = await ReadStorageAsync(db, modules, token);
            var cte = BuildQuery(modules, storage, role, batch: true);
            if (cte.Length == 0) return Failed("対象のデータが見つかりません。一覧を更新します。");
            await using var command = CreateCommand(db);
            command.CommandText = cte + "\nSELECT * FROM Hidden;";
            AddParameter(command, "@officeId", DbType.Int32, actor.SoId);
            AddParameter(command, "@keys", DbType.String, JsonSerializer.Serialize(rows.Select(row => row.Key)));
            var current = (await ReadRowsAsync(command, role, storage, token)).ToDictionary(row => row.Key);
            if (rows.Any(row => !current.ContainsKey(row.Key)))
                return Failed("対象はすでに復元されたか、参照できない状態です。一覧を更新します。");
            if (rows.Any(row => HasChanged(row, current[row.Key])))
                return Failed("データの状態が変更されました。一覧を更新します。");

            var now = DateTimeOffset.UtcNow;
            var batch = Guid.NewGuid();
            foreach (var row in current.Values.OrderBy(row => row.Module == Products ? 0 : 1)
                         .ThenBy(row => row.Module, StringComparer.Ordinal).ThenBy(row => row.Id))
            {
                token.ThrowIfCancellationRequested();
                if (!row.CanRestore) return Failed($"{row.Code} は復元の条件を満たしていません。");
                var error = await ApplyRestoreAsync(db, row, actor, reason, now, batch, token);
                if (error != null) return Failed($"{row.Code}：{error}");
                if (storage.Visibility && row.Module is not (Orders or Inventory))
                    VisibilityHistoryStore.Add(db, row.Module, row.Id, row.Code, row.Name, "再表示", actor, reason, "", now, row.OfficeId);
            }

            // The actor can change while the confirmation dialog is open or a batch is being applied.
            if (AppSession.Employee is not { } session || session.EmId != actor.EmId || session.SoId != actor.SoId
                || session.Po.PoName != role) return Failed("ログイン情報が変更されました。画面を開き直してください。");
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return new(true, rows.Count, $"{rows.Count:N0}件のデータを復元しました。");
        }
        catch (UnauthorizedAccessException ex) { return Failed(ex.Message); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return Failed("復元できませんでした。一覧を更新します。");
        }
    }

    private static bool HasChanged(HiddenDataRow expected, HiddenDataRow current) => expected.Flag != current.Flag
        || expected.StoredReason != current.StoredReason || expected.Name != current.Name || expected.State != current.State
        || expected.OfficeId != current.OfficeId || expected.RelatedId != current.RelatedId || expected.EventId != current.EventId
        || expected.VersionText != current.VersionText
        || !(expected.RowVersion ?? []).SequenceEqual(current.RowVersion ?? []);

    private static Task<string?> ApplyRestoreAsync(SalesManagementContext db, HiddenDataRow row, MEmployee actor,
        string reason, DateTimeOffset now, Guid batch, CancellationToken token) => row.Module switch
    {
        Orders => BusinessService.StageOrderRestoreAsync(db, row, actor, reason, token),
        Chumon => BusinessService.StageChumonRestoreAsync(db, row, token),
        Sales => SalesService.StageHiddenRestoreAsync(db, row, token),
        Inventory => InventoryService.StageHiddenRestoreAsync(db, row, actor, reason, now, batch, token),
        Purchases => PurchaseOrderService.StageHiddenRestoreAsync(db, row, token),
        Incoming => WarehousingService.StageHiddenRestoreAsync(db, row, token),
        Outgoing => OutboundService.StageHiddenRestoreAsync(db, row, token),
        Arrivals => ArrivalService.StageHiddenRestoreAsync(db, row, token),
        Shipments => ShipmentService.StageHiddenRestoreAsync(db, row, token),
        Customers => CustomerService.StageHiddenRestoreAsync(db, row, actor, token),
        Products => ProductService.StageHiddenRestoreAsync(db, row, actor, token),
        Employees => EmployeeService.StageHiddenRestoreAsync(db, row, token),
        _ => Task.FromResult<string?>("再表示の対象ではありません。")
    };

    private static async Task<MEmployee> GetActorAsync(SalesManagementContext db, CancellationToken token)
    {
        var session = AppSession.Employee;
        if (session is not { EmFlag: 0, Po.PoFlag: 0 } || session.Po.PoName is not ("管理者" or "営業"))
            throw new UnauthorizedAccessException("非表示データを確認する権限がありません。");
        var actor = await db.MEmployees.AsNoTracking().Include(employee => employee.Po).Include(employee => employee.So)
            .SingleOrDefaultAsync(employee => employee.EmId == session.EmId && employee.EmFlag == 0 && employee.Po.PoFlag == 0, token);
        if (actor == null || actor.Po.PoName != session.Po.PoName || actor.SoId != session.SoId)
            throw new UnauthorizedAccessException("有効な権限を確認できません。ログインし直してください。");
        return actor;
    }

    private static bool CanRead(string module, string role) => role == "管理者"
        || role == "営業" && module is Orders or Chumon or Customers or Products;

    private static bool CanRestore(string module, string role) => role switch
    {
        "管理者" => Sources.Any(source => source.Module == module),
        "営業" => module is Customers or Products,
        _ => false
    };

    private static ModuleSource[] AllowedSources(MEmployee actor, string module) => Sources
        .Where(source => CanRead(source.Module, actor.Po.PoName)
            && (module is "" or "すべて" || source.Module == module)).ToArray();

    private static async Task<Storage> ReadStorageAsync(SalesManagementContext db, ModuleSource[] modules, CancellationToken token)
    {
        if (modules.Length == 0) return new(false, false, false, false);
        var visibility = modules.Any(source => source.Module is not (Orders or Inventory)) && await VisibilityHistoryStore.IsAvailableAsync(db, token);
        var inventory = modules.Any(source => source.Module == Inventory) && await HistoryManagementService.HasTableAsync(db, "T_InventorySetting", token);
        var inventoryActivity = inventory && await HistoryManagementService.HasTableAsync(db, "T_InventoryActivity", token);
        var orders = modules.Any(source => source.Module == Orders) && await HistoryManagementService.HasTableAsync(db, "T_OrderOperationHistory", token);
        return new(visibility, inventory, inventoryActivity, orders);
    }

    private static bool CanRecord(string module, Storage storage) => module switch
    {
        Orders => storage.Orders,
        Inventory => storage.InventoryActivity,
        _ => storage.Visibility
    };

    private static string BuildQuery(ModuleSource[] modules, Storage storage, string role, bool batch)
    {
        var selects = modules.Where(source => source.Module != Inventory || storage.Inventory)
            .Select(source => SourceSelect(source, storage, role, batch)).ToArray();
        if (selects.Length == 0) return "";
        return "WITH SourceRows AS (\n" + string.Join("\nUNION ALL\n", selects) + "\n)\n" + """
            , Hidden AS (
                SELECT r.*, CASE
                    WHEN r.Reason LIKE N'登録ミス%' THEN N'登録ミス'
                    WHEN r.Reason LIKE N'重複登録%' THEN N'重複登録'
                    WHEN r.Reason LIKE N'取扱終了%' THEN N'取扱終了'
                    WHEN r.Reason LIKE N'廃番商品%' THEN N'廃番商品'
                    WHEN r.Reason <> N'' THEN N'その他'
                    ELSE N'' END AS ReasonGroup
                FROM SourceRows AS r
            )
            """;
    }

    private static string SourceSelect(ModuleSource source, Storage storage, string role, bool batch)
    {
        var inventory = source.Module == Inventory;
        var id = inventory ? "x.ProductId" : $"x.{source.ColumnPrefix}ID";
        var flag = inventory ? "x.VisibilityFlag" : $"x.{source.ColumnPrefix}Flag";
        var storedReason = inventory ? "CAST(NULL AS nvarchar(max))" : $"CAST(x.{source.ColumnPrefix}Hidden AS nvarchar(max))";
        var hidden = source.Module is Customers or Products
            ? $"({flag} = 1 OR ({flag} = 2 AND NULLIF(LTRIM(RTRIM({storedReason})), N'') IS NOT NULL))"
            : $"{flag} = 2";
        var officeScope = role == "営業" && source.Module != Products ? $" AND {source.Office} = @officeId" : "";
        var keyScope = batch ? $" AND EXISTS (SELECT 1 FROM OPENJSON(@keys) WITH (ModuleName nvarchar(30) '$.Module', TargetId int '$.Id') k WHERE k.ModuleName = N'{source.Module}' AND k.TargetId = {id})" : "";
        var (audit, date, actor, reason, comment, eventId) = HistoryProjection(source.Module, id, storedReason, storage);
        var code = $"CONCAT(N'{source.CodePrefix}', REPLICATE(N'0', CASE WHEN LEN(CONVERT(nvarchar(12), {id})) < {source.CodeDigits} THEN {source.CodeDigits} - LEN(CONVERT(nvarchar(12), {id})) ELSE 0 END), CONVERT(nvarchar(12), {id}))";
        var version = inventory ? "CAST(x.Version AS varbinary(8))" : "CAST(NULL AS varbinary(8))";
        var versionText = source.Module == Products ? "x.PrJCode" : "CAST(NULL AS nvarchar(20))";
        var lockHint = batch ? " WITH (UPDLOCK, HOLDLOCK)" : "";
        return $"""
            SELECT N'{source.Module}' AS Module, {id} AS Id, {code} AS Code,
                CAST({source.Name} AS nvarchar(400)) AS Name, {reason} AS Reason, {date} AS HiddenAt,
                {actor} AS Actor, {comment} AS Comment, {storedReason} AS StoredReason, {flag} AS Flag,
                {source.State} AS State, {source.Office} AS OfficeId, {source.Related} AS RelatedId, {eventId} AS EventId,
                {version} AS RowVersion, {versionText} AS VersionText
            FROM dbo.{source.Table} x{lockHint} {source.Join}
            {audit}
            WHERE {hidden}{officeScope}{keyScope}
            """;
    }

    private static (string Join, string Date, string Actor, string Reason, string Comment, string EventId) HistoryProjection(
        string module, string id, string storedReason, Storage storage)
    {
        var fallback = $"COALESCE({storedReason}, N'')";
        if (module == Orders && storage.Orders)
            return ($"OUTER APPLY (SELECT TOP (1) h.Id, h.Operation, h.RecordedAt, h.ActorName FROM dbo.T_OrderOperationHistory h WHERE h.OrderId = {id} AND h.Operation IN (N'{OrderHistoryOperations.Hidden}', N'{OrderHistoryOperations.Restored}') ORDER BY h.RecordedAt DESC, h.Id DESC) a",
                $"CASE WHEN a.Operation = N'{OrderHistoryOperations.Hidden}' THEN a.RecordedAt END", $"CASE WHEN a.Operation = N'{OrderHistoryOperations.Hidden}' THEN COALESCE(a.ActorName, N'') ELSE N'' END", fallback, "N''", "a.Id");
        if (module == Inventory && storage.InventoryActivity)
            return ($"OUTER APPLY (SELECT TOP (1) h.Id, h.Kind, h.OccurredAt, h.ActorName, h.Reason FROM dbo.T_InventoryActivity h WHERE h.ProductId = {id} AND h.Kind IN (1, 2) ORDER BY h.OccurredAt DESC, h.Id DESC) a",
                "CASE WHEN a.Kind = 1 THEN a.OccurredAt END", "CASE WHEN a.Kind = 1 THEN COALESCE(a.ActorName, N'') ELSE N'' END",
                "CASE WHEN a.Kind = 1 THEN CASE WHEN CHARINDEX(N'：', a.Reason) > 0 THEN LEFT(a.Reason, CHARINDEX(N'：', a.Reason) - 1) ELSE a.Reason END ELSE N'' END",
                "CASE WHEN a.Kind = 1 AND CHARINDEX(N'：', a.Reason) > 0 THEN SUBSTRING(a.Reason, CHARINDEX(N'：', a.Reason) + 1, 4000) ELSE N'' END", "a.Id");
        if (module is not (Orders or Inventory) && storage.Visibility)
            return ($"OUTER APPLY (SELECT TOP (1) h.Id, h.Operation, h.RecordedAt, h.ActorName, h.Reason, h.Comment FROM dbo.T_VisibilityHistory h WHERE h.Module = N'{module}' AND h.TargetId = {id} ORDER BY h.RecordedAt DESC, h.Id DESC) a",
                "CASE WHEN a.Operation = N'非表示' THEN a.RecordedAt END", "CASE WHEN a.Operation = N'非表示' THEN COALESCE(a.ActorName, N'') ELSE N'' END",
                $"CASE WHEN a.Operation = N'非表示' THEN COALESCE(a.Reason, {fallback}) ELSE {fallback} END",
                "CASE WHEN a.Operation = N'非表示' THEN COALESCE(a.Comment, N'') ELSE N'' END", "a.Id");
        return ("", "CAST(NULL AS datetimeoffset)", "N''", fallback, "N''", "CAST(NULL AS bigint)");
    }

    private static async Task<IReadOnlyList<HiddenDataRow>> ReadRowsAsync(DbCommand command, string role, Storage storage, CancellationToken token)
    {
        var rows = new List<HiddenDataRow>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            var module = reader.GetString(0);
            var flag = reader.GetInt32(9);
            var state = NullableValue<int>(reader, 10);
            var storedReason = reader.IsDBNull(8) ? null : reader.GetString(8);
            var canRestore = CanRestore(module, role) && module switch
            {
                Incoming => state == WarehousingService.ConfirmedState && !string.IsNullOrWhiteSpace(storedReason),
                Outgoing => state == OutboundService.ConfirmedState,
                Arrivals => state == ArrivalService.ConfirmedState,
                Shipments => state == ShipmentService.ConfirmedState,
                Employees => !string.IsNullOrWhiteSpace(storedReason),
                _ => true
            };
            rows.Add(new(module, reader.GetInt32(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                NullableValue<DateTimeOffset>(reader, 5), reader.GetString(6), reader.GetString(7), canRestore)
            {
                StoredReason = storedReason, Flag = flag, State = state, OfficeId = NullableValue<int>(reader, 11),
                RelatedId = NullableValue<int>(reader, 12), EventId = NullableValue<long>(reader, 13),
                RowVersion = reader.IsDBNull(14) ? null : reader.GetFieldValue<byte[]>(14),
                VersionText = reader.IsDBNull(15) ? null : reader.GetString(15),
                CanRecordRestore = CanRecord(module, storage)
            });
        }
        return rows;
    }

    private static T? NullableValue<T>(DbDataReader reader, int ordinal) where T : struct =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<T>(ordinal);

    private static DbCommand CreateCommand(SalesManagementContext db)
    {
        var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandTimeout = db.Database.GetCommandTimeout() ?? 30;
        return command;
    }

    private static void AddParameter(DbCommand command, string name, DbType type, object? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }

    private static DateTimeOffset AtStartOfDay(DateTime date) =>
        new(DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified), OrderHistoryService.JapanOffset);

    private static HiddenDataRestoreResult Failed(string message) => new(false, 0, message);

    private sealed record ModuleSource(string Module, string CodePrefix, string Table, string ColumnPrefix, string Name,
        string Join = "", string Office = "CAST(NULL AS int)", string State = "CAST(NULL AS int)",
        string Related = "CAST(NULL AS int)", int CodeDigits = 6);

    private sealed record Storage(bool Visibility, bool Inventory, bool InventoryActivity, bool Orders);
}
