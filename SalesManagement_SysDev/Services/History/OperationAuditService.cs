using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;

namespace SalesManagement_SysDev;

/// <summary>Captures allowlisted changes made by one existing business transaction.</summary>
internal sealed class OperationAuditService : IDisposable, IAsyncDisposable
{
    private sealed record Target(string Module, string Type, string Prefix, string? Office, string? Name, string[] Fields);
    private sealed record Change(EntityEntry Entry, Target Target, Dictionary<string, object?>? Before,
        Dictionary<string, object?>? After, int? BeforeOffice, string? Reason);
    private sealed record Actor(int Id, string Name, int OfficeId, string OfficeName);
    private sealed record Line(EntityEntry Entry, string Module, string ParentProperty,
        Dictionary<string, object?>? Before, string[] Fields, bool Deleted);

    private static readonly Dictionary<Type, Target> Targets = new()
    {
        [typeof(TOrder)] = new("orders", "order", "ORD-", "SoId", null, ["ClId", "EmId", "SoId", "OrDate", "OrDeliveryDate", "OrStateFlag", "OrFlag"]),
        [typeof(OrderDraftRecord)] = new("orders", "order_draft", "DRAFT-", "ScopeOfficeId", null, ["RegisteredOrderId", "UpdatedAt", "ScopeOfficeId"]),
        [typeof(TChumon)] = new("chumon", "chumon", "CH-", "SoId", null, ["ClId", "EmId", "SoId", "OrId", "ChDate", "ChStateFlag", "ChFlag"]),
        [typeof(THattyu)] = new("purchasing", "purchase", "PO-", "RegisteredOfficeId", null, ["MaId", "EmId", "RegisteredOfficeId", "HaDate", "WaWarehouseFlag", "HaFlag"]),
        [typeof(TWarehousing)] = new("warehousing", "receipt", "IN-", null, null, ["HaId", "EmId", "WaDate", "WaShelfFlag", "WaFlag"]),
        [typeof(TSyukko)] = new("outbound", "outbound", "OUT-", "SoId", null, ["ClId", "EmId", "SoId", "OrId", "SyDate", "SyStateFlag", "SyFlag"]),
        [typeof(TArrival)] = new("arrival", "arrival", "AR-", "SoId", null, ["ClId", "EmId", "SoId", "OrId", "ArDate", "ArStateFlag", "ArFlag"]),
        [typeof(TShipment)] = new("shipping", "shipment", "SH-", "SoId", null, ["ClId", "EmId", "SoId", "OrId", "ShFinishDate", "ShStateFlag", "ShFlag"]),
        [typeof(TSale)] = new("sales", "sale", "SL-", "SoId", null, ["ClId", "EmId", "SoId", "OrId", "SaDate", "SaFlag"]),
        [typeof(TStock)] = new("inventory", "stock", "ST-", null, null, ["PrId", "StQuantity", "StFlag"]),
        [typeof(InventorySetting)] = new("inventory", "inventory_setting", "P-", null, null, ["Mode", "ReorderPoint", "OrderQuantity", "IntervalDays", "TargetQuantity", "NextOrderDate"]),
        [typeof(MClient)] = new("customer", "customer", "C-", "SoId", "ClName", ["ClName", "SoId", "ClFlag"]),
        [typeof(MProduct)] = new("product", "product", "P-", null, "PrName", ["PrName", "MaId", "ScId", "Price", "PrJcode", "PrSafetyStock", "PrModelNumber", "PrColor", "PrReleaseDate", "PrFlag"]),
        [typeof(MEmployee)] = new("employee", "employee", "E-", null, "EmName", ["EmName", "SoId", "PoId", "EmHiredate", "EmFlag"])
    };

    private static readonly Dictionary<Type, (string Module, string Parent, string[] Fields)> Lines = new()
    {
        [typeof(TOrderDetail)] = ("orders", "OrId", ["PrId", "OrQuantity", "OrTotalPrice"]),
        [typeof(TChumonDetail)] = ("chumon", "ChId", ["PrId", "ChQuantity"]),
        [typeof(THattyuDetail)] = ("purchasing", "HaId", ["PrId", "HaQuantity"]),
        [typeof(TWarehousingDetail)] = ("warehousing", "WaId", ["PrId", "WaQuantity"]),
        [typeof(TSyukkoDetail)] = ("outbound", "SyId", ["PrId", "SyQuantity"]),
        [typeof(TArrivalDetail)] = ("arrival", "ArId", ["PrId", "ArQuantity"]),
        [typeof(TShipmentDetail)] = ("shipping", "ShId", ["PrId", "ShQuantity"]),
        [typeof(TSaleDetail)] = ("sales", "SaId", ["PrId", "SaQuantity", "SaPrTotalPrice"])
    };

