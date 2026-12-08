using System.Globalization;
using System.IO;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public sealed class HistoryManagementFilter
{
    public string Module { get; init; } = "";
    public string Operation { get; init; } = "";
    public string OperationGroup { get; init; } = "";
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public string Actor { get; init; } = "";
    public string Keyword { get; init; } = "";
    public string TargetNumber { get; init; } = "";
    public string TargetName { get; init; } = "";
    public int? EmployeeId { get; init; }
    public int PageIndex { get; init; }
    public int PageSize { get; init; } = 20;
    public bool NewestFirst { get; init; } = true;
}

public sealed record HistoryEventRow(
    long EventId,
    DateTimeOffset RecordedAt,
    string Module,
    string Operation,
    string TargetNumber,
    string TargetName,
    string Summary,
    string ActorName,
    string Detail,
    int? OrderId,
    int? EmployeeId,
    OrderOperationHistory? OrderEntry,
    EmployeeAssignmentHistory? EmployeeEntry)
{
    public string OfficeName { get; init; } = "未記録";
    public string Result { get; init; } = "未記録";
    public VisibilityHistoryEntry? VisibilityEntry { get; init; }
    internal InventoryActivity? InventoryEntry { get; init; }
    public string OperationLabel => HistoryManagementService.GroupFor(Operation) == "復元" ? "復元" : Operation;
    public string Timestamp => RecordedAt.ToOffset(OrderHistoryService.JapanOffset)
        .ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture);
    public System.Windows.Media.Brush OperationForeground => HistoryManagementService.GroupFor(Operation) switch
    {
        "非表示" => OrderManagementPalette.Danger,
        _ => OrderManagementPalette.Focus
    };
    public System.Windows.Media.Brush OperationBackground => HistoryManagementService.GroupFor(Operation) switch
    {
        "非表示" => OrderManagementPalette.DangerSurface,
        _ => AppTheme.PaleBlue
    };
}

public sealed record HistoryManagementPage(IReadOnlyList<HistoryEventRow> Rows, int Total, int PageIndex, int PageSize,
    IReadOnlyDictionary<string, int> Counts);

public sealed record HistoryModule(string Key, string Label, bool HasAuditSource);

/// <summary>Read-only aggregation of operation events that are already recorded by the application.</summary>
public static class HistoryManagementService
{
    public const string OrdersModule = "受注管理";
    public const string EmployeesModule = "社員管理";
    public const string StockModule = "在庫管理";
    public const string MasterModule = "マスタ";
    private static readonly HistoryModule[] modules = [new("", "すべて", true), new(OrdersModule, "受注", true),
        new("注文管理", "注文", true), new("売上管理", "売上", true), new(StockModule, "在庫", true),
        new("発注管理", "発注", true), new("入庫管理", "入庫", true), new("出庫管理", "出庫", true),
        new("入荷管理", "入荷", true), new("出荷管理", "出荷", true), new("顧客管理", "顧客", true),
        new("商品管理", "商品", true), new(EmployeesModule, "社員", true)];
    public static readonly IReadOnlyList<string> EmployeeOperations = ["社員登録", "所属・権限変更"];
    private static readonly string[] salesVisibilityModules = ["注文管理", "顧客管理", "商品管理"];

    public static IReadOnlyList<HistoryModule> GetModules(string role) => role switch
    {
        "管理者" => modules,
        "営業" => modules.Where(x => x.Key is "" or OrdersModule or "注文管理" or "入荷管理" or "出荷管理" or "売上管理" or "顧客管理" or "商品管理").ToArray(),
        "物流" => modules.Where(x => x.Key is "" or StockModule or "発注管理" or "入庫管理" or "出庫管理").ToArray(),
        _ => []
    };

