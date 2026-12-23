using Medix.Infrastructure.Persistence;
using Medix.Modules.Purchasing.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Medix.Modules.Purchasing.Infrastructure;

public sealed class PurchasingDbContext(DbContextOptions<PurchasingDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string SchemaName = "purchasing";

    public override string Schema => SchemaName;

    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<PurchaseInvoice> PurchaseInvoices => Set<PurchaseInvoice>();
    public DbSet<PurchaseInvoiceLine> PurchaseInvoiceLines => Set<PurchaseInvoiceLine>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<SupplierImportProfile> SupplierImportProfiles => Set<SupplierImportProfile>();
    public DbSet<SupplierItemMatch> SupplierItemMatches => Set<SupplierItemMatch>();
    public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();
    public DbSet<SupplierLedgerEntry> SupplierLedger => Set<SupplierLedgerEntry>();
    public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();
    public DbSet<PurchaseReturnLine> PurchaseReturnLines => Set<PurchaseReturnLine>();
}

internal sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> builder)
    {
        builder.ToTable("suppliers");
        builder.Property(s => s.Name).HasMaxLength(200);
        builder.Property(s => s.Phone).HasMaxLength(32);
        builder.Property(s => s.Address).HasMaxLength(300);
        builder.Property(s => s.ContactPerson).HasMaxLength(150);
        builder.Property(s => s.TaxRegNo).HasMaxLength(50);
        builder.Property(s => s.Notes).HasMaxLength(500);
        builder.HasIndex(s => new { s.TenantId, s.Name });
    }
}

