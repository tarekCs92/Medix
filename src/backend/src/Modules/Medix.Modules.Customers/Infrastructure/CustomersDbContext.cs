using Medix.Infrastructure.Persistence;
using Medix.Modules.Customers.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Medix.Modules.Customers.Infrastructure;

public sealed class CustomersDbContext(DbContextOptions<CustomersDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string SchemaName = "customers";

    public override string Schema => SchemaName;

    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerPayment> CustomerPayments => Set<CustomerPayment>();
    public DbSet<CustomerLedgerEntry> CustomerLedger => Set<CustomerLedgerEntry>();
    public DbSet<LoyaltyEntry> LoyaltyLedger => Set<LoyaltyEntry>();
    public DbSet<CustomerRefill> Refills => Set<CustomerRefill>();
}

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("customers");
        builder.Property(c => c.Code).HasMaxLength(32);
        builder.Property(c => c.Name).HasMaxLength(200);
        builder.Property(c => c.Phone).HasMaxLength(32);
        builder.Property(c => c.Phone2).HasMaxLength(32);
        builder.Property(c => c.Address).HasMaxLength(300);
        builder.Property(c => c.CreditLimit).HasPrecision(18, 2);
        builder.Property(c => c.Notes).HasMaxLength(500);

        builder.HasIndex(c => new { c.TenantId, c.Code })
            .IsUnique()
            .HasFilter("is_deleted = 0");
        builder.HasIndex(c => new { c.TenantId, c.Phone });
    }
}

internal sealed class CustomerPaymentConfiguration : IEntityTypeConfiguration<CustomerPayment>
{
    public void Configure(EntityTypeBuilder<CustomerPayment> builder)
    {
        builder.ToTable("customer_payments", t => t.HasCheckConstraint(
            "ck_customer_payments_method",
            $"method IN ({string.Join(", ", CustomerPaymentMethods.All.Select(s => $"'{s}'"))})"));

        builder.Property(p => p.Number).HasMaxLength(64);
        builder.Property(p => p.Amount).HasPrecision(18, 2);
        builder.Property(p => p.Method).HasMaxLength(16);
        builder.Property(p => p.Notes).HasMaxLength(500);

        builder.HasIndex(p => new { p.TenantId, p.Number })
            .IsUnique()
            .HasFilter("is_deleted = 0");
        builder.HasIndex(p => p.CustomerId);
        builder.HasIndex(p => p.ShiftId);

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(p => p.CustomerId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class LoyaltyEntryConfiguration : IEntityTypeConfiguration<LoyaltyEntry>
{
    public void Configure(EntityTypeBuilder<LoyaltyEntry> builder)
    {
        builder.ToTable("loyalty_ledger", t => t.HasCheckConstraint(
            "ck_loyalty_ledger_entry_type",
            $"entry_type IN ({string.Join(", ", LoyaltyEntryTypes.All.Select(s => $"'{s}'"))})"));

        builder.Property(e => e.EntryType).HasMaxLength(24);
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.DocType).HasMaxLength(32);
        builder.Property(e => e.Note).HasMaxLength(300);

        builder.HasIndex(e => new { e.CustomerId, e.BranchId, e.OccurredAt });
        builder.HasIndex(e => new { e.DocType, e.DocId });

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(e => e.CustomerId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class CustomerRefillConfiguration : IEntityTypeConfiguration<CustomerRefill>
{
    public void Configure(EntityTypeBuilder<CustomerRefill> builder)
    {
        builder.ToTable("customer_refills");

        builder.Property(r => r.Qty).HasPrecision(18, 3);
        builder.Property(r => r.Note).HasMaxLength(200);

        builder.HasIndex(r => new { r.BranchId, r.CustomerId, r.ProductId })
            .IsUnique()
            .HasFilter("is_deleted = 0");
        builder.HasIndex(r => new { r.BranchId, r.NextDueOn });

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(r => r.CustomerId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class CustomerLedgerEntryConfiguration : IEntityTypeConfiguration<CustomerLedgerEntry>
{
    public void Configure(EntityTypeBuilder<CustomerLedgerEntry> builder)
    {
        builder.ToTable("customer_ledger", t => t.HasCheckConstraint(
            "ck_customer_ledger_entry_type",
            $"entry_type IN ({string.Join(", ", CustomerLedgerEntryTypes.All.Select(s => $"'{s}'"))})"));

        builder.Property(e => e.EntryType).HasMaxLength(24);
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.DocType).HasMaxLength(32);
        builder.Property(e => e.Note).HasMaxLength(300);

        builder.HasIndex(e => new { e.CustomerId, e.OccurredAt });
        builder.HasIndex(e => new { e.DocType, e.DocId });

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(e => e.CustomerId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