    public static async Task<HistoryManagementPage> ReadAsync(SalesManagementContext db,
        HistoryManagementFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(filter);

        var employee = await GetAuthorizedViewerAsync(db, cancellationToken, allowLogistics: true);
        var sources = await ReadSourcesAsync(db, filter, employee, cancellationToken);
        var counts = new Dictionary<string, int>();
        var pageSize = filter.PageSize is 10 or 20 or 50 or 100 ? filter.PageSize : 20;
        if (sources.Keys == null) return new([], 0, 0, pageSize, counts);

        var sourceCounts = await sources.Keys.GroupBy(x => x.Source).Select(group => new { Source = group.Key, Count = group.Count() })
            .ToDictionaryAsync(x => x.Source, x => x.Count, cancellationToken);
        var total = sourceCounts.Values.Sum();
        counts[filter.Module] = total;
        if (filter.Module == "")
        {
            if (sources.Orders != null) counts[OrdersModule] = sourceCounts.GetValueOrDefault(1);
            if (sources.Assignments != null) counts[MasterModule] = counts[EmployeesModule] = sourceCounts.GetValueOrDefault(2);
            if (sources.Stock != null) counts[StockModule] = sourceCounts.GetValueOrDefault(3);
        }
        if (total == 0) return new([], 0, 0, pageSize, counts);
        var index = Math.Clamp(filter.PageIndex, 0, (total - 1) / pageSize);
        var keys = await OrderKeys(sources.Keys, filter.NewestFirst)
            .Skip(index * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new(await ReadRowsAsync(sources, keys, cancellationToken), total, index, pageSize, counts);
    }

    internal static async Task<int> ExportAsync(SalesManagementContext db, HistoryManagementFilter filter, TextWriter output,
        CancellationToken token)
    {
        var employee = await GetAuthorizedViewerAsync(db, token);
        if (employee.Po.PoName != "管理者") throw new UnauthorizedAccessException("操作履歴を出力する権限がありません。");
        var sources = await ReadSourcesAsync(db, filter, employee, token);
        await output.WriteLineAsync("操作日時,対象管理,操作種別,対象番号,対象名称,変更内容,実行担当者".AsMemory(), token);
        if (sources.Keys == null) return 0;

        // The audit sources append rows. Bound the export to IDs present when it starts.
        var limits = await sources.Keys.GroupBy(x => x.Source)
            .Select(group => new { Source = group.Key, LastId = group.Max(x => x.Id) }).ToDictionaryAsync(x => x.Source, x => x.LastId, token);
        var orderLimit = limits.GetValueOrDefault(1);
        var employeeLimit = limits.GetValueOrDefault(2);
        var stockLimit = limits.GetValueOrDefault(3);
        var visibilityLimit = limits.GetValueOrDefault(4);
        var query = OrderKeys(sources.Keys.Where(x => x.Source == 1 && x.Id <= orderLimit || x.Source == 2 && x.Id <= employeeLimit
            || x.Source == 3 && x.Id <= stockLimit || x.Source == 4 && x.Id <= visibilityLimit), filter.NewestFirst);
        const int batchSize = 100;
        var count = 0;
        for (var offset = 0; ; offset += batchSize)
        {
            var keys = await query.Skip(offset).Take(batchSize).ToListAsync(token);
            if (keys.Count == 0) break;
            foreach (var row in await ReadRowsAsync(sources, keys, token))
            {
                var fields = new[] { row.Timestamp, row.Module, row.OperationLabel, row.TargetNumber, row.TargetName, row.Summary, row.ActorName };
                var line = string.Join(",", fields.Select(SpreadsheetCsv.EscapeText));
                await output.WriteLineAsync(line.AsMemory(), token);
                count++;
            }
            if (keys.Count < batchSize) break;
        }
        return count;
    }

    private static async Task<EventSources> ReadSourcesAsync(SalesManagementContext db, HistoryManagementFilter filter,
        MEmployee employee, CancellationToken cancellationToken)
    {
        var role = employee.Po.PoName;
        var isAdmin = role == "管理者";
        if (!GetModules(role).Any(module => module.Key == filter.Module) && !(isAdmin && filter.Module == MasterModule)
            || filter.EmployeeId.HasValue && !isAdmin)
            throw new UnauthorizedAccessException("対象の操作履歴を参照する権限がありません。");
        if (filter.From?.Date > filter.To?.Date) throw new ArgumentException("開始日は終了日以前の日付を指定してください。");

        var orderScope = (isAdmin || role == "営業") && filter.Module is ("" or OrdersModule) && !filter.EmployeeId.HasValue;
        var employeeScope = isAdmin && filter.Module is ("" or EmployeesModule or MasterModule);
        var stockScope = (isAdmin || role == "物流") && filter.Module is ("" or StockModule) && !filter.EmployeeId.HasValue;
        var visibilityScope = !filter.EmployeeId.HasValue && filter.Module is not (OrdersModule or StockModule or MasterModule)
            && (isAdmin || role == "営業" && (filter.Module == "" || salesVisibilityModules.Contains(filter.Module)));

        var orders = orderScope && await HasTableAsync(db, "T_OrderOperationHistory", cancellationToken)
            ? ApplyOrderFilters(db.OrderOperationHistories.AsNoTracking(), filter, employee.SoId, isAdmin) : null;
        var assignments = employeeScope && await HasTableAsync(db, "T_EmployeeAssignmentHistory", cancellationToken)
            ? ApplyEmployeeFilters(db.EmployeeAssignmentHistories.AsNoTracking(), filter) : null;
        var stock = stockScope && await HasTableAsync(db, "T_InventoryActivity", cancellationToken)
            ? ApplyStockFilters(db.InventoryActivities.AsNoTracking(), filter, employee.SoId, isAdmin) : null;
        var visibility = visibilityScope && await VisibilityHistoryStore.IsAvailableAsync(db, cancellationToken)
            ? ApplyVisibilityFilters(db.VisibilityHistory.AsNoTracking(), filter, employee.SoId, isAdmin) : null;

        // The first query merges scalar keys only. Fetching details for the page avoids transferring full audit bodies.
        var sources = new[]
        {
            orders?.Select(x => new EventKey { Id = x.Id, RecordedAt = x.RecordedAt, Source = 1 }),
            assignments?.Select(x => new EventKey { Id = x.Id, RecordedAt = x.RecordedAt, Source = 2 }),
            stock?.Select(x => new EventKey { Id = x.Id, RecordedAt = x.OccurredAt, Source = 3 }),
            visibility?.Select(x => new EventKey { Id = x.Id, RecordedAt = x.RecordedAt, Source = 4 })
        }.Where(query => query != null).Select(query => query!).ToArray();
        return new(orders, assignments, stock, visibility, sources.Length == 0 ? null : sources.Aggregate((left, right) => left.Concat(right)));
    }

    private static IOrderedQueryable<EventKey> OrderKeys(IQueryable<EventKey> query, bool newestFirst) => newestFirst
        ? query.OrderByDescending(x => x.RecordedAt).ThenBy(x => x.Source).ThenByDescending(x => x.Id)
        : query.OrderBy(x => x.RecordedAt).ThenBy(x => x.Source).ThenBy(x => x.Id);

    private static async Task<IReadOnlyList<HistoryEventRow>> ReadRowsAsync(EventSources sources, IReadOnlyList<EventKey> keys,
        CancellationToken cancellationToken)
    {
        long[] Ids(int source) => keys.Where(x => x.Source == source).Select(x => x.Id).ToArray();
        var orderIds = Ids(1);
        var employeeIds = Ids(2);
        var stockIds = Ids(3);
        var visibilityIds = Ids(4);
        var rows = new Dictionary<(int, long), HistoryEventRow>();
        if (orderIds.Length > 0)
            foreach (var entry in await sources.Orders!.Where(x => orderIds.Contains(x.Id)).ToListAsync(cancellationToken)) rows[(1, entry.Id)] = ToEventRow(entry);
        if (employeeIds.Length > 0)
            foreach (var entry in await sources.Assignments!.Where(x => employeeIds.Contains(x.Id)).ToListAsync(cancellationToken)) rows[(2, entry.Id)] = ToEventRow(entry);
        if (stockIds.Length > 0)
            foreach (var entry in await sources.Stock!.Where(x => stockIds.Contains(x.Id)).ToListAsync(cancellationToken)) rows[(3, entry.Id)] = ToEventRow(entry);
        if (visibilityIds.Length > 0)
            foreach (var entry in await sources.Visibility!.Where(x => visibilityIds.Contains(x.Id)).ToListAsync(cancellationToken)) rows[(4, entry.Id)] = ToEventRow(entry);
        return keys.Where(x => rows.ContainsKey((x.Source, x.Id))).Select(x => rows[(x.Source, x.Id)]).ToArray();
    }

    internal static async Task<bool> HasTableAsync(SalesManagementContext db, string name, CancellationToken token) =>
        await db.Database.SqlQuery<int>($"SELECT CASE WHEN OBJECT_ID({"dbo." + name}, N'U') IS NULL THEN 0 ELSE 1 END AS [Value]").SingleAsync(token) == 1;

    internal static async Task<bool> CanOpenDetailTargetAsync(SalesManagementContext db, HistoryEventRow row,
        CancellationToken token = default)
    {
        var viewer = await GetAuthorizedViewerAsync(db, token, allowLogistics: true);
        var role = viewer.Po.PoName;
        var admin = role == "管理者";
        switch (row)
        {
            case { OrderEntry: { } order } when admin || role == "営業" && order.OfficeId == viewer.SoId:
                return await db.TOrders.AsNoTracking().AnyAsync(x => x.OrId == order.OrderId && x.OrFlag == 0
                    && (admin || x.SoId == viewer.SoId), token);
            case { EmployeeEntry: { } assignment } when admin:
                return await db.MEmployees.AsNoTracking().AnyAsync(x => x.EmId == assignment.EmployeeId && x.EmFlag == 0, token);
            case { InventoryEntry: { } inventory } when admin || role == "物流" && inventory.ActorOfficeId == viewer.SoId:
                return false;
            case { VisibilityEntry: { } visibility } when admin || role == "営業" && salesVisibilityModules.Contains(visibility.Module)
                && (visibility.ScopeOfficeId == viewer.SoId || visibility.Module == "商品管理"):
                return false;
            default:
                throw new UnauthorizedAccessException("操作履歴の詳細を参照する権限がありません。");
        }
    }

    public static async Task<IReadOnlyList<HistoryEventRow>> ReadTimelineAsync(SalesManagementContext db, HistoryEventRow target,
        CancellationToken cancellationToken = default)
    {
        var employee = await GetAuthorizedViewerAsync(db, cancellationToken);
        if (target.Module == OrdersModule && target.OrderId is int orderId)
        {
            var query = db.OrderOperationHistories.AsNoTracking().Where(x => x.OrderId == orderId);
            if (employee.Po.PoName != "管理者") query = query.Where(x => x.OfficeId == employee.SoId);
            return (await query.OrderBy(x => x.RecordedAt).ThenBy(x => x.Id).ToListAsync(cancellationToken)).Select(ToEventRow).ToArray();
        }
        if (target.Module == EmployeesModule && target.EmployeeId is int employeeId && employee.Po.PoName == "管理者")
            return (await db.EmployeeAssignmentHistories.AsNoTracking().Where(x => x.EmployeeId == employeeId)
                .OrderBy(x => x.RecordedAt).ThenBy(x => x.Id).ToListAsync(cancellationToken)).Select(ToEventRow).ToArray();
        throw new UnauthorizedAccessException("対象の履歴を参照する権限がありません。");
    }

    internal static async Task<MEmployee> GetAuthorizedViewerAsync(SalesManagementContext db,
        CancellationToken cancellationToken, bool allowLogistics = false)
    {
        var session = AppSession.Employee;
        if (session is not { EmId: > 0, EmFlag: 0, Po.PoFlag: 0 })
            throw new UnauthorizedAccessException("ログイン状態を確認できません。再ログインしてください。");

        var employee = await db.MEmployees.AsNoTracking().Include(x => x.Po)
            .SingleOrDefaultAsync(x => x.EmId == session.EmId, cancellationToken);
        if (employee == null || employee.EmFlag != EmployeeService.ActiveFlag || employee.Po.PoFlag != 0
            || employee.SoId != session.SoId || employee.Po.PoName != session.Po.PoName)
            throw new UnauthorizedAccessException("有効な社員として確認できません。再ログインしてください。");
        if (employee.Po.PoName is not ("管理者" or "営業") && !(allowLogistics && employee.Po.PoName == "物流"))
            throw new UnauthorizedAccessException("履歴を参照する権限がありません。");
        return employee;
    }

    private static IQueryable<OrderOperationHistory> ApplyOrderFilters(IQueryable<OrderOperationHistory> query,
        HistoryManagementFilter filter, int officeId, bool isAdmin)
    {
        query = query.Where(x => x.Operation != OrderHistoryOperations.Baseline);
        if (!isAdmin) query = query.Where(x => x.OfficeId == officeId);
        if (!string.IsNullOrWhiteSpace(filter.TargetNumber))
            query = OrderNumberSearch.TryGetDigits(filter.TargetNumber, out _) ? OrderNumberSearch.ApplyToHistory(query, filter.TargetNumber) : query.Where(_ => false);
        if (!string.IsNullOrWhiteSpace(filter.TargetName))
        {
            var target = filter.TargetName.Trim().ToUpperInvariant();
            query = query.Where(x => x.CustomerName.ToUpper().Contains(target));
        }
        if (filter.Operation.Length > 0) query = query.Where(x => x.Operation == filter.Operation);
        if (filter.OperationGroup.Length > 0)
        {
            var operations = OrderHistoryOperations.All.Where(operation => MatchesGroup(operation, filter.OperationGroup)).ToArray();
            query = query.Where(x => operations.Contains(x.Operation));
        }
        if (!string.IsNullOrWhiteSpace(filter.Actor))
        {
            var actor = filter.Actor.Trim().ToUpperInvariant();
            query = query.Where(x => x.ActorName.ToUpper().Contains(actor));
        }
        if (filter.From.HasValue)
        {
            var from = new DateTimeOffset(DateTime.SpecifyKind(filter.From.Value.Date, DateTimeKind.Unspecified), OrderHistoryService.JapanOffset);
            query = query.Where(x => x.RecordedAt >= from);
        }
        if (filter.To.HasValue && filter.To.Value.Date != DateTime.MaxValue.Date)
        {
            var to = new DateTimeOffset(DateTime.SpecifyKind(filter.To.Value.Date.AddDays(1), DateTimeKind.Unspecified), OrderHistoryService.JapanOffset);
            query = query.Where(x => x.RecordedAt < to);
        }
        return ApplyOrderKeyword(query, filter.Keyword);
    }

    private static IQueryable<OrderOperationHistory> ApplyOrderKeyword(IQueryable<OrderOperationHistory> query, string keyword)
    {
        keyword = keyword.Trim();
        if (keyword.Length == 0) return query;
        var upper = keyword.ToUpperInvariant();
        var matches = query.Where(x => x.CustomerName.ToUpper().Contains(upper)
            || x.Operation.ToUpper().Contains(upper)
            || x.ActorName.ToUpper().Contains(upper)
            || x.Details.ToUpper().Contains(upper));
        if (int.TryParse(keyword, NumberStyles.None, CultureInfo.InvariantCulture, out var customerId) && customerId > 0)
            matches = matches.Union(query.Where(x => x.CustomerId == customerId));
        if (OrderNumberSearch.TryGetDigits(keyword, out _))
            matches = matches.Union(OrderNumberSearch.ApplyToHistory(query, keyword));
        return matches;
    }

    private static IQueryable<EmployeeAssignmentHistory> ApplyEmployeeFilters(
        IQueryable<EmployeeAssignmentHistory> query, HistoryManagementFilter filter)
    {
        if (filter.EmployeeId is int id) query = query.Where(x => x.EmployeeId == id);
        if (!string.IsNullOrWhiteSpace(filter.TargetNumber))
            query = TryGetEmployeeId(filter.TargetNumber, out var targetId) ? query.Where(x => x.EmployeeId == targetId) : query.Where(_ => false);
        if (!string.IsNullOrWhiteSpace(filter.TargetName))
        {
            var target = filter.TargetName.Trim().ToUpperInvariant();
            query = query.Where(x => x.EmployeeName.ToUpper().Contains(target));
        }
        if (filter.Operation.Length > 0) query = query.Where(x => x.Operation == filter.Operation);
        if (filter.OperationGroup.Length > 0)
        {
            var operations = EmployeeOperations.Where(operation => GroupFor(operation) == filter.OperationGroup).ToArray();
            query = query.Where(x => operations.Contains(x.Operation));
        }
        if (!string.IsNullOrWhiteSpace(filter.Actor))
        {
            var actor = filter.Actor.Trim().ToUpperInvariant();
            query = query.Where(x => x.ActorName.ToUpper().Contains(actor));
        }
        if (filter.From.HasValue)
        {
            var from = new DateTimeOffset(DateTime.SpecifyKind(filter.From.Value.Date, DateTimeKind.Unspecified), OrderHistoryService.JapanOffset);
            query = query.Where(x => x.RecordedAt >= from);
        }
        if (filter.To.HasValue && filter.To.Value.Date != DateTime.MaxValue.Date)
        {
            var to = new DateTimeOffset(DateTime.SpecifyKind(filter.To.Value.Date.AddDays(1), DateTimeKind.Unspecified), OrderHistoryService.JapanOffset);
            query = query.Where(x => x.RecordedAt < to);
        }

        var keyword = filter.Keyword.Trim();
        if (keyword.Length == 0) return query;
        if (keyword.StartsWith("E-", StringComparison.OrdinalIgnoreCase) && TryGetEmployeeId(keyword, out var exactId))
            return query.Where(x => x.EmployeeId == exactId);
        var upper = keyword.ToUpperInvariant();
        var matches = query.Where(x => x.EmployeeName.ToUpper().Contains(upper)
            || x.Operation.ToUpper().Contains(upper)
            || x.ActorName.ToUpper().Contains(upper)
            || (x.BeforeOfficeName ?? "").ToUpper().Contains(upper)
            || x.AfterOfficeName.ToUpper().Contains(upper)
            || (x.BeforeRoleName ?? "").ToUpper().Contains(upper)
            || x.AfterRoleName.ToUpper().Contains(upper));
        if (TryGetEmployeeId(keyword, out var employeeId)) matches = matches.Union(query.Where(x => x.EmployeeId == employeeId));
        return matches;
    }

    private static bool TryGetEmployeeId(string keyword, out int employeeId)
    {
        var value = keyword.Trim();
        if (value.StartsWith("E-", StringComparison.OrdinalIgnoreCase)) value = value[2..];
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out employeeId) && employeeId > 0;
    }

