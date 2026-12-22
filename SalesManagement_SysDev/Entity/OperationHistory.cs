using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

internal sealed class OperationHistory
{
    public long Id { get; set; }
    public Guid CommandId { get; set; }
    public bool IsCommandRoot { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string ModuleCode { get; set; } = "";
    public string TargetType { get; set; } = "";
    public string TargetKey { get; set; } = "";
    public string TargetNumber { get; set; } = "";
    public string? TargetName { get; set; }
    public string OperationCode { get; set; } = "";
    public int ActorEmployeeId { get; set; }
    public string ActorName { get; set; } = "";
    public int ActorOfficeId { get; set; }
    public string ActorOfficeName { get; set; } = "";
    public int? ScopeOfficeId { get; set; }
    public int? ApproverEmployeeId { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? Reason { get; set; }
    public short PayloadVersion { get; set; } = 1;
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
    public string? LegacySource { get; set; }
    public long? LegacyEventId { get; set; }
}

public partial class SalesManagementContext
{
    internal DbSet<OperationHistory> OperationHistories => Set<OperationHistory>();

    private static void MapOperationHistory(ModelBuilder builder) =>
        builder.Entity<OperationHistory>(entity =>
        {
            entity.ToTable("T_OperationHistory", "dbo", table => table.ExcludeFromMigrations());
            entity.HasKey(row => row.Id);
            entity.Property(row => row.RecordedAt).HasDefaultValueSql("TODATETIMEOFFSET(SYSUTCDATETIME(), 0)");
            entity.Property(row => row.ModuleCode).HasMaxLength(24).IsUnicode(false);
            entity.Property(row => row.TargetType).HasMaxLength(24).IsUnicode(false);
            entity.Property(row => row.TargetKey).HasMaxLength(64).IsUnicode(false);
            entity.Property(row => row.OperationCode).HasMaxLength(32).IsUnicode(false);
            entity.Property(row => row.LegacySource).HasMaxLength(24).IsUnicode(false);
            entity.Property(row => row.TargetNumber).HasMaxLength(64);
            entity.Property(row => row.TargetName).HasMaxLength(200);
            entity.Property(row => row.ActorName).HasMaxLength(100);
            entity.Property(row => row.ActorOfficeName).HasMaxLength(100);
        });
}
