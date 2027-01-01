using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public static partial class HistoryManagementService
{
    private static readonly IReadOnlyDictionary<string, string> SharedModules = new Dictionary<string, string>
    {
        ["orders"] = OrdersModule, ["chumon"] = "注文管理", ["purchasing"] = "発注管理",
        ["warehousing"] = "入庫管理", ["outbound"] = "出庫管理", ["arrival"] = "入荷管理",
        ["shipping"] = "出荷管理", ["sales"] = "売上管理", ["inventory"] = "在庫管理",
        ["customer"] = "顧客管理", ["product"] = "商品管理", ["employee"] = EmployeesModule
    };

    internal static string GetSharedModuleCode(string module) => SharedModules.Single(item => item.Value == module).Key;

    private sealed record SharedOperation(string Code, string Label, string[] Modules);
    private static readonly SharedOperation[] SharedOperations =
    [
        new("register", "登録", ["orders", "purchasing", "customer", "product", "employee"]),
        new("import", "CSV取込", ["orders"]),
        new("generate", "生成", ["chumon", "warehousing", "outbound", "arrival", "shipping", "sales", "inventory"]),
        new("update", "更新", ["orders", "purchasing", "customer", "product", "employee"]),
        new("confirm", "確定", ["orders", "chumon", "purchasing", "warehousing", "outbound", "arrival", "shipping"]),
        new("hide", "非表示", SharedModules.Keys.ToArray()),
        new("restore", "表示復帰", ["orders", "purchasing", "warehousing", "inventory", "customer", "product"]),
        new("assign_office", "営業所設定", ["purchasing"]),
        new("adjust_stock", "在庫調整", ["inventory"]),
        new("update_reorder", "発注方式変更", ["inventory"]),
        new("change_assignment", "所属・権限変更", ["employee"]),
        new("change_password", "パスワード変更", ["employee"]),
        new("save_draft", "下書き保存", ["orders"]),
        new("delete_draft", "下書き削除", ["orders"])
    ];

    internal static IEnumerable<string> GetOperationOptions(string role, string module)
    {
        var allowed = GetModules(role).Where(x => x.Key.Length != 0 && (module is "" or "すべて" || module == x.Key))
            .Select(x => x.Key).ToHashSet();
        var options = SharedOperations.Where(op => op.Modules.Any(code => allowed.Contains(SharedModules[code])))
            .Select(op => op.Label);
        if (allowed.Contains(OrdersModule)) options = options.Concat(OrderHistoryOperations.All);
        if (allowed.Contains(EmployeesModule)) options = options.Concat(EmployeeOperations);
        return options.Distinct();
    }

    private static Task<bool> HasSharedHistoryAsync(SalesManagementContext db, CancellationToken token) =>
        db.Database.SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID(N'dbo.T_OperationHistory', N'U') IS NULL THEN 0 ELSE 1 END AS [Value]")
            .AnyAsync(value => value == 1, token);

    private static IQueryable<OperationHistory> VisibleSharedEvents(SalesManagementContext db, MEmployee viewer)
    {
        var query = db.OperationHistories.AsNoTracking();
        if (viewer.Po.PoName == "管理者")
            return query.Where(row => row.TargetType != "order_draft" || row.ActorEmployeeId == viewer.EmId);

        // Check the current target as well as the event's original office before exposing non-order business details.
        var office = viewer.SoId;
        if (viewer.Po.PoName == "物流")
        {
            var destinations = OutboundService.GetAllowedDestinations(db, new(viewer.EmId, office, "物流"));
            return query.Where(row =>
                row.ModuleCode == "product" && row.TargetType == "product"
                    && db.MProducts.Any(x => x.PrId.ToString() == row.TargetKey)
                || row.ScopeOfficeId == office &&
                    (row.ModuleCode == "purchasing" && row.TargetType == "purchase"
                        && db.THattyus.Any(x => x.HaId.ToString() == row.TargetKey && x.RegisteredOfficeId == office && x.HaFlag == 0)
                    || row.ModuleCode == "warehousing" && row.TargetType == "receipt"
                        && db.TWarehousings.Any(x => x.WaId.ToString() == row.TargetKey && x.Ha.RegisteredOfficeId == office && x.WaFlag == 0)
                    || row.ModuleCode == "inventory" && row.TargetType == "stock"
                        && db.TStocks.Any(x => x.StId.ToString() == row.TargetKey && x.StFlag == 0 && x.Pr.PrFlag == 0))
                || row.ModuleCode == "outbound" && row.TargetType == "outbound"
                    && db.TSyukkos.Any(x => x.SyId.ToString() == row.TargetKey && x.SyFlag == 0
                        && x.SoId == row.ScopeOfficeId && destinations.Contains(x.SoId)));
        }
        if (viewer.Po.PoName != "営業") return query.Where(_ => false);
        return query.Where(row => row.ScopeOfficeId == office &&
            (row.ModuleCode == "orders" && (row.TargetType == "order"
                 || row.TargetType == "order_draft" && row.ActorEmployeeId == viewer.EmId)
             || row.ModuleCode == "chumon" && row.TargetType == "chumon"
                 && db.TChumons.Any(x => x.SoId == office && x.ChFlag == 0 && x.ChId.ToString() == row.TargetKey)
             || row.ModuleCode == "arrival" && row.TargetType == "arrival"
                 && db.TArrivals.Any(x => x.SoId == office && x.ArFlag == 0 && x.ArId.ToString() == row.TargetKey)
             || row.ModuleCode == "shipping" && row.TargetType == "shipment"
                 && db.TShipments.Any(x => x.SoId == office && x.ShFlag == 0 && x.ShId.ToString() == row.TargetKey)
             || row.ModuleCode == "sales" && row.TargetType == "sale"
                 && db.TSales.Any(x => x.SoId == office && x.SaFlag == 0 && x.SaId.ToString() == row.TargetKey)
             || row.ModuleCode == "customer" && row.TargetType == "customer"
                 && db.MClients.Any(x => x.SoId == office && x.ClFlag == 0 && x.ClId.ToString() == row.TargetKey)));
    }

    internal static async Task<HistoryEventRow?> ReadSharedDetailsAsync(SalesManagementContext db, long id, CancellationToken token)
    {
        var viewer = await GetAuthorizedViewerAsync(db, token, allowLogistics: true);
        var record = await VisibleSharedEvents(db, viewer).SingleOrDefaultAsync(x => x.Id == id, token);
        if (record == null) return null;
        return (await MaterializeSharedAsync(db, [record], token)).Single();
    }

    private static async Task<HistoryManagementPage> ReadSharedPageAsync(SalesManagementContext db, MEmployee viewer,
        HistoryManagementFilter filter, CancellationToken token)
    {
        var admin = viewer.Po.PoName == "管理者";
        var visible = VisibleSharedEvents(db, viewer);
        var shared = ApplySharedFilters(db, visible, filter);
        var orders = ApplyOrderFilters(db.OrderOperationHistories.AsNoTracking(), filter, viewer.SoId, admin)
            .Where(row => !db.OperationHistories.Any(x => x.LegacySource == "order" && x.LegacyEventId == row.Id));
        var employees = ApplyEmployeeFilters(db.EmployeeAssignmentHistories.AsNoTracking(), filter)
            .Where(row => !db.OperationHistories.Any(x => x.LegacySource == "employee_assignment" && x.LegacyEventId == row.Id));
        if (filter.EmployeeId.HasValue) orders = orders.Where(_ => false);
        if (!admin) employees = employees.Where(_ => false);

        var counts = (await shared.GroupBy(x => x.ModuleCode).Select(g => new { Code = g.Key, Count = g.Count() })
            .ToListAsync(token)).ToDictionary(x => SharedModules[x.Code], x => x.Count);
        if (viewer.Po.PoName == "物流")
        {
            orders = orders.Where(_ => false);
            foreach (var module in GetModules("物流"))
                if (module.Key.Length != 0) counts.TryAdd(module.Key, 0);
        }
        else counts[OrdersModule] = counts.GetValueOrDefault(OrdersModule) + await orders.CountAsync(token);
        if (admin)
        {
            counts[EmployeesModule] = counts.GetValueOrDefault(EmployeesModule) + await employees.CountAsync(token);
            counts[MasterModule] = counts[EmployeesModule];
        }
        counts[""] = counts.Where(pair => pair.Key != MasterModule).Sum(pair => pair.Value);
        var total = counts.GetValueOrDefault(filter.Module);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var page = Math.Clamp(filter.PageIndex, 0, total == 0 ? 0 : (total - 1) / pageSize);
        if (total == 0) return new([], 0, page, pageSize, counts);

        var moduleKey = filter.Module == MasterModule ? EmployeesModule : filter.Module;
        if (moduleKey.Length != 0)
        {
            var code = SharedModules.Single(pair => pair.Value == moduleKey).Key;
            shared = shared.Where(x => x.ModuleCode == code);
            if (moduleKey != OrdersModule) orders = orders.Where(_ => false);
            if (moduleKey != EmployeesModule) employees = employees.Where(_ => false);
        }

        // Project comparable scalar columns, and load payloads and legacy details only for the selected page.
        var orderKeys = orders.Select(x => new
        {
            x.Id, x.RecordedAt, Source = 0,
            Module = Convert.ToString(OrdersModule)!, Operation = Convert.ToString(x.Operation)!,
            Number = Convert.ToString("ORD-" + (x.OrderId < 1000000
                ? (1000000 + x.OrderId).ToString().Substring(1) : x.OrderId.ToString()))!,
            Name = Convert.ToString(x.CustomerName)!, Actor = Convert.ToString(x.ActorName)!
        });
        var employeeKeys = employees.Select(x => new
        {
            x.Id, x.RecordedAt, Source = 1,
            Module = Convert.ToString(EmployeesModule)!, Operation = Convert.ToString(x.Operation)!,
            Number = Convert.ToString("E-" + (x.EmployeeId < 10000
                ? (10000 + x.EmployeeId).ToString().Substring(1) : x.EmployeeId.ToString()))!,
            Name = Convert.ToString(x.EmployeeName)!, Actor = Convert.ToString(x.ActorName)!
        });
        var sharedKeys = shared.Select(x => new
        {
            x.Id, x.RecordedAt, Source = 2,
            Module = Convert.ToString(x.ModuleCode == "orders" ? "受注管理" : x.ModuleCode == "chumon" ? "注文管理"
                : x.ModuleCode == "purchasing" ? "発注管理" : x.ModuleCode == "warehousing" ? "入庫管理"
                : x.ModuleCode == "outbound" ? "出庫管理" : x.ModuleCode == "arrival" ? "入荷管理"
                : x.ModuleCode == "shipping" ? "出荷管理" : x.ModuleCode == "sales" ? "売上管理"
                : x.ModuleCode == "inventory" ? "在庫管理" : x.ModuleCode == "customer" ? "顧客管理"
                : x.ModuleCode == "product" ? "商品管理" : "社員管理")!,
            Operation = Convert.ToString(x.OperationCode == "register" ? "登録" : x.OperationCode == "import" ? "CSV取込"
                : x.OperationCode == "generate" ? "生成" : x.OperationCode == "update" ? "更新"
                : x.OperationCode == "confirm" ? "確定" : x.OperationCode == "hide" ? "非表示"
                : x.OperationCode == "restore" ? "表示復帰" : x.OperationCode == "assign_office" ? "営業所設定"
                : x.OperationCode == "adjust_stock" ? "在庫調整" : x.OperationCode == "update_reorder" ? "発注方式変更"
                : x.OperationCode == "change_assignment" ? "所属・権限変更" : x.OperationCode == "change_password" ? "パスワード変更"
                : x.OperationCode == "save_draft" ? "下書き保存" : "下書き削除")!,
            Number = Convert.ToString(x.TargetNumber)!,
            Name = Convert.ToString(x.TargetName ?? "")!, Actor = Convert.ToString(x.ActorName)!
        });
        var keys = orderKeys.Concat(employeeKeys).Concat(sharedKeys);
        var sorted = filter.SortColumn switch
        {
            nameof(HistoryEventRow.Module) => filter.SortDescending ? keys.OrderByDescending(x => x.Module) : keys.OrderBy(x => x.Module),
            nameof(HistoryEventRow.Operation) => filter.SortDescending ? keys.OrderByDescending(x => x.Operation) : keys.OrderBy(x => x.Operation),
            nameof(HistoryEventRow.TargetNumber) => filter.SortDescending ? keys.OrderByDescending(x => x.Number) : keys.OrderBy(x => x.Number),
            nameof(HistoryEventRow.TargetName) => filter.SortDescending ? keys.OrderByDescending(x => x.Name) : keys.OrderBy(x => x.Name),
            nameof(HistoryEventRow.ActorName) => filter.SortDescending ? keys.OrderByDescending(x => x.Actor) : keys.OrderBy(x => x.Actor),
            _ => filter.SortDescending ? keys.OrderByDescending(x => x.RecordedAt) : keys.OrderBy(x => x.RecordedAt)
        };
        var selected = await sorted.ThenByDescending(x => x.RecordedAt).ThenBy(x => x.Source).ThenByDescending(x => x.Id)
            .Skip(page * pageSize).Take(pageSize).Select(x => new { x.Source, x.Id }).ToListAsync(token);
        var orderIds = selected.Where(x => x.Source == 0).Select(x => x.Id).ToArray();
        var employeeIds = selected.Where(x => x.Source == 1).Select(x => x.Id).ToArray();
        var sharedIds = selected.Where(x => x.Source == 2).Select(x => x.Id).ToArray();
        var rows = new Dictionary<(int, long), HistoryEventRow>();
        if (orderIds.Length != 0)
            foreach (var row in await orders.Where(x => orderIds.Contains(x.Id)).ToListAsync(token)) rows[(0, row.Id)] = ToEventRow(row);
        if (employeeIds.Length != 0)
            foreach (var row in await employees.Where(x => employeeIds.Contains(x.Id)).ToListAsync(token)) rows[(1, row.Id)] = ToEventRow(row);
        if (sharedIds.Length != 0)
        {
            var entries = await shared.Where(x => sharedIds.Contains(x.Id)).ToListAsync(token);
            foreach (var row in await MaterializeSharedAsync(db, entries, token)) rows[(2, row.EventId)] = row;
        }
        return new(selected.Where(x => rows.ContainsKey((x.Source, x.Id))).Select(x => rows[(x.Source, x.Id)]).ToArray(),
            total, page, pageSize, counts);
    }

    private static IQueryable<OperationHistory> ApplySharedFilters(SalesManagementContext db, IQueryable<OperationHistory> query, HistoryManagementFilter filter)
    {
        if (filter.EmployeeId is int employeeId)
            query = query.Where(x => x.ModuleCode == "employee" && x.TargetKey == employeeId.ToString());
        if (filter.From is DateTime from)
        {
            var start = new DateTimeOffset(DateTime.SpecifyKind(from.Date, DateTimeKind.Unspecified), OrderHistoryService.JapanOffset);
            query = query.Where(x => x.RecordedAt >= start);
        }
        if (filter.To is DateTime to && to.Date != DateTime.MaxValue.Date)
        {
            var end = new DateTimeOffset(DateTime.SpecifyKind(to.Date.AddDays(1), DateTimeKind.Unspecified), OrderHistoryService.JapanOffset);
            query = query.Where(x => x.RecordedAt < end);
        }
        if (!string.IsNullOrWhiteSpace(filter.Operation))
        {
            var codes = SharedOperations.Where(x => x.Label == filter.Operation).Select(x => x.Code).ToArray();
            query = query.Where(x => codes.Contains(x.OperationCode)
                || x.LegacySource == "order" && db.OrderOperationHistories.Any(row => row.Id == x.LegacyEventId && row.Operation == filter.Operation)
                || x.LegacySource == "employee_assignment" && db.EmployeeAssignmentHistories.Any(row => row.Id == x.LegacyEventId && row.Operation == filter.Operation));
        }
        var targetNumber = filter.TargetNumber.Trim();
        if (targetNumber.Length != 0)
        {
            var isOrderNumber = OrderNumberSearch.TryGetDigits(targetNumber, out var digits);
            query = query.Where(x => x.TargetNumber.Contains(targetNumber) || x.TargetKey == targetNumber
                || isOrderNumber && x.TargetType == "order" && x.TargetNumber.Substring(4).Contains(digits));
        }
        var targetName = filter.TargetName.Trim();
        if (targetName.Length != 0) query = query.Where(x => x.TargetName != null && x.TargetName.Contains(targetName));
        var actor = filter.Actor.Trim();
        if (actor.Length != 0)
        {
            var actorId = TryGetEmployeeId(actor, out var id) ? id : (int?)null;
            query = query.Where(x => x.ActorName.Contains(actor) || x.ActorEmployeeId == actorId);
        }
        var keyword = filter.Keyword.Trim();
        if (keyword.Length != 0)
        {
            var codes = SharedOperations.Where(x => x.Label.Contains(keyword)).Select(x => x.Code).ToArray();
            var orderHits = ApplyOrderKeyword(db.OrderOperationHistories.AsNoTracking(), keyword);
            var employeeHits = ApplyEmployeeFilters(db.EmployeeAssignmentHistories.AsNoTracking(), new() { Keyword = keyword });
            query = query.Where(x => x.TargetNumber.Contains(keyword) || x.TargetKey == keyword
                || x.TargetName != null && x.TargetName.Contains(keyword) || x.ActorName.Contains(keyword)
                || x.Reason != null && x.Reason.Contains(keyword) || codes.Contains(x.OperationCode)
                || x.LegacySource == "order" && orderHits.Any(legacy => legacy.Id == x.LegacyEventId)
                || x.LegacySource == "employee_assignment" && employeeHits.Any(legacy => legacy.Id == x.LegacyEventId));
        }
        return query;
    }

    private static async Task<HistoryEventRow[]> MaterializeSharedAsync(SalesManagementContext db,
        IReadOnlyList<OperationHistory> entries, CancellationToken token)
    {
        var orderIds = entries.Where(x => x.LegacySource == "order").Select(x => x.LegacyEventId!.Value).ToArray();
        var employeeIds = entries.Where(x => x.LegacySource == "employee_assignment").Select(x => x.LegacyEventId!.Value).ToArray();
        var orders = orderIds.Length == 0 ? new Dictionary<long, OrderOperationHistory>()
            : await db.OrderOperationHistories.AsNoTracking().Where(x => orderIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, token);
        var employees = employeeIds.Length == 0 ? new Dictionary<long, EmployeeAssignmentHistory>()
            : await db.EmployeeAssignmentHistories.AsNoTracking().Where(x => employeeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, token);
        return entries.Select(entry =>
        {
            if (entry.LegacyEventId is long legacyId)
            {
                if (entry.LegacySource == "order" && orders.TryGetValue(legacyId, out var order))
                    return ToEventRow(order) with { EventId = entry.Id, SharedEventId = entry.Id, RecordedAt = entry.RecordedAt };
                if (entry.LegacySource == "employee_assignment" && employees.TryGetValue(legacyId, out var employee))
                    return ToEventRow(employee) with { EventId = entry.Id, SharedEventId = entry.Id, RecordedAt = entry.RecordedAt };
            }
            var label = HistoryPresentation.Operation(SharedModules[entry.ModuleCode], entry.OperationCode);
            var comparisons = HistoryPresentation.Compare(SharedModules[entry.ModuleCode], entry.BeforeJson, entry.AfterJson);
            var summary = comparisons.Count == 0 ? entry.Reason ?? label : string.Join("、", comparisons.Take(3).Select(x => $"{x.Field}：{x.Before} → {x.After}"));
            var detail = entry.Reason == null ? label : $"{label}\n理由：{entry.Reason}";
            return new HistoryEventRow(entry.Id, entry.RecordedAt, SharedModules[entry.ModuleCode], label,
                entry.TargetNumber, entry.TargetName ?? "", summary, entry.ActorName, detail,
                null, null, null, null)
            { SharedEventId = entry.Id, BeforeJson = entry.BeforeJson, AfterJson = entry.AfterJson,
                Reason = entry.Reason, TargetType = entry.TargetType, TargetKey = entry.TargetKey,
                ActorOffice = entry.ActorOfficeName, ApproverId = entry.ApproverEmployeeId };
        }).ToArray();
    }

    private static async Task<IReadOnlyList<HistoryEventRow>> ReadSharedTimelineAsync(SalesManagementContext db,
        MEmployee viewer, HistoryEventRow target, CancellationToken token)
    {
        var query = VisibleSharedEvents(db, viewer);
        if (viewer.Po.PoName == "物流" && (target.SharedEventId == null || target.OrderId.HasValue || target.EmployeeId.HasValue))
            throw new UnauthorizedAccessException("対象の履歴を参照する権限がありません。");
        var selected = target.SharedEventId is long id ? await query.SingleOrDefaultAsync(x => x.Id == id, token) : null;
        if (target.SharedEventId.HasValue && selected == null)
            throw new UnauthorizedAccessException("対象の履歴を参照する権限がありません。");

        // Derive the target from the authorized stored event, never from caller-supplied IDs.
        if (selected != null)
        {
            int? recordId = int.TryParse(selected.TargetKey, out var key) ? key : null;
            target = target with { Module = SharedModules[selected.ModuleCode],
                OrderId = selected.TargetType == "order" ? recordId : null,
                EmployeeId = selected.TargetType == "employee" ? recordId : null };
        }
        var result = new List<HistoryEventRow>();
        if (target.Module == OrdersModule && target.OrderId is int orderId)
        {
            if (selected == null && viewer.Po.PoName != "管理者" && target.OrderEntry?.OfficeId != viewer.SoId)
                throw new UnauthorizedAccessException("対象の履歴を参照する権限がありません。");
            var legacy = db.OrderOperationHistories.AsNoTracking().Where(x => x.OrderId == orderId
                && !db.OperationHistories.Any(row => row.LegacySource == "order" && row.LegacyEventId == x.Id));
            if (viewer.Po.PoName != "管理者") legacy = legacy.Where(x => x.OfficeId == viewer.SoId);
            result.AddRange((await legacy.ToListAsync(token)).Select(ToEventRow));
            query = query.Where(row => row.ModuleCode == "orders" && row.TargetType == "order" && row.TargetKey == orderId.ToString());
        }
        else if (target.Module == EmployeesModule && target.EmployeeId.HasValue)
        {
            if (viewer.Po.PoName != "管理者")
                throw new UnauthorizedAccessException("対象の履歴を参照する権限がありません。");
            var employee = target.EmployeeId ?? int.Parse(selected!.TargetKey, System.Globalization.CultureInfo.InvariantCulture);
            var legacy = db.EmployeeAssignmentHistories.AsNoTracking().Where(x => x.EmployeeId == employee
                && !db.OperationHistories.Any(row => row.LegacySource == "employee_assignment" && row.LegacyEventId == x.Id));
            result.AddRange((await legacy.ToListAsync(token)).Select(ToEventRow));
            query = query.Where(row => row.ModuleCode == "employee" && row.TargetType == "employee" && row.TargetKey == employee.ToString());
        }
        else if (selected is { } record)
            query = query.Where(row => row.ModuleCode == record.ModuleCode && row.TargetType == record.TargetType && row.TargetKey == record.TargetKey);
        else throw new UnauthorizedAccessException("対象の履歴を参照する権限がありません。");
        result.AddRange(await MaterializeSharedAsync(db, await query.ToListAsync(token), token));
        return result.OrderBy(x => x.RecordedAt).ThenBy(x => x.SharedEventId.HasValue).ThenBy(x => x.EventId).ToArray();
    }
}
