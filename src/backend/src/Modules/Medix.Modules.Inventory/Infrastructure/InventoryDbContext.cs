using Medix.Infrastructure.Persistence;
using Medix.Modules.Inventory.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Medix.Modules.Inventory.Infrastructure;

public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string SchemaName = "inventory";

    public override string Schema => SchemaName;

    public DbSet<Batch> Batches => Set<Batch>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<StockBalance> StockBalances => Set<StockBalance>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<StockBalance>().HasQueryFilter(b => b.TenantId == CurrentTenantId);
    }
}

internal sealed class BatchConfiguration : IEntityTypeConfiguration<Batch>
{
    public void Configure(EntityTypeBuilder<Batch> builder)
    {
        builder.ToTable("batches", t => t.HasCheckConstraint(
            "ck_batches_source",
            $"source IN ({string.Join(", ", BatchSources.All.Select(s => $"'{s}'"))})"));

        builder.Property(b => b.BatchNo).HasMaxLength(64);
        builder.Property(b => b.SellPrice).HasPrecision(18, 2);
        builder.Property(b => b.UnitCostBase).HasPrecision(18, 4);
        builder.Property(b => b.Source).HasMaxLength(16);

        builder.HasIndex(b => new { b.BranchId, b.ProductId, b.BatchNo, b.ExpiryDate, b.SellPrice })
            .IsUnique()
            .HasFilter("is_deleted = 0");
    }
}

internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.ToTable("stock_movements", t => t.HasCheckConstraint(
            "ck_stock_movements_type",
            $"movement_type IN ({string.Join(", ", StockMovementTypes.All.Select(s => $"'{s}'"))})"));

        builder.Property(m => m.MovementType).HasMaxLength(24);
        builder.Property(m => m.DocType).HasMaxLength(32);
        builder.Property(m => m.UnitCostBase).HasPrecision(18, 4);
        builder.Property(m => m.Note).HasMaxLength(300);

        builder.HasIndex(m => new { m.BranchId, m.BatchId });
        builder.HasIndex(m => new { m.BranchId, m.ProductId, m.OccurredAt });
        builder.HasIndex(m => new { m.DocType, m.DocId });

        builder.HasOne<Batch>()
            .WithMany()
            .HasForeignKey(m => m.BatchId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> builder)
    {
        builder.ToTable("stock_balances");
        builder.HasKey(b => new { b.BranchId, b.BatchId });
        builder.HasIndex(b => new { b.BranchId, b.ProductId });
        builder.HasIndex(b => b.TenantId);

        builder.HasOne<Batch>()
            .WithMany()
            .HasForeignKey(b => b.BatchId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
