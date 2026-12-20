using Medix.Infrastructure.Persistence;
using Medix.Modules.Platform.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Medix.Modules.Platform.Infrastructure;

public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string SchemaName = "platform";

    public override string Schema => SchemaName;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<PlatformAdmin> PlatformAdmins => Set<PlatformAdmin>();
}

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        builder.ToTable("tenants", t => t.HasCheckConstraint(
            "ck_tenants_status",
            $"status IN ({string.Join(", ", TenantStatus.All.Select(s => $"'{s}'"))})"));

        builder.Property(t => t.Slug).HasMaxLength(64);
        builder.HasIndex(t => t.Slug).IsUnique();
        builder.Property(t => t.LegalName).HasMaxLength(200);
        builder.Property(t => t.TaxRegNo).HasMaxLength(50);
        builder.Property(t => t.CommercialRegNo).HasMaxLength(50);
        builder.Property(t => t.Phone).HasMaxLength(32);
        builder.Property(t => t.Email).HasMaxLength(256);
        builder.Property(t => t.LogoUrl).HasMaxLength(500);
        builder.Property(t => t.Status).HasMaxLength(16);
    }
}

internal sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> builder)
    {
        builder.ToTable("plans");

        builder.Property(p => p.Code).HasMaxLength(32);
        builder.HasIndex(p => p.Code).IsUnique();
        builder.Property(p => p.NameAr).HasMaxLength(200);
        builder.Property(p => p.NameEn).HasMaxLength(200);
        builder.Property(p => p.Features).HasColumnType("nvarchar(max)");
        builder.Property(p => p.MonthlyPricePerBranch).HasPrecision(18, 2);
    }
}

internal sealed class SubscriptionConfiguration : IEntityTypeConfiguration<Subscription>
{
    public void Configure(EntityTypeBuilder<Subscription> builder)
    {
        builder.ToTable("subscriptions", t => t.HasCheckConstraint(
            "ck_subscriptions_status",
            $"status IN ({string.Join(", ", SubscriptionStatus.All.Select(s => $"'{s}'"))})"));

        builder.Property(s => s.Status).HasMaxLength(16);
        builder.HasIndex(s => new { s.TenantId, s.Status });

        builder.HasOne(s => s.Tenant)
            .WithMany()
            .HasForeignKey(s => s.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(s => s.Plan)
            .WithMany()
            .HasForeignKey(s => s.PlanId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PlatformAdminConfiguration : IEntityTypeConfiguration<PlatformAdmin>
{
    public void Configure(EntityTypeBuilder<PlatformAdmin> builder)
    {
        builder.ToTable("platform_admins");

        builder.Property(a => a.UserName).HasMaxLength(64);
        builder.HasIndex(a => a.UserName).IsUnique();
        builder.Property(a => a.FullName).HasMaxLength(200);
        builder.Property(a => a.Email).HasMaxLength(256);
        builder.Property(a => a.PasswordHash).HasMaxLength(500);
        builder.Property(a => a.SecurityStamp).HasMaxLength(64);
    }
}
