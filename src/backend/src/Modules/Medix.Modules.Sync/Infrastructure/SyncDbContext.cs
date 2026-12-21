using Medix.Infrastructure.Persistence;
using Medix.Modules.Sync.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Medix.Modules.Sync.Infrastructure;

public sealed class SyncDbContext(DbContextOptions<SyncDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string SchemaName = "sync";

    public override string Schema => SchemaName;

    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<InboxMessage> Inbox => Set<InboxMessage>();
    public DbSet<SyncState> States => Set<SyncState>();
    public DbSet<SyncConflict> Conflicts => Set<SyncConflict>();
    public DbSet<EdgeConfig> EdgeConfigs => Set<EdgeConfig>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<SyncConflict>().HasQueryFilter(c => c.TenantId == CurrentTenantId);
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox", t => t.HasCheckConstraint(
            "ck_outbox_status",
            $"status IN ({string.Join(", ", OutboxStatus.All.Select(s => $"'{s}'"))})"));

        builder.HasKey(o => o.Seq);
        builder.Property(o => o.Seq).UseIdentityColumn();
        builder.Property(o => o.Type).HasMaxLength(100);
        builder.Property(o => o.Status).HasMaxLength(16);
        builder.Property(o => o.Payload).HasColumnType("nvarchar(max)");
        builder.Property(o => o.LastError).HasMaxLength(1000);

        builder.HasIndex(o => o.MessageId).IsUnique();
        builder.HasIndex(o => new { o.Status, o.Seq });
        builder.HasIndex(o => new { o.Status, o.AggregateId });
    }
}

internal sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        builder.ToTable("inbox", t => t.HasCheckConstraint(
            "ck_inbox_result",
            $"result IN ({string.Join(", ", InboxResult.All.Select(s => $"'{s}'"))})"));

        builder.HasKey(i => i.MessageId);
        builder.Property(i => i.MessageId).ValueGeneratedNever();
        builder.Property(i => i.Type).HasMaxLength(100);
        builder.Property(i => i.Result).HasMaxLength(16);
        builder.Property(i => i.Error).HasMaxLength(1000);

        builder.HasIndex(i => new { i.TenantId, i.ReceivedAt });
    }
}

internal sealed class SyncStateConfiguration : IEntityTypeConfiguration<SyncState>
{
    public void Configure(EntityTypeBuilder<SyncState> builder)
    {
        builder.ToTable("state");
        builder.HasKey(s => s.Stream);
        builder.Property(s => s.Stream).HasMaxLength(32);
    }
}

internal sealed class SyncConflictConfiguration : IEntityTypeConfiguration<SyncConflict>
{
    public void Configure(EntityTypeBuilder<SyncConflict> builder)
    {
        builder.ToTable("conflicts");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Entity).HasMaxLength(100);
        builder.Property(c => c.WinnerPayload).HasColumnType("nvarchar(max)");
        builder.Property(c => c.LoserPayload).HasColumnType("nvarchar(max)");

        builder.HasIndex(c => new { c.TenantId, c.ReviewedAt, c.DetectedAt });
    }
}

internal sealed class EdgeConfigConfiguration : IEntityTypeConfiguration<EdgeConfig>
{
    public void Configure(EntityTypeBuilder<EdgeConfig> builder)
    {
        builder.ToTable("edge_config");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.TenantSlug).HasMaxLength(64);
        builder.Property(e => e.TenantNameAr).HasMaxLength(200);
        builder.Property(e => e.BranchCode).HasMaxLength(16);
        builder.Property(e => e.BranchName).HasMaxLength(200);
        builder.Property(e => e.CloudUrl).HasMaxLength(500);
        builder.Property(e => e.NodeSecret).HasMaxLength(200);
        builder.Property(e => e.LicencePublicKeyPem).HasColumnType("nvarchar(max)");
        builder.Property(e => e.LicenceToken).HasColumnType("nvarchar(max)");
        builder.Property(e => e.MinSupportedVersion).HasMaxLength(32);
        builder.Property(e => e.LastError).HasMaxLength(1000);
        builder.Property(e => e.ServerSigningPrivateKeyPem).HasColumnType("nvarchar(max)");
    }
}