    private static IQueryable<VisibilityHistoryEntry> ApplyVisibilityFilters(IQueryable<VisibilityHistoryEntry> query,
        HistoryManagementFilter filter, int officeId, bool isAdmin)
    {
        if (!isAdmin) query = query.Where(x => salesVisibilityModules.Contains(x.Module)
            && (x.ScopeOfficeId == officeId || x.Module == "商品管理"));
        if (filter.Module.Length > 0) query = query.Where(x => x.Module == filter.Module);
        if (filter.Operation.Length > 0) query = query.Where(x => x.Operation == filter.Operation);
        if (filter.OperationGroup.Length > 0)
        {
            var operations = new[] { "非表示", "再表示" }.Where(operation => MatchesGroup(operation, filter.OperationGroup)).ToArray();
            query = query.Where(x => operations.Contains(x.Operation));
        }
        if (!string.IsNullOrWhiteSpace(filter.Actor)) query = query.Where(x => x.ActorName.Contains(filter.Actor.Trim()));
        if (!string.IsNullOrWhiteSpace(filter.TargetName)) query = query.Where(x => x.TargetName.Contains(filter.TargetName.Trim()));
        if (!string.IsNullOrWhiteSpace(filter.TargetNumber)) query = query.Where(x => x.TargetCode.Contains(filter.TargetNumber.Trim()));
        if (filter.From is { } start)
        {
            var from = AtStartOfDay(start);
            query = query.Where(x => x.RecordedAt >= from);
        }
        if (filter.To is { } end && end.Date < DateTime.MaxValue.Date)
        {
            var to = AtStartOfDay(end.Date.AddDays(1));
            query = query.Where(x => x.RecordedAt < to);
        }
        var term = filter.Keyword.Trim();
        return term.Length == 0 ? query : query.Where(x => x.TargetName.Contains(term) || x.TargetCode.Contains(term)
            || x.ActorName.Contains(term) || x.Operation.Contains(term) || x.Reason.Contains(term) || x.Comment.Contains(term));
    }

