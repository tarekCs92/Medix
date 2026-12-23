using Medix.Infrastructure.Persistence;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Treasury.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Medix.Modules.Sales.Infrastructure;

public sealed class SalesDbContext(DbContextOptions<SalesDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string SchemaName = "sales";

    public override string Schema => SchemaName;

    public DbSet<SalesInvoice> SalesInvoices => Set<SalesInvoice>();
    public DbSet<SalesInvoiceLine> SalesInvoiceLines => Set<SalesInvoiceLine>();
    public DbSet<SalePayment> Payments => Set<SalePayment>();
    public DbSet<SalesReturn> SalesReturns => Set<SalesReturn>();
    public DbSet<SalesReturnLine> SalesReturnLines => Set<SalesReturnLine>();
    public DbSet<HeldCart> HeldCarts => Set<HeldCart>();
    public DbSet<DeliveryOrder> DeliveryOrders => Set<DeliveryOrder>();
}

internal sealed class SalesInvoiceConfiguration : IEntityTypeConfiguration<SalesInvoice>
{
    public void Configure(EntityTypeBuilder<SalesInvoice> builder)
    {
        builder.ToTable("sales_invoices", t => t.HasCheckConstraint(
            "ck_sales_invoices_source",
            $"source IN ({string.Join(", ", SaleSources.All.Select(s => $"'{s}'"))})"));

        builder.Property(i => i.Number).HasMaxLength(64);
        builder.Property(i => i.Source).HasMaxLength(24);
        builder.Property(i => i.Subtotal).HasPrecision(18, 2);
        builder.Property(i => i.DiscountTotal).HasPrecision(18, 2);
        builder.Property(i => i.TaxTotal).HasPrecision(18, 2);
        builder.Property(i => i.Rounding).HasPrecision(18, 2);
        builder.Property(i => i.Total).HasPrecision(18, 2);
        builder.Property(i => i.PaidTotal).HasPrecision(18, 2);
        builder.Property(i => i.ChangeDue).HasPrecision(18, 2);
        builder.Property(i => i.Notes).HasMaxLength(500);
        builder.Property(i => i.EReceiptUuid).HasMaxLength(100);
        builder.Property(i => i.LoyaltyDiscount).HasPrecision(18, 2);

        builder.HasIndex(i => new { i.TenantId, i.Number })
            .IsUnique()
            .HasFilter("is_deleted = 0");
        builder.HasIndex(i => new { i.BranchId, i.IssuedAt });
        builder.HasIndex(i => i.ShiftId);
        builder.HasIndex(i => i.CustomerId);
        builder.HasIndex(i => new { i.TenantId, i.ClientRequestId })
            .IsUnique()
            .HasFilter("client_request_id IS NOT NULL");

        builder.HasMany(i => i.Lines)
            .WithOne()
            .HasForeignKey(l => l.InvoiceId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(i => i.Payments)
            .WithOne()
            .HasForeignKey(p => p.InvoiceId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class SalesInvoiceLineConfiguration : IEntityTypeConfiguration<SalesInvoiceLine>
{
    public void Configure(EntityTypeBuilder<SalesInvoiceLine> builder)
    {
        builder.ToTable("sales_invoice_lines");

        builder.Property(l => l.Qty).HasPrecision(18, 3);
        builder.Property(l => l.UnitPrice).HasPrecision(18, 2);
        builder.Property(l => l.DiscountAmount).HasPrecision(18, 2);
        builder.Property(l => l.TaxRate).HasPrecision(9, 4);
        builder.Property(l => l.TaxAmount).HasPrecision(18, 2);
        builder.Property(l => l.LineTotal).HasPrecision(18, 2);
        builder.Property(l => l.UnitCostBase).HasPrecision(18, 4);

        builder.HasIndex(l => l.InvoiceId);
        builder.HasIndex(l => l.ProductId);
    }
}

internal sealed class SalePaymentConfiguration : IEntityTypeConfiguration<SalePayment>
{
    public void Configure(EntityTypeBuilder<SalePayment> builder)
    {
        builder.ToTable("payments", t => t.HasCheckConstraint(
            "ck_sales_payments_method",
            $"method IN ({string.Join(", ", PaymentMethods.AllSaleMethods.Select(s => $"'{s}'"))})"));

        builder.Property(p => p.Method).HasMaxLength(16);
        builder.Property(p => p.Amount).HasPrecision(18, 2);
        builder.Property(p => p.Reference).HasMaxLength(100);

        builder.HasIndex(p => p.InvoiceId);
        builder.HasIndex(p => p.ReturnId);
        builder.HasIndex(p => p.ShiftId);

        builder.HasOne<SalesReturn>()
            .WithMany()
            .HasForeignKey(p => p.ReturnId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class SalesReturnConfiguration : IEntityTypeConfiguration<SalesReturn>
{
    public void Configure(EntityTypeBuilder<SalesReturn> builder)
    {
        builder.ToTable("sales_returns", t => t.HasCheckConstraint(
            "ck_sales_returns_refund_method",
            $"refund_method IN ({string.Join(", ", SalesRefundMethods.All.Select(s => $"'{s}'"))})"));

        builder.Property(r => r.Number).HasMaxLength(64);
        builder.Property(r => r.Total).HasPrecision(18, 2);
        builder.Property(r => r.RefundMethod).HasMaxLength(16);
        builder.Property(r => r.Reason).HasMaxLength(500);

        builder.HasIndex(r => new { r.TenantId, r.Number })
            .IsUnique()
            .HasFilter("is_deleted = 0");
        builder.HasIndex(r => new { r.BranchId, r.IssuedAt });
        builder.HasIndex(r => r.OriginalInvoiceId);
        builder.HasIndex(r => r.ShiftId);
        builder.HasIndex(r => new { r.TenantId, r.ClientRequestId })
            .IsUnique()
            .HasFilter("client_request_id IS NOT NULL");

        builder.HasMany(r => r.Lines)
            .WithOne()
            .HasForeignKey(l => l.ReturnId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SalesReturnLineConfiguration : IEntityTypeConfiguration<SalesReturnLine>
{
    public void Configure(EntityTypeBuilder<SalesReturnLine> builder)
    {
        builder.ToTable("sales_return_lines");

        builder.Property(l => l.Qty).HasPrecision(18, 3);
        builder.Property(l => l.UnitPrice).HasPrecision(18, 2);
        builder.Property(l => l.LineTotal).HasPrecision(18, 2);
        builder.Property(l => l.UnitCostBase).HasPrecision(18, 4);

        builder.HasIndex(l => l.ReturnId);
        builder.HasIndex(l => l.OriginalLineId);
        builder.HasIndex(l => l.ProductId);
    }
}

internal sealed class DeliveryOrderConfiguration : IEntityTypeConfiguration<DeliveryOrder>
{
    public void Configure(EntityTypeBuilder<DeliveryOrder> builder)
    {
        builder.ToTable("delivery_orders", t => t.HasCheckConstraint(
            "ck_delivery_orders_status",
            $"status IN ({string.Join(", ", DeliveryStatus.All.Select(s => $"'{s}'"))})"));

        builder.Property(d => d.ContactName).HasMaxLength(120);
        builder.Property(d => d.Phone).HasMaxLength(32);
        builder.Property(d => d.Address).HasMaxLength(300);
        builder.Property(d => d.CourierName).HasMaxLength(100);
        builder.Property(d => d.DeliveryFee).HasPrecision(18, 2);
        builder.Property(d => d.Status).HasMaxLength(16);
        builder.Property(d => d.Notes).HasMaxLength(300);
        builder.Property(d => d.CollectedMethod).HasMaxLength(16);
        builder.Property(d => d.CollectedAmount).HasPrecision(18, 2);

        builder.HasIndex(d => d.InvoiceId).IsUnique().HasFilter("is_deleted = 0");
        builder.HasIndex(d => new { d.BranchId, d.Status, d.CreatedAt });
        builder.HasIndex(d => new { d.BranchId, d.Phone });

        builder.HasOne<SalesInvoice>()
            .WithMany()
            .HasForeignKey(d => d.InvoiceId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class HeldCartConfiguration : IEntityTypeConfiguration<HeldCart>
{
    public void Configure(EntityTypeBuilder<HeldCart> builder)
    {
        builder.ToTable("held_carts");
        builder.Property(h => h.Label).HasMaxLength(120);
        builder.Property(h => h.Payload).HasColumnType("nvarchar(max)");
        builder.HasIndex(h => new { h.BranchId, h.UserId });
    }
}
