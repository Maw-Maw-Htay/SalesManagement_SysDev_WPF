using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace SalesManagement_SysDev;

public sealed class VisibilityHistoryEntry
{
    public long Id { get; set; }
    public string Module { get; set; } = "";
    public int TargetId { get; set; }
    public string TargetCode { get; set; } = "";
    public string TargetName { get; set; } = "";
    public string Operation { get; set; } = "";
    public DateTimeOffset RecordedAt { get; set; }
    public int ActorId { get; set; }
    public string ActorName { get; set; } = "";
    public string ActorOfficeName { get; set; } = "";
    public int? ScopeOfficeId { get; set; }
    public string Reason { get; set; } = "";
    public string Comment { get; set; } = "";
}

public partial class SalesManagementContext
{
    public DbSet<VisibilityHistoryEntry> VisibilityHistory => Set<VisibilityHistoryEntry>();
}

internal static class VisibilityHistoryStore
{
    private const string TableCheck = "SELECT CASE WHEN OBJECT_ID(N'dbo.T_VisibilityHistory', N'U') IS NULL THEN 0 ELSE 1 END AS [Value]";

    internal static void Configure(ModelBuilder builder)
    {
        builder.Entity<VisibilityHistoryEntry>(entity =>
        {
            entity.ToTable("T_VisibilityHistory");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Module).HasMaxLength(20);
            entity.Property(row => row.TargetCode).HasMaxLength(40);
            entity.Property(row => row.TargetName).HasMaxLength(200);
            entity.Property(row => row.ActorName).HasMaxLength(100);
            entity.Property(row => row.ActorOfficeName).HasMaxLength(100);
            entity.Property(row => row.Operation).HasMaxLength(12);
            entity.Property(row => row.Comment).HasMaxLength(200);
            entity.HasIndex(row => new { row.Module, row.TargetId, row.Id });
            entity.HasIndex(row => new { row.ScopeOfficeId, row.RecordedAt });
        });
    }

    internal static async Task<bool> IsAvailableAsync(SalesManagementContext db, CancellationToken token = default) =>
        db.Database.IsSqlServer() && await db.Database.SqlQueryRaw<int>(TableCheck).SingleAsync(token).ConfigureAwait(false) == 1;

    internal static bool IsAvailable(SalesManagementContext db) =>
        db.Database.IsSqlServer() && db.Database.SqlQueryRaw<int>(TableCheck).Single() == 1;

    internal static void Add(SalesManagementContext db, string module, int id, string code, string name, string operation,
        MEmployee actor, string reason, string comment, DateTimeOffset timestamp, int? scopeOfficeId = null)
    {
        db.VisibilityHistory.Add(new VisibilityHistoryEntry
        {
            Module = module, TargetId = id, TargetCode = code, TargetName = name, Operation = operation,
            RecordedAt = timestamp, ActorId = actor.EmId, ActorName = actor.EmName,
            ActorOfficeName = actor.So?.SoName ?? "", ScopeOfficeId = scopeOfficeId,
            Reason = reason, Comment = comment
        });
    }
}

