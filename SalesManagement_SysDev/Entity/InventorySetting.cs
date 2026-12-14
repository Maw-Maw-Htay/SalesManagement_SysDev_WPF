using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

internal sealed class InventorySetting
{
    public int ProductId { get; set; }
    public InventoryReorderMode? Mode { get; set; }
    public int? ReorderPoint { get; set; }
    public int? OrderQuantity { get; set; }
    public int? IntervalDays { get; set; }
    public int? TargetQuantity { get; set; }
    public DateTime? NextOrderDate { get; set; }
    public byte[] Version { get; set; } = [];
}

public partial class SalesManagementContext
{
    internal DbSet<InventorySetting> InventorySettings => Set<InventorySetting>();

    private static void MapInventorySettings(ModelBuilder builder)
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
    }
}