    private static IQueryable<InventoryActivity> ApplyStockFilters(IQueryable<InventoryActivity> query, HistoryManagementFilter filter,
        int officeId, bool isAdmin)
    {
        if (!isAdmin) query = query.Where(x => x.ActorOfficeId == officeId);
        if (filter.OperationGroup.Length > 0 || filter.Operation.Length > 0)
        {
            var kinds = Enum.GetValues<InventoryActivityKind>().Where(kind =>
                (filter.OperationGroup.Length == 0 || MatchesGroup(InventoryOperation(kind), filter.OperationGroup))
                && (filter.Operation.Length == 0 || filter.Operation == InventoryOperation(kind))).ToArray();
            query = query.Where(x => kinds.Contains(x.Kind));
        }
        if (!string.IsNullOrWhiteSpace(filter.Actor)) query = query.Where(x => x.ActorName.Contains(filter.Actor.Trim()));
        if (!string.IsNullOrWhiteSpace(filter.TargetName)) query = query.Where(x => x.ProductName.Contains(filter.TargetName.Trim()));
        if (!string.IsNullOrWhiteSpace(filter.TargetNumber))
            query = TryGetProductId(filter.TargetNumber, out var target) ? query.Where(x => x.ProductId == target) : query.Where(_ => false);
        if (filter.From is { } start)
        {
            var from = AtStartOfDay(start);
            query = query.Where(x => x.OccurredAt >= from);
        }
        if (filter.To is { } end && end.Date < DateTime.MaxValue.Date)
        {
            var to = AtStartOfDay(end.Date.AddDays(1));
            query = query.Where(x => x.OccurredAt < to);
        }
        var term = filter.Keyword.Trim();
        var hasId = TryGetProductId(term, out var productId);
        return term.Length == 0 ? query : query.Where(x => x.ProductName.Contains(term) || x.ActorName.Contains(term)
            || x.Reason.Contains(term) || (hasId && x.ProductId == productId));
    }

