using Medix.Infrastructure.Persistence;
using Medix.Modules.Treasury.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Medix.Modules.Treasury.Infrastructure;

public sealed class TreasuryDbContext(DbContextOptions<TreasuryDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string SchemaName = "treasury";

    public override string Schema => SchemaName;

    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<CashMovement> CashMovements => Set<CashMovement>();
}

internal sealed class ShiftConfiguration : IEntityTypeConfiguration<Shift>
{
    public void Configure(EntityTypeBuilder<Shift> builder)
    {
        builder.ToTable("shifts", t => t.HasCheckConstraint(
            "ck_shifts_status",
            $"status IN ({string.Join(", ", ShiftStatuses.All.Select(s => $"'{s}'"))})"));

        builder.Property(s => s.Number).HasMaxLength(64);
        builder.Property(s => s.TerminalName).HasMaxLength(100);
        builder.Property(s => s.OpeningCash).HasPrecision(18, 2);
        builder.Property(s => s.ExpectedCash).HasPrecision(18, 2);
        builder.Property(s => s.CountedCash).HasPrecision(18, 2);
        builder.Property(s => s.Difference).HasPrecision(18, 2);
        builder.Property(s => s.Status).HasMaxLength(16);
        builder.Property(s => s.Notes).HasMaxLength(500);

        builder.HasIndex(s => new { s.TenantId, s.Number })
            .IsUnique()
            .HasFilter("is_deleted = 0");

        builder.HasIndex(s => new { s.TenantId, s.BranchId, s.UserId })
            .IsUnique()
            .HasFilter("[status] = N'open' AND [is_deleted] = 0");

        builder.HasIndex(s => new { s.BranchId, s.OpenedAt });
    }
}

internal sealed class CashMovementConfiguration : IEntityTypeConfiguration<CashMovement>
{
    public void Configure(EntityTypeBuilder<CashMovement> builder)
    {
        builder.ToTable("cash_movements", t =>
        {
            t.HasCheckConstraint(
                "ck_cash_movements_type",
                $"type IN ({string.Join(", ", CashMovementTypes.All.Select(s => $"'{s}'"))})");
            t.HasCheckConstraint(
                "ck_cash_movements_method",
                $"method IN ({string.Join(", ", PaymentMethods.CashMovementMethods.Select(s => $"'{s}'"))})");
        });

        builder.Property(m => m.Type).HasMaxLength(24);
        builder.Property(m => m.Method).HasMaxLength(16);
        builder.Property(m => m.Amount).HasPrecision(18, 2);
        builder.Property(m => m.DocType).HasMaxLength(32);
        builder.Property(m => m.Note).HasMaxLength(300);

        builder.HasIndex(m => m.ShiftId);
        builder.HasIndex(m => new { m.DocType, m.DocId });
        builder.HasIndex(m => new { m.BranchId, m.OccurredAt });

        builder.HasOne<Shift>()
            .WithMany()
            .HasForeignKey(m => m.ShiftId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
