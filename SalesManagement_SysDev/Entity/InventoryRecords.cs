using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

internal sealed class InventorySetting
{
    public int ProductId { get; set; }
    public int VisibilityFlag { get; set; }
    public InventoryReorderMode? Mode { get; set; }
    public int? ReorderPoint { get; set; }
    public int? OrderQuantity { get; set; }
    public int? IntervalDays { get; set; }
    public int? TargetQuantity { get; set; }
    public DateTime? NextOrderDate { get; set; }
    public byte[] Version { get; set; } = [];
}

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
    public string ActorName { get; set; } = "";
    public int? ApproverId { get; set; }
}

public partial class SalesManagementContext
{
    internal DbSet<InventorySetting> InventorySettings => Set<InventorySetting>();
    internal DbSet<InventoryActivity> InventoryActivities => Set<InventoryActivity>();

    private static void MapInventoryRecords(ModelBuilder builder)
    {
        builder.Entity<InventorySetting>(entity =>
        {
            entity.ToTable("T_InventorySetting", "dbo");
            entity.HasKey(row => row.ProductId);
            entity.Property(row => row.ProductId).ValueGeneratedNever();
            entity.Property(row => row.Version).IsRowVersion();
            entity.Property(row => row.NextOrderDate).HasColumnType("date");
            entity.HasOne<MProduct>().WithOne().HasForeignKey<InventorySetting>(row => row.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<InventoryActivity>(entity =>
        {
            entity.ToTable("T_InventoryActivity", "dbo", table => table.HasCheckConstraint("CK_InventoryActivityMovement",
                "Kind NOT IN (3, 4) OR ([Before] IS NOT NULL AND [After] IS NOT NULL AND [Before] >= 0 AND [After] >= 0 AND [Before] <> [After])"));
            entity.HasKey(row => row.Id);
            entity.Property(row => row.ProductName).HasMaxLength(100);
            entity.Property(row => row.ActorName).HasMaxLength(100);
            entity.Property(row => row.Reason).HasMaxLength(240);
            entity.HasIndex(row => new { row.BatchId, row.ProductId }).IsUnique();
            entity.HasIndex(row => new { row.ProductId, row.Kind, row.OccurredAt });
            entity.HasOne<MProduct>().WithMany().HasForeignKey(row => row.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