    private static DateTimeOffset AtStartOfDay(DateTime date) =>
        new(DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified), OrderHistoryService.JapanOffset);

    private static bool TryGetProductId(string value, out int id)
    {
        var number = value.Trim();
        if (number.StartsWith("P-", StringComparison.OrdinalIgnoreCase)) number = number[2..];
        return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
    }

    internal static string GroupFor(string operation) => operation switch
    {
        OrderHistoryOperations.Created or "社員登録" => "登録",
        OrderHistoryOperations.Updated or "所属・権限変更" => "更新",
        OrderHistoryOperations.Confirmed => "確定",
        "在庫数の調整" or "入庫確定（在庫増加）" or "注文確定（在庫減少）" => "在庫更新",
        OrderHistoryOperations.Hidden or "非表示" => "非表示",
        OrderHistoryOperations.Restored or "再表示" => "復元",
        _ => "その他"
    };

    private static bool MatchesGroup(string operation, string group) => GroupFor(operation) == (group == "再表示" ? "復元" : group);

    private static string InventoryOperation(InventoryActivityKind kind) => kind switch
    {
        InventoryActivityKind.Adjustment => "在庫数の調整",
        InventoryActivityKind.Receipt => "入庫確定（在庫増加）",
        InventoryActivityKind.OrderConfirmation => "注文確定（在庫減少）",
        InventoryActivityKind.Hidden => "非表示",
        InventoryActivityKind.Restored => "再表示",
        _ => "その他"
    };

    private static HistoryEventRow ToEventRow(OrderOperationHistory entry)
    {
        var display = new OrderHistoryDisplayRow(entry);
        return new(entry.Id, entry.RecordedAt, OrdersModule, entry.Operation, display.OrderNumber,
            entry.CustomerName, display.ChangeSummary, string.IsNullOrWhiteSpace(entry.ActorName) ? "未記録" : entry.ActorName,
            entry.Details, entry.OrderId, null, entry, null)
        { OfficeName = RecordedOrUnknown(entry.ActorOfficeName), Result = entry.Operation == OrderHistoryOperations.Baseline ? "未記録" : "成功" };
    }

    private static HistoryEventRow ToEventRow(EmployeeAssignmentHistory entry)
    {
        var beforeOffice = entry.BeforeOfficeName ?? "未記録";
        var beforeRole = entry.BeforeRoleName ?? "未記録";
        var summary = entry.Operation == "社員登録"
            ? $"初期所属：{entry.AfterOfficeName}、役割：{entry.AfterRoleName}"
            : $"所属：{beforeOffice} → {entry.AfterOfficeName}、役割：{beforeRole} → {entry.AfterRoleName}";
        var detail = string.Join(Environment.NewLine,
            $"変更前営業所：{beforeOffice}", $"変更後営業所：{entry.AfterOfficeName}",
            $"変更前役割：{beforeRole}", $"変更後役割：{entry.AfterRoleName}");
        return new(entry.Id, entry.RecordedAt, EmployeesModule, entry.Operation, $"E-{entry.EmployeeId:0000}",
            entry.EmployeeName, summary, string.IsNullOrWhiteSpace(entry.ActorName) ? "未記録" : entry.ActorName,
            detail, null, entry.EmployeeId, null, entry) { Result = "成功" };
    }

    private static HistoryEventRow ToEventRow(VisibilityHistoryEntry entry) =>
        new(entry.Id, entry.RecordedAt, entry.Module, entry.Operation, entry.TargetCode, entry.TargetName, entry.Reason,
            RecordedOrUnknown(entry.ActorName), entry.Comment, null, null, null, null)
        { OfficeName = RecordedOrUnknown(entry.ActorOfficeName), Result = "成功", VisibilityEntry = entry };

    private static HistoryEventRow ToEventRow(InventoryActivity entry)
    {
        var delta = entry.Before is int before && entry.After is int after
            ? $"在庫数 {before:N0} → {after:N0}（{(long)after - before:+0;-0;0}）" : "";
        return new(entry.Id, entry.OccurredAt, StockModule, InventoryOperation(entry.Kind), $"P-{entry.ProductId:0000}",
            entry.ProductName, delta.Length == 0 ? entry.Reason : delta, RecordedOrUnknown(entry.ActorName), entry.Reason, null, null, null, null)
        { Result = "成功", InventoryEntry = entry };
    }

    private static string RecordedOrUnknown(string? value) => string.IsNullOrWhiteSpace(value) ? "未記録" : value;

    private sealed class EventKey
    {
        public long Id { get; init; }
        public DateTimeOffset RecordedAt { get; init; }
        public int Source { get; init; }
    }

    private sealed record EventSources(IQueryable<OrderOperationHistory>? Orders, IQueryable<EmployeeAssignmentHistory>? Assignments,
        IQueryable<InventoryActivity>? Stock, IQueryable<VisibilityHistoryEntry>? Visibility, IQueryable<EventKey>? Keys);
}