    private readonly SalesManagementContext db;
    private readonly IDbContextTransaction transaction;
    private readonly string module;
    private readonly string operation;
    private readonly string? reason;
    private readonly int? employeeId;
    private readonly bool usesVerifiedCredentials;
    private readonly Guid commandId;
    private readonly List<Change> changes = [];
    private readonly List<Line> lines = [];
    private readonly HashSet<OrderOperationHistory> orderHistory = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<EmployeeAssignmentHistory> employeeHistory = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<InventoryActivity> inventoryHistory = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, (DateTime? Before, DateTime? After)> receiptDates = new(ReferenceEqualityComparer.Instance);
    private Actor? actor;
    private bool detached;

    private OperationAuditService(SalesManagementContext db, IDbContextTransaction transaction,
        string module, string operation, string? reason, Guid? commandId, int? credentialActor)
    {
        this.db = db;
        this.transaction = transaction;
        this.module = module;
        this.operation = operation;
        this.reason = reason;
        this.commandId = commandId ?? Guid.NewGuid();
        employeeId = credentialActor ?? AppSession.Employee?.EmId;
        usesVerifiedCredentials = credentialActor.HasValue;
        db.SavingChanges += CollectLegacyEntries;
        db.SavingChanges += CaptureChanges;
    }

    internal static OperationAuditService Begin(SalesManagementContext db, IsolationLevel isolation,
        string module, string operation, string? reason = null, Guid? commandId = null, int? credentialActor = null)
    {
        var transaction = db.Database.BeginTransaction(isolation);
        try
        {
            OperationHistorySchema.EnsureAvailableForWrite(db);
            if (commandId is { } stableId)
            {
                var resource = $"SalesManagement.OperationHistory.Command.{stableId:D}";
                db.Database.ExecuteSqlInterpolated($"""
                    DECLARE @result int;
                    EXEC @result = sys.sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive',
                        @LockOwner = 'Transaction', @LockTimeout = 15000;
                    IF @result < 0 THROW 51004, N'操作履歴の処理を再試行してください。', 1;
                    """);
                if (db.OperationHistories.Any(row => row.CommandId == stableId && row.IsCommandRoot))
                    throw new InvalidOperationException("この処理は記録済みです。一覧を更新してください。");
            }
            return new(db, transaction, module, operation, reason, commandId, credentialActor);
        }
        catch
        {
            transaction.Dispose();
            throw;
        }
    }

