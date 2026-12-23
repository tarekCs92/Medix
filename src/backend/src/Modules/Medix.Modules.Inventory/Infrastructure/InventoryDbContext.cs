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
    public DbSet<StockCount> StockCounts => Set<StockCount>();
    public DbSet<StockCountLine> StockCountLines => Set<StockCountLine>();
    public DbSet<StockAdjustment> Adjustments => Set<StockAdjustment>();
    public DbSet<StockAdjustmentLine> AdjustmentLines => Set<StockAdjustmentLine>();
    public DbSet<ProductLocation> ProductLocations => Set<ProductLocation>();
    public DbSet<PriceChange> PriceChanges => Set<PriceChange>();
    public DbSet<PriceChangeLine> PriceChangeLines => Set<PriceChangeLine>();
    public DbSet<ShortageNote> ShortageNotes => Set<ShortageNote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<StockBalance>().HasQueryFilter(b => b.TenantId == CurrentTenantId);
    }
}

internal sealed class ProductLocationConfiguration : IEntityTypeConfiguration<ProductLocation>
{
    public void Configure(EntityTypeBuilder<ProductLocation> builder)
    {
        builder.ToTable("product_locations");
        builder.Property(l => l.Shelf).HasMaxLength(ProductLocation.MaxShelfLength);
        builder.HasIndex(l => new { l.BranchId, l.ProductId }).IsUnique().HasFilter("is_deleted = 0");
        builder.HasIndex(l => new { l.BranchId, l.Shelf });
    }
}

internal sealed class PriceChangeConfiguration : IEntityTypeConfiguration<PriceChange>
{
    public void Configure(EntityTypeBuilder<PriceChange> builder)
    {
        builder.ToTable("price_changes");
        builder.Property(c => c.Number).HasMaxLength(64);
        builder.Property(c => c.Reason).HasMaxLength(300);
        builder.HasIndex(c => new { c.TenantId, c.Number }).IsUnique().HasFilter("is_deleted = 0");
        builder.HasIndex(c => new { c.BranchId, c.ChangedAt });
        builder.HasMany(c => c.Lines).WithOne().HasForeignKey(l => l.PriceChangeId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PriceChangeLineConfiguration : IEntityTypeConfiguration<PriceChangeLine>
{
    public void Configure(EntityTypeBuilder<PriceChangeLine> builder)
    {
        builder.ToTable("price_change_lines");
        builder.HasIndex(l => l.PriceChangeId);
        builder.HasIndex(l => l.BatchId);
        builder.HasOne<Batch>().WithMany().HasForeignKey(l => l.BatchId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class ShortageNoteConfiguration : IEntityTypeConfiguration<ShortageNote>
{
    public void Configure(EntityTypeBuilder<ShortageNote> builder)
    {
        builder.ToTable("shortage_notes", t => t.HasCheckConstraint(
            "ck_shortage_notes_status",
            $"status IN ({string.Join(", ", ShortageNoteStatus.All.Select(s => $"'{s}'"))})"));

        builder.Property(n => n.ItemName).HasMaxLength(200);
        builder.Property(n => n.CustomerName).HasMaxLength(120);
        builder.Property(n => n.CustomerPhone).HasMaxLength(32);
        builder.Property(n => n.Notes).HasMaxLength(300);
        builder.Property(n => n.Status).HasMaxLength(16);

        builder.HasIndex(n => new { n.BranchId, n.Status, n.LastRequestedAt });
        builder.HasIndex(n => n.ProductId);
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

        // Not unique: a price change can give two lots of one delivery the same price. Receiving merges under the stock lock.
        builder.HasIndex(b => new { b.BranchId, b.ProductId, b.BatchNo, b.ExpiryDate, b.SellPrice });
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

internal sealed class StockCountConfiguration : IEntityTypeConfiguration<StockCount>
{
    public void Configure(EntityTypeBuilder<StockCount> builder)
    {
        builder.ToTable("stock_counts", t =>
        {
            t.HasCheckConstraint(
                "ck_stock_counts_scope",
                $"scope IN ({string.Join(", ", StockCountScope.All.Select(s => $"'{s}'"))})");
            t.HasCheckConstraint(
                "ck_stock_counts_status",
                $"status IN ({string.Join(", ", StockDocumentStatus.All.Select(s => $"'{s}'"))})");
        });

        builder.Property(c => c.Number).HasMaxLength(64);
        builder.Property(c => c.Scope).HasMaxLength(16);
        builder.Property(c => c.Shelf).HasMaxLength(ProductLocation.MaxShelfLength);
        builder.Property(c => c.Status).HasMaxLength(16);
        builder.Property(c => c.Notes).HasMaxLength(500);

        builder.HasIndex(c => new { c.TenantId, c.Number })
            .IsUnique()
            .HasFilter("is_deleted = 0");
        builder.HasIndex(c => new { c.BranchId, c.Status });

        builder.HasMany(c => c.Lines)
            .WithOne()
            .HasForeignKey(l => l.CountId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StockCountLineConfiguration : IEntityTypeConfiguration<StockCountLine>
{
    public void Configure(EntityTypeBuilder<StockCountLine> builder)
    {
        builder.ToTable("stock_count_lines");
        builder.HasIndex(l => l.CountId);

        builder.HasOne<Batch>()
            .WithMany()
            .HasForeignKey(l => l.BatchId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
{
    public void Configure(EntityTypeBuilder<StockAdjustment> builder)
    {
        builder.ToTable("adjustments", t =>
        {
            t.HasCheckConstraint(
                "ck_adjustments_reason",
                $"reason IN ({string.Join(", ", StockAdjustmentReason.All.Select(s => $"'{s}'"))})");
            t.HasCheckConstraint(
                "ck_adjustments_status",
                $"status IN ({string.Join(", ", StockDocumentStatus.All.Select(s => $"'{s}'"))})");
        });

        builder.Property(a => a.Number).HasMaxLength(64);
        builder.Property(a => a.Reason).HasMaxLength(16);
        builder.Property(a => a.Status).HasMaxLength(16);
        builder.Property(a => a.Notes).HasMaxLength(500);

        builder.HasIndex(a => new { a.TenantId, a.Number })
            .IsUnique()
            .HasFilter("is_deleted = 0");
        builder.HasIndex(a => new { a.BranchId, a.Status });

        builder.HasMany(a => a.Lines)
            .WithOne()
            .HasForeignKey(l => l.AdjustmentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StockAdjustmentLineConfiguration : IEntityTypeConfiguration<StockAdjustmentLine>
{
    public void Configure(EntityTypeBuilder<StockAdjustmentLine> builder)
    {
        builder.ToTable("adjustment_lines");
        builder.Property(l => l.UnitCostBase).HasPrecision(18, 4);
        builder.HasIndex(l => l.AdjustmentId);

        builder.HasOne<Batch>()
            .WithMany()
            .HasForeignKey(l => l.BatchId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