internal sealed class PurchaseInvoiceConfiguration : IEntityTypeConfiguration<PurchaseInvoice>
{
    public void Configure(EntityTypeBuilder<PurchaseInvoice> builder)
    {
        builder.ToTable("purchase_invoices", t =>
        {
            t.HasCheckConstraint(
                "ck_purchase_invoices_status",
                $"status IN ({string.Join(", ", PurchaseInvoiceStatus.All.Select(s => $"'{s}'"))})");
            t.HasCheckConstraint(
                "ck_purchase_invoices_payment_type",
                $"payment_type IN ({string.Join(", ", PurchasePaymentType.All.Select(s => $"'{s}'"))})");
        });

        builder.Property(i => i.Number).HasMaxLength(64);
        builder.Property(i => i.SupplierInvoiceNo).HasMaxLength(64);
        builder.Property(i => i.Status).HasMaxLength(16);
        builder.Property(i => i.PaymentType).HasMaxLength(16);
        builder.Property(i => i.Subtotal).HasPrecision(18, 2);
        builder.Property(i => i.LinesDiscount).HasPrecision(18, 2);
        builder.Property(i => i.InvoiceDiscount).HasPrecision(18, 2);
        builder.Property(i => i.TaxTotal).HasPrecision(18, 2);
        builder.Property(i => i.Total).HasPrecision(18, 2);
        builder.Property(i => i.PaidAmount).HasPrecision(18, 2);
        builder.Property(i => i.Notes).HasMaxLength(500);

        builder.HasIndex(i => new { i.TenantId, i.Number })
            .IsUnique()
            .HasFilter("is_deleted = 0");
        builder.HasIndex(i => new { i.BranchId, i.InvoiceDate });
        builder.HasIndex(i => new { i.SupplierId, i.SupplierInvoiceNo });
        builder.HasIndex(i => i.PurchaseOrderId);

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(i => i.SupplierId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasMany(i => i.Lines)
            .WithOne()
            .HasForeignKey(l => l.PurchaseInvoiceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PurchaseInvoiceLineConfiguration : IEntityTypeConfiguration<PurchaseInvoiceLine>
{
    public void Configure(EntityTypeBuilder<PurchaseInvoiceLine> builder)
    {
        builder.ToTable("purchase_invoice_lines");

        builder.Property(l => l.Qty).HasPrecision(18, 3);
        builder.Property(l => l.BonusQty).HasPrecision(18, 3);
        builder.Property(l => l.UnitCost).HasPrecision(18, 4);
        builder.Property(l => l.DiscountPct).HasPrecision(5, 2);
        builder.Property(l => l.DiscountAmount).HasPrecision(18, 2);
        builder.Property(l => l.TaxRate).HasPrecision(5, 2);
        builder.Property(l => l.LineTotal).HasPrecision(18, 2);
        builder.Property(l => l.BatchNo).HasMaxLength(64);
        builder.Property(l => l.SellPrice).HasPrecision(18, 2);

        builder.HasIndex(l => l.PurchaseInvoiceId);
        builder.HasIndex(l => l.ProductId);
        builder.HasIndex(l => l.BatchId);
    }
}

internal sealed class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> builder)
    {
        builder.ToTable("purchase_orders", t => t.HasCheckConstraint(
            "ck_purchase_orders_status",
            $"status IN ({string.Join(", ", PurchaseOrderStatus.All.Select(s => $"'{s}'"))})"));

        builder.Property(o => o.Number).HasMaxLength(64);
        builder.Property(o => o.Status).HasMaxLength(16);
        builder.Property(o => o.Notes).HasMaxLength(500);

        builder.HasIndex(o => new { o.TenantId, o.Number }).IsUnique().HasFilter("is_deleted = 0");
        builder.HasIndex(o => new { o.BranchId, o.Status });
        builder.HasIndex(o => o.SupplierId);

        builder.HasOne<Supplier>().WithMany().HasForeignKey(o => o.SupplierId).OnDelete(DeleteBehavior.NoAction);
        builder.HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PurchaseOrderLineConfiguration : IEntityTypeConfiguration<PurchaseOrderLine>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderLine> builder)
    {
        builder.ToTable("purchase_order_lines");
        builder.Property(l => l.Qty).HasPrecision(18, 3);
        builder.Property(l => l.UnitCost).HasPrecision(18, 4);
        builder.HasIndex(l => l.PurchaseOrderId);
        builder.HasIndex(l => l.ProductId);
    }
}

internal sealed class SupplierImportProfileConfiguration : IEntityTypeConfiguration<SupplierImportProfile>
{
    public void Configure(EntityTypeBuilder<SupplierImportProfile> builder)
    {
        builder.ToTable("supplier_import_profiles");
        builder.Property(p => p.Mapping).HasColumnType("nvarchar(max)");
        builder.HasIndex(p => p.SupplierId).IsUnique().HasFilter("is_deleted = 0");
    }
}

internal sealed class SupplierItemMatchConfiguration : IEntityTypeConfiguration<SupplierItemMatch>
{
    public void Configure(EntityTypeBuilder<SupplierItemMatch> builder)
    {
        builder.ToTable("supplier_item_matches");
        builder.Property(m => m.ItemKey).HasMaxLength(SupplierItemMatch.MaxKeyLength);
        builder.HasIndex(m => new { m.SupplierId, m.ItemKey }).IsUnique().HasFilter("is_deleted = 0");
    }
}

internal sealed class SupplierPaymentConfiguration : IEntityTypeConfiguration<SupplierPayment>
{
    public void Configure(EntityTypeBuilder<SupplierPayment> builder)
    {
        builder.ToTable("supplier_payments", t => t.HasCheckConstraint(
            "ck_supplier_payments_method",
            $"method IN ({string.Join(", ", SupplierPaymentMethod.All.Select(s => $"'{s}'"))})"));

        builder.Property(p => p.Number).HasMaxLength(64);
        builder.Property(p => p.Amount).HasPrecision(18, 2);
        builder.Property(p => p.Method).HasMaxLength(16);
        builder.Property(p => p.Reference).HasMaxLength(100);
        builder.Property(p => p.Notes).HasMaxLength(500);

        builder.HasIndex(p => new { p.TenantId, p.Number })
            .IsUnique()
            .HasFilter("is_deleted = 0");
        builder.HasIndex(p => p.SupplierId);

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(p => p.SupplierId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class SupplierLedgerEntryConfiguration : IEntityTypeConfiguration<SupplierLedgerEntry>
{
    public void Configure(EntityTypeBuilder<SupplierLedgerEntry> builder)
    {
        builder.ToTable("supplier_ledger", t => t.HasCheckConstraint(
            "ck_supplier_ledger_entry_type",
            $"entry_type IN ({string.Join(", ", SupplierLedgerEntryType.All.Select(s => $"'{s}'"))})"));

        builder.Property(e => e.EntryType).HasMaxLength(24);
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.DocType).HasMaxLength(32);
        builder.Property(e => e.Note).HasMaxLength(300);

        builder.HasIndex(e => new { e.SupplierId, e.OccurredAt });
        builder.HasIndex(e => new { e.DocType, e.DocId });

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(e => e.SupplierId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class PurchaseReturnConfiguration : IEntityTypeConfiguration<PurchaseReturn>
{
    public void Configure(EntityTypeBuilder<PurchaseReturn> builder)
    {
        builder.ToTable("purchase_returns", t =>
        {
            t.HasCheckConstraint(
                "ck_purchase_returns_status",
                $"status IN ({string.Join(", ", PurchaseReturnStatus.All.Select(s => $"'{s}'"))})");
            t.HasCheckConstraint(
                "ck_purchase_returns_settlement",
                $"settlement IN ({string.Join(", ", PurchaseReturnSettlement.All.Select(s => $"'{s}'"))})");
        });

        builder.Property(r => r.Number).HasMaxLength(64);
        builder.Property(r => r.Status).HasMaxLength(16);
        builder.Property(r => r.Settlement).HasMaxLength(16);
        builder.Property(r => r.Total).HasPrecision(18, 2);
        builder.Property(r => r.Notes).HasMaxLength(500);

        builder.HasIndex(r => new { r.TenantId, r.Number })
            .IsUnique()
            .HasFilter("is_deleted = 0");
        builder.HasIndex(r => new { r.BranchId, r.ReturnDate });
        builder.HasIndex(r => r.SupplierId);

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(r => r.SupplierId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasMany(r => r.Lines)
            .WithOne()
            .HasForeignKey(l => l.PurchaseReturnId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PurchaseReturnLineConfiguration : IEntityTypeConfiguration<PurchaseReturnLine>
{
    public void Configure(EntityTypeBuilder<PurchaseReturnLine> builder)
    {
        builder.ToTable("purchase_return_lines");

        builder.Property(l => l.Qty).HasPrecision(18, 3);
        builder.Property(l => l.UnitCost).HasPrecision(18, 4);
        builder.Property(l => l.LineTotal).HasPrecision(18, 2);
        builder.Property(l => l.Reason).HasMaxLength(200);

        builder.HasIndex(l => l.PurchaseReturnId);
        builder.HasIndex(l => l.ProductId);
    }
}