    internal static async Task<OperationAuditService> BeginAsync(SalesManagementContext db, IsolationLevel isolation,
        string module, string operation)
    {
        var transaction = await db.Database.BeginTransactionAsync(isolation);
        try
        {
            await OperationHistorySchema.EnsureAvailableForWriteAsync(db);
            return new(db, transaction, module, operation, null, null, null);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    // The requested receipt date is updated by the purchase service through SQL, outside EF's change tracker.
    internal void RecordRequestedReceiptDate(THattyu order, DateTime? before, DateTime? after) =>
        receiptDates[order] = (before, after);

    private void CaptureChanges(object? sender, SavingChangesEventArgs args)
    {
        var entries = db.ChangeTracker.Entries().ToArray();
        var changed = entries.Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToArray();
        var changedEntities = changed.Select(entry => entry.Entity).ToHashSet(ReferenceEqualityComparer.Instance);
        var changedLines = changed.Where(entry => Lines.ContainsKey(entry.Metadata.ClrType)).ToArray();
        var lineTargets = changedLines.Select(entry =>
        {
            var line = Lines[entry.Metadata.ClrType];
            return (line.Module, entry.Property(line.Parent).CurrentValue);
        }).ToHashSet();
        var rootChanges = entries.Where(entry =>
            Targets.TryGetValue(entry.Metadata.ClrType, out var target)
            && (target.Module == module && (changedEntities.Contains(entry.Entity) || receiptDates.ContainsKey(entry.Entity)
                    || lineTargets.Contains((target.Module, KeyValue(entry))))
                || entry.State == EntityState.Added && target.Type != "order_draft"
                   && (target.Module != "inventory" || module == "product"))).ToArray();

        if (rootChanges.Length == 0) return;
        actor ??= ReadActor();
        foreach (var entry in rootChanges)
        {
            var target = Targets[entry.Metadata.ClrType];
            var before = entry.State == EntityState.Added ? null : Snapshot(entry, target.Fields, true);
            var after = entry.State == EntityState.Deleted ? null : Snapshot(entry, target.Fields, false);
            if (entry.State == EntityState.Modified && after != null)
            {
                var privateFields = entry.Entity switch
                {
                    TOrder => new[] { "ClCharge" },
                    MClient => new[] { "ClAddress", "ClPhone", "ClPostal", "ClFax" },
                    MEmployee => new[] { "EmPhone", "EmPassword", "EmPasswordHash" },
                    _ => Array.Empty<string>()
                };
                var changedFields = privateFields.Where(name => entry.Property(name).IsModified).ToArray();
                if (changedFields.Length != 0) after["ChangedPrivateFields"] = changedFields;
            }
            var beforeOffice = target.Office == null ? null : entry.Property(target.Office).OriginalValue as int?;
            var reasonProperty = entry.Properties.FirstOrDefault(property =>
                property.Metadata.Name.EndsWith("Hidden", StringComparison.Ordinal));
            var capturedReason = operation == "hide" ? reasonProperty?.CurrentValue as string : null;
            changes.Add(new(entry, target, before, after, beforeOffice, capturedReason));
        }

        foreach (var entry in changedLines)
        {
            var target = Lines[entry.Metadata.ClrType];
            lines.Add(new(entry, target.Module, target.Parent,
                entry.State == EntityState.Added ? null : Snapshot(entry, target.Fields, true),
                target.Fields, entry.State == EntityState.Deleted));
        }
    }

    private Actor ReadActor()
    {
        var session = AppSession.Employee;
        if (employeeId is not int id || !usesVerifiedCredentials && session?.EmId != id)
            throw new UnauthorizedAccessException("操作履歴の実行社員を確認できません。");

        var actor = db.MEmployees.AsNoTracking()
            .Where(row => row.EmId == id && row.EmFlag == 0 && (usesVerifiedCredentials || row.Po.PoFlag == 0))
            .Select(row => new Actor(row.EmId, row.EmName, row.SoId, row.So.SoName))
            .SingleOrDefault();
        return actor ?? throw new UnauthorizedAccessException("操作履歴の実行社員を確認できません。");
    }

    // A separate save often writes the legacy event after an identity has been assigned.
    private void CollectLegacyEntries(object? sender, SavingChangesEventArgs args)
    {
        foreach (var entry in db.ChangeTracker.Entries().Where(entry => entry.State == EntityState.Added))
        {
            if (entry.Entity is OrderOperationHistory order) orderHistory.Add(order);
            if (entry.Entity is EmployeeAssignmentHistory employee) employeeHistory.Add(employee);
            if (entry.Entity is InventoryActivity inventory) inventoryHistory.Add(inventory);
        }
    }

    private void StageEvents()
    {
        Detach();
        if (actor == null || changes.Count == 0) return;
        if (!usesVerifiedCredentials && AppSession.Employee?.EmId != actor.Id)
            throw new UnauthorizedAccessException("操作履歴の実行社員が変更されました。");

        var histories = new List<OperationHistory>();
        var linesByTarget = lines.ToLookup(line => (line.Module, line.Entry.Property(line.ParentProperty).CurrentValue));
        var ordersById = orderHistory.ToLookup(row => (int?)row.OrderId);
        var employeesById = employeeHistory.ToLookup(row => (int?)row.EmployeeId);
        foreach (var group in changes.GroupBy(change => (change.Target.Type, Key: KeyValue(change.Entry))))
        {
            var first = group.First();
            var last = group.Last();
            var target = first.Target;
            var key = Convert.ToString(group.Key.Key, CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(key)) throw new InvalidOperationException("操作履歴の対象を確認できません。");
            var before = first.Before;
            var after = last.After;
            if (target.Type == "order_draft" && operation == "register") continue;
            var related = linesByTarget[(target.Module, group.Key.Key)].ToArray();
            if (before != null && related.Length != 0)
                before["ChangedLines"] = related.Where(line => line.Before != null).Select(line => line.Before).ToArray();
            if (after != null && related.Length != 0)
                after["ChangedLines"] = related.Where(line => !line.Deleted)
                    .Select(line => Snapshot(line.Entry, line.Fields, false)).ToArray();
            if (receiptDates.TryGetValue(last.Entry.Entity, out var dates) && after != null)
            {
                if (before != null) before["RequestedReceiptDate"] = dates.Before;
                after["RequestedReceiptDate"] = dates.After;
            }
            var beforeJson = before == null ? null : JsonSerializer.Serialize(before);
            var afterJson = after == null ? null : JsonSerializer.Serialize(after);
            var isRoot = target.Module == module;
            var code = isRoot ? operation : "generate";
            if (beforeJson == afterJson && code is not ("change_password" or "save_draft" or "delete_draft")) continue;
            if (!isRoot && before != null) continue;

            var id = group.Key.Key as int?;
            var legacyOrder = target.Type == "order" ? ordersById[id].SingleOrDefault() : null;
            var legacyEmployee = target.Type == "employee" ? employeesById[id].SingleOrDefault() : null;
            var adjustment = code == "adjust_stock" ? inventoryHistory.SingleOrDefault(row => row.Kind == InventoryActivityKind.Adjustment) : null;
            var office = ResolveOffice(last);
            if (target.Type == "customer" && before != null && first.BeforeOffice != office) office = null;
            var name = ResolveName(last);
            var numberFormat = target.Module is "customer" or "product" or "employee" or "sales"
                || target.Type == "inventory_setting" ? "D4" : "D6";
            var record = new OperationHistory
            {
                CommandId = commandId,
                ModuleCode = target.Module,
                TargetType = target.Type,
                TargetKey = key,
                TargetNumber = target.Prefix + (id?.ToString(numberFormat, CultureInfo.InvariantCulture) ?? key),
                TargetName = name ?? legacyOrder?.CustomerName ?? adjustment?.ProductName,
                ScopeOfficeId = adjustment?.TransactionOfficeId ?? (office is > 0 ? office : null),
                OperationCode = legacyEmployee != null && code == "update" ? "change_assignment" : code,
                ActorEmployeeId = actor.Id,
                ActorName = actor.Name,
                ActorOfficeId = actor.OfficeId,
                ActorOfficeName = actor.OfficeName,
                BeforeJson = code == "change_password" ? null : beforeJson,
                AfterJson = code == "change_password" ? null : afterJson,
                Reason = isRoot && !string.IsNullOrWhiteSpace(reason) ? reason.Trim() : last.Reason,
                ApproverEmployeeId = adjustment?.ApproverId,
                ApprovedAt = adjustment?.ApproverId is null ? null : adjustment.OccurredAt,
                LegacySource = legacyOrder != null ? "order" : legacyEmployee != null ? "employee_assignment" : null,
                LegacyEventId = legacyOrder?.Id ?? legacyEmployee?.Id
            };
            histories.Add(record);
        }

        if (histories.Count == 0) return;
        var root = histories.FirstOrDefault(row => row.ModuleCode == module)
            ?? throw new InvalidOperationException("操作履歴の主対象を確認できません。");
        root.IsCommandRoot = true;
        db.OperationHistories.AddRange(histories);
    }

    private int? ResolveOffice(Change change)
    {
        if (change.Target.Office is { } property) return change.Entry.Property(property).CurrentValue as int?;
        if (change.Entry.Entity is not TWarehousing receipt) return null;
        return db.THattyus.Where(order => order.HaId == receipt.HaId)
            .Select(order => order.RegisteredOfficeId).SingleOrDefault();
    }

    private string? ResolveName(Change change)
    {
        if (change.Target.Name is { } name) return change.Entry.Property(name).CurrentValue as string;
        if (change.Entry.Metadata.FindProperty("ClId") != null
            && change.Entry.Property("ClId").CurrentValue is int customerId)
            return db.MClients.Where(row => row.ClId == customerId).Select(row => row.ClName).SingleOrDefault();
        return change.Entry.Entity switch
        {
            THattyu order => db.MMakers.Where(row => row.MaId == order.MaId).Select(row => row.MaName).SingleOrDefault(),
            TWarehousing receipt => db.THattyus.Where(row => row.HaId == receipt.HaId).Select(row => row.Ma.MaName).SingleOrDefault(),
            TStock stock => db.MProducts.Where(row => row.PrId == stock.PrId).Select(row => row.PrName).SingleOrDefault(),
            InventorySetting setting => db.MProducts.Where(row => row.PrId == setting.ProductId).Select(row => row.PrName).SingleOrDefault(),
            _ => null
        };
    }

    private static object? KeyValue(EntityEntry entry) =>
        entry.Property(entry.Metadata.FindPrimaryKey()!.Properties.Single().Name).CurrentValue;

    private static Dictionary<string, object?> Snapshot(EntityEntry entry, string[] fields, bool original) =>
        fields.ToDictionary(field => field,
            field => original ? entry.Property(field).OriginalValue : entry.Property(field).CurrentValue);

    internal void Commit()
    {
        StageEvents();
        if (db.ChangeTracker.Entries<OperationHistory>().Any(entry => entry.State == EntityState.Added)) db.SaveChanges();
        transaction.Commit();
    }

    internal async Task CommitAsync()
    {
        StageEvents();
        if (db.ChangeTracker.Entries<OperationHistory>().Any(entry => entry.State == EntityState.Added)) await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    internal void Rollback() => transaction.Rollback();

    private void Detach()
    {
        if (detached) return;
        db.SavingChanges -= CaptureChanges;
        db.SavingChanges -= CollectLegacyEntries;
        detached = true;
    }

    public void Dispose()
    {
        Detach();
        transaction.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        Detach();
        await transaction.DisposeAsync();
    }
}
