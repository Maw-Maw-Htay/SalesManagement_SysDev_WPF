using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public sealed record HomeSalesPoint(DateTime Date, decimal Amount);
public sealed record HomeDashboardData(decimal Sales, decimal PreviousSales, int? Pending, int? Overdue,
    int? Scheduled, int? Completed, int? Due, int? LowStock, int? EmptyStock,
    IReadOnlyList<HomeSalesPoint> SalesPoints);

/// <summary>Read-only home projections. No transactions or inventory balances are changed.</summary>
public static class HomeDashboardService
{
    public static async Task<HomeDashboardData> LoadAsync(CancellationToken cancellationToken)
    {
        var session = AppSession.Employee ?? throw new UnauthorizedAccessException();
        if (session.EmFlag != 0) throw new UnauthorizedAccessException();
        using var db = new SalesManagementContext();
        var actor = await db.MEmployees.AsNoTracking()
            .Where(e => e.EmId == session.EmId && e.EmFlag == 0 && e.Po.PoFlag == 0 && e.So.SoFlag == 0)
            .Select(e => new { e.SoId, e.Po.PoName }).SingleOrDefaultAsync(cancellationToken);
        if (actor == null || actor.SoId != session.SoId || actor.PoName != AppSession.Role
            || actor.PoName is not ("管理者" or "営業" or "物流"))
            throw new UnauthorizedAccessException("ログイン状態と権限を確認してください。");
        var admin = actor.PoName == "管理者";
        var salesAllowed = admin || actor.PoName == "営業";
        var today = DateTime.Today;
        var tomorrow = today.AddDays(1);
        var previous = today.AddDays(-1);
        while (previous.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) previous = previous.AddDays(-1);
        var start = new DateTime(today.Year, today.Month, 1);
        if (today.AddDays(-6) < start) start = today.AddDays(-6);
        if (previous < start) start = previous;
        IReadOnlyList<HomeSalesPoint> points = [];
        int? pending = null, overdue = null, scheduled = null, completed = null, due = null, low = null, empty = null;
        if (salesAllowed)
        {
            points = await db.TSales.AsNoTracking()
                .Where(s => s.SaFlag == 0 && (admin || s.SoId == actor.SoId) && s.SaDate >= start && s.SaDate < tomorrow)
                .SelectMany(s => s.TSaleDetails.Select(d => new { Date = s.SaDate.Date, Amount = d.SaPrTotalPrice }))
                .GroupBy(s => s.Date).Select(g => new HomeSalesPoint(g.Key, g.Sum(s => s.Amount)))
                .ToListAsync(cancellationToken);
            var orders = db.TOrders.AsNoTracking().Where(o => o.OrFlag == 0 && (admin || o.SoId == actor.SoId));
            pending = await orders.CountAsync(o => (o.OrStateFlag ?? 0) == 0, cancellationToken);
            // Completion is determined from visible confirmed shipments, not order approval.
            overdue = await orders.CountAsync(o => o.OrDeliveryDate < today
                && !o.TShipments.Any(s => s.ShFlag == 0 && s.ShStateFlag == 1 && (admin || s.SoId == actor.SoId)), cancellationToken);
            var planned = orders.Where(o => o.OrDeliveryDate >= today && o.OrDeliveryDate < tomorrow);
            scheduled = await planned.CountAsync(cancellationToken);
            completed = await planned.CountAsync(o => o.TShipments.Any(s => s.ShFlag == 0 && s.ShStateFlag == 1
                && (admin || s.SoId == actor.SoId)), cancellationToken);
            due = scheduled - completed;
        }
        if (admin || actor.PoName == "物流")
        {
            var stock = await InventoryService.ReadHomeSummaryAsync(db, cancellationToken);
            empty = stock.Empty;
            low = stock.Low;
        }
        return new(points.Where(p => p.Date == today).Sum(p => p.Amount),
            points.Where(p => p.Date == previous).Sum(p => p.Amount), pending, overdue, scheduled, completed, due, low, empty, points);
    }
}

internal sealed record HomeInventorySummary(int Low, int Empty);

public static partial class InventoryService
{
    // Reuse trusted balance rules inside the owning inventory service; aggregate in SQL.
    internal static async Task<HomeInventorySummary> ReadHomeSummaryAsync(SalesManagementContext db, CancellationToken token)
    {
        EnsureCanView();
        return await QueryBalances(db).GroupBy(_ => 1).Select(g => new HomeInventorySummary(
            g.Count(x => x.Quantity >= 0 && x.Quantity < x.Threshold),
            g.Count(x => x.Condition == InventoryCondition.Empty))).SingleOrDefaultAsync(token) ?? new(0, 0);
    }
}
