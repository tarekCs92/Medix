using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace Medix.Infrastructure.Persistence;

/// <summary>
/// Fills the BASE columns on save: id, tenant_id, created_/updated_ fields, origin_node_id,
/// and turns deletes of soft-deletable rows into is_deleted = 1 (deletes must sync).
/// </summary>
public sealed class AuditInterceptor(
    ITenantContext tenantContext,
    IOptions<MedixOptions> options,
    TimeProvider clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var userId = tenantContext.UserId;

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.Entity is LedgerEntity ledger)
            {
                if (entry.State is EntityState.Modified or EntityState.Deleted)
                {
                    throw new InvalidOperationException(
                        $"{entry.Entity.GetType().Name} is an append-only ledger and cannot be modified or deleted.");
                }

                if (entry.State == EntityState.Added)
                {
                    if (ledger.Id == Guid.Empty)
                    {
                        ledger.Id = NewId.Next(now);
                    }

                    if (ledger.TenantId == Guid.Empty)
                    {
                        ledger.TenantId = tenantContext.TenantId
                            ?? throw new InvalidOperationException(
                                $"Cannot save a new {entry.Entity.GetType().Name}: no tenant in the current context.");
                    }

                    ledger.OriginNodeId ??= options.Value.NodeId;
                    if (ledger.CreatedAt == default)
                    {
                        ledger.CreatedAt = now;
                    }

                    ledger.CreatedBy ??= userId;
                }

                continue;
            }

            if (entry.Entity is DocumentLineEntity line && entry.State == EntityState.Added)
            {
                if (line.Id == Guid.Empty)
                {
                    line.Id = NewId.Next(now);
                }

                if (line.TenantId == Guid.Empty)
                {
                    line.TenantId = tenantContext.TenantId
                        ?? throw new InvalidOperationException(
                            $"Cannot save a new {entry.Entity.GetType().Name}: no tenant in the current context.");
                }

                continue;
            }

            if (entry.State == EntityState.Deleted && entry.Entity is ISoftDelete softDelete)
            {
                entry.State = EntityState.Modified;
                softDelete.IsDeleted = true;
            }

            if (entry.State == EntityState.Added)
            {
                if (entry.Entity is Entity entity && entity.Id == Guid.Empty)
                {
                    entity.Id = NewId.Next(now);
                }

                if (entry.Entity is ITenantOwned owned && owned.TenantId == Guid.Empty)
                {
                    owned.TenantId = tenantContext.TenantId
                        ?? throw new InvalidOperationException(
                            $"Cannot save a new {entry.Entity.GetType().Name}: no tenant in the current context.");
                }

                if (entry.Entity is ISyncable syncable && syncable.OriginNodeId is null)
                {
                    syncable.OriginNodeId = options.Value.NodeId;
                }

                if (entry.Entity is IAuditable created)
                {
                    created.CreatedAt = now;
                    created.CreatedBy ??= userId;
                    created.UpdatedAt = now;
                    created.UpdatedBy = userId;
                }
            }
            else if (entry.State == EntityState.Modified && entry.Entity is IAuditable updated)
            {
                updated.UpdatedAt = now;
                updated.UpdatedBy = userId;
            }
        }
    }
}
