using Medix.Infrastructure.Persistence;
using Medix.Modules.Identity.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Medix.Modules.Identity.Infrastructure;

public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string SchemaName = "identity";

    public override string Schema => SchemaName;

    public DbSet<User> Users => Set<User>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<UserBranch> UserBranches => Set<UserBranch>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();
    public DbSet<EdgeNode> Nodes => Set<EdgeNode>();
    public DbSet<ActivityEntry> ActivityLog => Set<ActivityEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Roles can be tenant-owned or system templates (tenant_id IS NULL).
        // When there is no tenant in context, return nothing.
        modelBuilder.Entity<Role>().HasQueryFilter(r =>
            !r.IsDeleted && CurrentTenantId != null && (r.TenantId == CurrentTenantId || r.TenantId == null));

        modelBuilder.Entity<EdgeNode>().HasQueryFilter(n => n.TenantId == CurrentTenantId);
    }
}

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");

        builder.Property(u => u.UserName).HasMaxLength(64);
        builder.Property(u => u.Phone).HasMaxLength(32);
        builder.Property(u => u.PasswordHash).HasMaxLength(500);
        builder.Property(u => u.SecurityStamp).HasMaxLength(64);
        builder.Property(u => u.PinHash).HasMaxLength(500);

        builder.HasIndex(u => new { u.TenantId, u.UserName })
            .IsUnique()
            .HasFilter("is_deleted = 0");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(u => u.DefaultBranchId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class ActivityEntryConfiguration : IEntityTypeConfiguration<ActivityEntry>
{
    public void Configure(EntityTypeBuilder<ActivityEntry> builder)
    {
        builder.ToTable("activity_log");

        builder.Property(e => e.Action).HasMaxLength(48);
        builder.Property(e => e.Amount).HasPrecision(18, 2);
        builder.Property(e => e.DocType).HasMaxLength(32);
        builder.Property(e => e.DocNumber).HasMaxLength(64);
        builder.Property(e => e.Details).HasMaxLength(500);

        builder.HasIndex(e => new { e.TenantId, e.OccurredAt });
        builder.HasIndex(e => new { e.UserId, e.OccurredAt });
    }
}

internal sealed class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> builder)
    {
        builder.ToTable("branches", t => t.HasCheckConstraint(
            "ck_branches_operation_mode",
            $"operation_mode IN ({string.Join(", ", BranchOperationMode.All.Select(s => $"'{s}'"))})"));

        builder.Property(b => b.Code).HasMaxLength(16);
        builder.Property(b => b.Name).HasMaxLength(200);
        builder.Property(b => b.Address).HasMaxLength(300);
        builder.Property(b => b.City).HasMaxLength(100);
        builder.Property(b => b.Area).HasMaxLength(100);
        builder.Property(b => b.Phone).HasMaxLength(32);
        builder.Property(b => b.Lat).HasPrecision(9, 6);
        builder.Property(b => b.Lng).HasPrecision(9, 6);
        builder.Property(b => b.OperationMode).HasMaxLength(16);
        builder.Property(b => b.Settings).HasColumnType("nvarchar(max)");

        builder.HasIndex(b => new { b.TenantId, b.Code })
            .IsUnique()
            .HasFilter("is_deleted = 0");
    }
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("roles");

        builder.Property(r => r.Name).HasMaxLength(100);
        builder.Property(r => r.Description).HasMaxLength(300);

        builder.HasIndex(r => r.TenantId);
        builder.HasIndex(r => new { r.TenantId, r.Name })
            .IsUnique()
            .HasFilter("is_deleted = 0");

        builder.HasMany(r => r.Permissions)
            .WithOne()
            .HasForeignKey(rp => rp.RoleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("role_permissions");
        builder.HasKey(rp => new { rp.RoleId, rp.Permission });
        builder.Property(rp => rp.Permission).HasMaxLength(64);
    }
}

internal sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> builder)
    {
        builder.ToTable("user_roles");
        builder.HasKey(ur => new { ur.UserId, ur.RoleId });

        builder.HasOne<User>()
            .WithMany(u => u.UserRoles)
            .HasForeignKey(ur => ur.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Role>()
            .WithMany()
            .HasForeignKey(ur => ur.RoleId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class UserBranchConfiguration : IEntityTypeConfiguration<UserBranch>
{
    public void Configure(EntityTypeBuilder<UserBranch> builder)
    {
        builder.ToTable("user_branches");
        builder.HasKey(ub => new { ub.UserId, ub.BranchId });

        builder.HasOne<User>()
            .WithMany(u => u.UserBranches)
            .HasForeignKey(ub => ub.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(ub => ub.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");

        builder.Property(t => t.TokenHash).HasMaxLength(128);
        builder.Property(t => t.ReplacedByTokenHash).HasMaxLength(128);
        builder.Property(t => t.DeviceInfo).HasMaxLength(200);

        builder.HasIndex(t => t.TokenHash).IsUnique();
        builder.HasIndex(t => t.UserId);
        builder.HasIndex(t => t.TenantId);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DocumentSequenceConfiguration : IEntityTypeConfiguration<DocumentSequence>
{
    public void Configure(EntityTypeBuilder<DocumentSequence> builder)
    {
        builder.ToTable("document_sequences");
        builder.HasKey(s => new { s.BranchId, s.DocType, s.Year });
        builder.Property(s => s.DocType).HasMaxLength(32);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(s => s.BranchId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class EdgeNodeConfiguration : IEntityTypeConfiguration<EdgeNode>
{
    public void Configure(EntityTypeBuilder<EdgeNode> builder)
    {
        builder.ToTable("nodes", t => t.HasCheckConstraint(
            "ck_nodes_status",
            $"status IN ({string.Join(", ", EdgeNodeStatus.All.Select(s => $"'{s}'"))})"));

        builder.Property(n => n.Name).HasMaxLength(100);
        builder.Property(n => n.ActivationCodeHash).HasMaxLength(128);
        builder.Property(n => n.SecretHash).HasMaxLength(128);
        builder.Property(n => n.Status).HasMaxLength(16);
        builder.Property(n => n.AppVersion).HasMaxLength(32);

        builder.HasIndex(n => new { n.TenantId, n.BranchId, n.Status });
        builder.HasIndex(n => n.ActivationCodeHash)
            .IsUnique()
            .HasFilter("activation_code_hash IS NOT NULL");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(n => n.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
