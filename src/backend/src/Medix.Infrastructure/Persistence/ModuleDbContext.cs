using System.Reflection;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Infrastructure.Persistence;

/// <summary>
/// Base for every module's DbContext: one SQL schema per module, shared column conventions,
/// rowversion, and the tenant + soft-delete global query filter on every <see cref="TenantEntity"/>.
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options, ITenantContext tenantContext) : DbContext(options)
{
    public const string ArabicCollation = "Arabic_100_CI_AI";

    private static readonly MethodInfo ApplyTenantFilterMethod =
        typeof(ModuleDbContext).GetMethod(nameof(ApplyTenantFilter), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly MethodInfo ApplyLedgerFilterMethod =
        typeof(ModuleDbContext).GetMethod(nameof(ApplyLedgerFilter), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly MethodInfo ApplyLineFilterMethod =
        typeof(ModuleDbContext).GetMethod(nameof(ApplyLineFilter), BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>The module's SQL schema, e.g. "identity".</summary>
    public abstract string Schema { get; }

    // Read by the global query filters; EF evaluates it per query, so each request sees its own tenant.
    // No tenant (anonymous / background without a scope) => the filter returns nothing.
    protected Guid? CurrentTenantId => tenantContext.TenantId;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<string>().HaveMaxLength(200).UseCollation(ArabicCollation);
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
        configurationBuilder.Properties<DateTimeOffset>().HavePrecision(3);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().ToList())
        {
            var clr = entityType.ClrType;

            if (typeof(Entity).IsAssignableFrom(clr))
            {
                modelBuilder.Entity(clr).Property(nameof(Entity.Id)).ValueGeneratedNever();
            }

            if (typeof(ISyncable).IsAssignableFrom(clr))
            {
                modelBuilder.Entity(clr).Property(nameof(ISyncable.RowVersion)).IsRowVersion();
            }

            if (typeof(TenantEntity).IsAssignableFrom(clr))
            {
                ApplyTenantFilterMethod.MakeGenericMethod(clr).Invoke(this, [modelBuilder]);
                modelBuilder.Entity(clr).HasIndex(nameof(TenantEntity.TenantId));
            }
            else if (typeof(LedgerEntity).IsAssignableFrom(clr))
            {
                ApplyLedgerFilterMethod.MakeGenericMethod(clr).Invoke(this, [modelBuilder]);
                modelBuilder.Entity(clr).HasIndex(nameof(LedgerEntity.TenantId));
            }
            else if (typeof(DocumentLineEntity).IsAssignableFrom(clr))
            {
                ApplyLineFilterMethod.MakeGenericMethod(clr).Invoke(this, [modelBuilder]);
                modelBuilder.Entity(clr).HasIndex(nameof(DocumentLineEntity.TenantId));
            }
        }
    }

    private void ApplyTenantFilter<T>(ModelBuilder modelBuilder)
        where T : TenantEntity =>
        modelBuilder.Entity<T>().HasQueryFilter(e => !e.IsDeleted && e.TenantId == CurrentTenantId);

    private void ApplyLedgerFilter<T>(ModelBuilder modelBuilder)
        where T : LedgerEntity =>
        modelBuilder.Entity<T>().HasQueryFilter(e => e.TenantId == CurrentTenantId);

    private void ApplyLineFilter<T>(ModelBuilder modelBuilder)
        where T : DocumentLineEntity =>
        modelBuilder.Entity<T>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
}
