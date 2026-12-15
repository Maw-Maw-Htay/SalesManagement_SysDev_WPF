using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

internal enum InventoryActivityKind { Adjustment = 0, Hidden = 1, Restored = 2, Receipt = 3, OrderConfirmation = 4 }

internal sealed class InventoryActivity
{
    public long Id { get; set; }
    public Guid BatchId { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public InventoryActivityKind Kind { get; set; }
    public int? Before { get; set; }
    public int? After { get; set; }
    public string Reason { get; set; } = "";
    public int ActorId { get; set; }
    public int ActorOfficeId { get; set; }
    public int? TransactionOfficeId { get; set; }
    public string ActorName { get; set; } = "";
    public int? ApproverId { get; set; }
    public int? OrderId { get; set; }
    public int? ReceiptId { get; set; }
}

public partial class SalesManagementContext
{
    internal DbSet<InventoryActivity> InventoryActivities => Set<InventoryActivity>();
}