/// <summary>Records visibility changes made by the owning module in the same SaveChanges call.</summary>
internal sealed class VisibilityHistoryInterceptor : SaveChangesInterceptor
{
    internal static readonly VisibilityHistoryInterceptor Instance = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is SalesManagementContext db && AppSession.Employee is { } actor)
        {
            var changes = GetHiddenChanges(db);
            if (changes.Count > 0 && VisibilityHistoryStore.IsAvailable(db))
                Record(db, actor, changes, Clients(db, changes).ToDictionary(x => x.ClId, x => x.ClName),
                    Makers(db, changes).ToDictionary(x => x.MaId, x => x.MaName));
        }
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken token = default)
    {
        if (eventData.Context is SalesManagementContext db && AppSession.Employee is { } actor)
        {
            var changes = GetHiddenChanges(db);
            if (changes.Count > 0 && await VisibilityHistoryStore.IsAvailableAsync(db, token).ConfigureAwait(false))
            {
                var clients = await Clients(db, changes).ToDictionaryAsync(x => x.ClId, x => x.ClName, token).ConfigureAwait(false);
                var makers = await Makers(db, changes).ToDictionaryAsync(x => x.MaId, x => x.MaName, token).ConfigureAwait(false);
                Record(db, actor, changes, clients, makers);
            }
        }
        return result;
    }

    private sealed record Change(string Module, int Id, string Code, string? Name, int? ClientId, int? MakerId, int? OfficeId, string? Reason);

    private static IReadOnlyList<Change> GetHiddenChanges(SalesManagementContext db)
    {
        var staged = db.ChangeTracker.Entries<VisibilityHistoryEntry>().Where(x => x.State == EntityState.Added)
            .Select(x => (x.Entity.Module, x.Entity.TargetId)).ToHashSet();
        var changes = new List<Change>();
        foreach (var entry in db.ChangeTracker.Entries().Where(x => x.State == EntityState.Modified))
        {
            // Order and stock visibility already have their own durable audit sources.
            var change = entry.Entity switch
            {
                TChumon x when BecameHidden(entry, nameof(x.ChFlag)) => new Change("注文管理", x.ChId, $"CH-{x.ChId:000000}", null, x.ClId, null, x.SoId, x.ChHidden),
                TSale x when BecameHidden(entry, nameof(x.SaFlag)) => new Change("売上管理", x.SaId, $"SL-{x.SaId:0000}", null, x.ClId, null, x.SoId, x.SaHidden),
                THattyu x when BecameHidden(entry, nameof(x.HaFlag)) => new Change("発注管理", x.HaId, $"PO-{x.HaId:000000}", null, null, x.MaId, null, x.HaHidden),
                TWarehousing x when BecameHidden(entry, nameof(x.WaFlag)) => new Change("入庫管理", x.WaId, $"IN-{x.WaId:000000}", $"PO-{x.HaId:000000}", null, null, null, x.WaHidden),
                TSyukko x when BecameHidden(entry, nameof(x.SyFlag)) => new Change("出庫管理", x.SyId, $"OUT-{x.SyId:000000}", null, x.ClId, null, x.SoId, x.SyHidden),
                TArrival x when BecameHidden(entry, nameof(x.ArFlag)) => new Change("入荷管理", x.ArId, $"AR-{x.ArId:000000}", null, x.ClId, null, x.SoId, x.ArHidden),
                TShipment x when BecameHidden(entry, nameof(x.ShFlag)) => new Change("出荷管理", x.ShId, $"SH-{x.ShId:000000}", null, x.ClId, null, x.SoId, x.ShHidden),
                MClient x when BecameHidden(entry, nameof(x.ClFlag), CustomerService.HiddenFlag) => new Change("顧客管理", x.ClId, $"C-{x.ClId:0000}", x.ClName, null, null, x.SoId, x.ClHidden),
                MProduct x when BecameHidden(entry, nameof(x.PrFlag), ProductService.HiddenFlag) => new Change("商品管理", x.PrId, $"P-{x.PrId:0000}", x.PrName, null, null, null, x.PrHidden),
                MEmployee x when BecameHidden(entry, nameof(x.EmFlag)) => new Change("社員管理", x.EmId, $"E-{x.EmId:0000}", x.EmName, null, null, x.SoId, x.EmHidden),
                _ => null
            };
            if (change != null && !staged.Contains((change.Module, change.Id))) changes.Add(change);
        }
        return changes;
    }

    private static bool BecameHidden(EntityEntry entry, string property, int hiddenFlag = 2) =>
        entry.Property(property) is { OriginalValue: 0, CurrentValue: int value } && value == hiddenFlag;

    private static IQueryable<MClient> Clients(SalesManagementContext db, IReadOnlyList<Change> changes)
    {
        var ids = changes.Where(x => x.ClientId.HasValue).Select(x => x.ClientId!.Value).Distinct().ToArray();
        return db.MClients.AsNoTracking().Where(x => ids.Contains(x.ClId));
    }

    private static IQueryable<MMaker> Makers(SalesManagementContext db, IReadOnlyList<Change> changes)
    {
        var ids = changes.Where(x => x.MakerId.HasValue).Select(x => x.MakerId!.Value).Distinct().ToArray();
        return db.MMakers.AsNoTracking().Where(x => ids.Contains(x.MaId));
    }

    private static void Record(SalesManagementContext db, MEmployee actor, IReadOnlyList<Change> changes,
        IReadOnlyDictionary<int, string> clients, IReadOnlyDictionary<int, string> makers)
    {
        var at = DateTimeOffset.UtcNow;
        foreach (var change in changes)
        {
            var name = change.Name ?? (change.ClientId is int clientId ? clients.GetValueOrDefault(clientId)
                : change.MakerId is int makerId ? makers.GetValueOrDefault(makerId) : null) ?? change.Code;
            VisibilityHistoryStore.Add(db, change.Module, change.Id, change.Code, name, "非表示", actor, change.Reason ?? "", "", at, change.OfficeId);
        }
    }
}
