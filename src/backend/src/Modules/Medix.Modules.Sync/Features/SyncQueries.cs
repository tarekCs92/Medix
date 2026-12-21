using Medix.Modules.Sync.Domain;
using Medix.Modules.Sync.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Sync.Features;

public sealed record OutboxItemDto(
    long Seq,
    Guid MessageId,
    string Type,
    string EntityLabel,
    Guid AggregateId,
    string Status,
    int Attempts,
    string? LastError,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt);

public sealed record SyncConflictDto(
    Guid Id,
    string Entity,
    Guid EntityId,
    string WinnerPayload,
    string LoserPayload,
    Guid? WinnerNodeId,
    Guid? LoserNodeId,
    DateTimeOffset DetectedAt,
    Guid? ReviewedBy,
    DateTimeOffset? ReviewedAt);

public sealed class GetSyncStatusHandler(
    SyncDbContext syncDb,
    IEdgeRuntimeState edgeState,
    IOptions<MedixOptions> medixOptions,
    IOptions<SyncOptions> syncOptions,
    TimeProvider clock)
{
    public async Task<EdgeSyncStatusDto> Handle(CancellationToken ct)
    {
        bool isEdge = medixOptions.Value.Mode == AppMode.Edge;
        if (!isEdge)
        {
            int conflicts = await syncDb.Conflicts.AsNoTracking().CountAsync(c => c.ReviewedAt == null, ct);
            return new EdgeSyncStatusDto(
                IsEdgeMode: false,
                IsActivated: false,
                IsOnline: true,
                NodeId: null,
                TenantId: null,
                TenantName: null,
                BranchId: null,
                BranchCode: null,
                BranchName: null,
                CloudUrl: null,
                ClockOffsetMs: 0,
                PendingOutboxCount: 0,
                RejectedOutboxCount: 0,
                UnreviewedConflictsCount: conflicts,
                LastHeartbeatAt: null,
                LastPushAt: null,
                LastPullAt: null,
                LastError: null,
                LicenceStatus: EdgeLicenceStatus.None,
                LicenceValidUntil: null,
                LicenceDaysRemaining: null,
                UpdateRequired: false,
                MinSupportedVersion: syncOptions.Value.MinSupportedEdgeVersion);
        }

        await edgeState.EnsureLoadedAsync(ct);

        var cfg = await syncDb.EdgeConfigs.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == EdgeConfig.SingletonId, ct);

        int pending = await syncDb.Outbox.AsNoTracking().CountAsync(o => o.Status == OutboxStatus.Pending, ct);
        int rejected = await syncDb.Outbox.AsNoTracking().CountAsync(o => o.Status == OutboxStatus.Rejected, ct);
        int unreviewed = cfg?.TenantId is { } tid
            ? await syncDb.Conflicts.IgnoreQueryFilters().AsNoTracking().CountAsync(c => c.TenantId == tid && c.ReviewedAt == null, ct)
            : 0;

        var now = clock.GetUtcNow().AddMilliseconds(cfg?.ClockOffsetMs ?? 0);
        var (licStatus, daysRemaining) = LicenceTokenService.EvaluateStatus(
            cfg?.LicenceValidUntil,
            now,
            cfg?.LastSeenUtc,
            syncOptions.Value.LicenceWarningThresholdDays);

        return new EdgeSyncStatusDto(
            IsEdgeMode: true,
            IsActivated: cfg?.NodeId is not null,
            IsOnline: cfg?.IsOnline ?? false,
            NodeId: cfg?.NodeId,
            TenantId: cfg?.TenantId,
            TenantName: cfg?.TenantNameAr,
            BranchId: cfg?.BranchId,
            BranchCode: cfg?.BranchCode,
            BranchName: cfg?.BranchName,
            CloudUrl: cfg?.CloudUrl,
            ClockOffsetMs: cfg?.ClockOffsetMs ?? 0,
            PendingOutboxCount: pending,
            RejectedOutboxCount: rejected,
            UnreviewedConflictsCount: unreviewed,
            LastHeartbeatAt: cfg?.LastHeartbeatAt,
            LastPushAt: cfg?.LastPushAt,
            LastPullAt: cfg?.LastPullAt,
            LastError: cfg?.LastError,
            LicenceStatus: licStatus,
            LicenceValidUntil: cfg?.LicenceValidUntil,
            LicenceDaysRemaining: daysRemaining,
            UpdateRequired: cfg?.UpdateRequired ?? false,
            MinSupportedVersion: cfg?.MinSupportedVersion);
    }
}

public sealed class ListOutboxHandler(SyncDbContext syncDb)
{
    public async Task<IReadOnlyList<OutboxItemDto>> Handle(int take, CancellationToken ct)
    {
        var rows = await syncDb.Outbox.AsNoTracking()
            .Where(o => o.Status != OutboxStatus.Sent)
            .OrderBy(o => o.Seq)
            .Take(Math.Clamp(take, 1, 200))
            .ToListAsync(ct);

        return rows.Select(o => new OutboxItemDto(
            o.Seq, o.MessageId, o.Type, SyncMessageTypes.GetEntityLabel(o.Type),
            o.AggregateId, o.Status, o.Attempts, o.LastError, o.CreatedAt, o.SentAt)).ToList();
    }
}

public sealed class RetryOutboxHandler(SyncDbContext syncDb, ISyncTrigger trigger)
{
    public async Task<Result> Handle(long seq, CancellationToken ct)
    {
        var row = await syncDb.Outbox.FirstOrDefaultAsync(o => o.Seq == seq, ct);
        if (row is null)
        {
            return Error.NotFound("sync.outbox_not_found", "الرسالة غير موجودة");
        }

        row.Status = OutboxStatus.Pending;
        row.LastError = null;
        await syncDb.SaveChangesAsync(ct);
        trigger.NotifyPendingChanges();
        return Result.Success();
    }
}

public sealed class ListConflictsHandler(SyncDbContext syncDb, ITenantContext tenantContext)
{
    public async Task<IReadOnlyList<SyncConflictDto>> Handle(bool onlyUnreviewed, CancellationToken ct)
    {
        var query = syncDb.Conflicts.AsNoTracking();
        if (tenantContext.TenantId is null)
        {
            return [];
        }

        if (onlyUnreviewed)
        {
            query = query.Where(c => c.ReviewedAt == null);
        }

        return await query
            .OrderByDescending(c => c.DetectedAt)
            .Take(100)
            .Select(c => new SyncConflictDto(
                c.Id, c.Entity, c.EntityId, c.WinnerPayload, c.LoserPayload,
                c.WinnerNodeId, c.LoserNodeId, c.DetectedAt, c.ReviewedBy, c.ReviewedAt))
            .ToListAsync(ct);
    }
}

public sealed class ReviewConflictHandler(SyncDbContext syncDb, ITenantContext tenantContext, TimeProvider clock)
{
    public async Task<Result> Handle(Guid id, CancellationToken ct)
    {
        var conflict = await syncDb.Conflicts.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (conflict is null)
        {
            return Error.NotFound("sync.conflict_not_found", "التعارض غير موجود");
        }

        conflict.ReviewedAt = clock.GetUtcNow();
        conflict.ReviewedBy = tenantContext.UserId;
        await syncDb.SaveChangesAsync(ct);
        return Result.Success();
    }
}
