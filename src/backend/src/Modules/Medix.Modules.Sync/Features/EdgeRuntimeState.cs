using System.Threading.Channels;
using Medix.Modules.Sync.Domain;
using Medix.Modules.Sync.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Sync.Features;

internal sealed class EdgeRuntimeState(
    IServiceScopeFactory scopeFactory,
    IOptions<MedixOptions> medixOptions,
    IOptions<SyncOptions> syncOptions) : IEdgeRuntimeState
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile Snapshot? _snapshot;

    private sealed record Snapshot(
        Guid? NodeId,
        Guid? TenantId,
        string? TenantCode,
        Guid? BranchId,
        string? BranchCode,
        long ClockOffsetMs,
        DateTimeOffset? LicenceValidUntil,
        DateTimeOffset? LastSeenUtc,
        bool IsOnline,
        bool UpdateRequired,
        string? MinSupportedVersion,
        DateTimeOffset? LastHeartbeatAt,
        DateTimeOffset? LastPushAt,
        DateTimeOffset? LastPullAt,
        string? LastError);

    public bool IsEdgeMode => medixOptions.Value.Mode == AppMode.Edge;
    public bool IsActivated => _snapshot?.NodeId is not null;
    public Guid? NodeId => _snapshot?.NodeId ?? medixOptions.Value.NodeId;
    public Guid? TenantId => _snapshot?.TenantId ?? medixOptions.Value.EdgeTenantId;
    public Guid? BranchId => _snapshot?.BranchId ?? medixOptions.Value.EdgeBranchId;
    public string? TenantCode => _snapshot?.TenantCode ?? medixOptions.Value.DefaultTenantCode;
    public string? BranchCode => _snapshot?.BranchCode ?? medixOptions.Value.DefaultBranchCode;
    public long ClockOffsetMs => _snapshot?.ClockOffsetMs ?? 0;
    public DateTimeOffset? LicenceValidUntil => _snapshot?.LicenceValidUntil;

    public DateTimeOffset GetCorrectedUtcNow(TimeProvider clock) =>
        clock.GetUtcNow().AddMilliseconds(ClockOffsetMs);

    public EdgeLicenceStatus GetLicenceStatus(DateTimeOffset now)
    {
        if (!IsEdgeMode)
        {
            return EdgeLicenceStatus.None;
        }

        var snap = _snapshot;
        var (status, _) = LicenceTokenService.EvaluateStatus(
            snap?.LicenceValidUntil,
            now.AddMilliseconds(snap?.ClockOffsetMs ?? 0),
            snap?.LastSeenUtc,
            syncOptions.Value.LicenceWarningThresholdDays);
        return status;
    }

    public async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        if (_snapshot is not null)
        {
            return;
        }

        await _lock.WaitAsync(ct);
        try
        {
            if (_snapshot is not null)
            {
                return;
            }

            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SyncDbContext>();
            var cfg = await db.EdgeConfigs.AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == EdgeConfig.SingletonId, ct);

            _snapshot = cfg is null
                ? new Snapshot(null, null, null, null, null, 0, null, null, false, false, null, null, null, null, null)
                : new Snapshot(
                    cfg.NodeId,
                    cfg.TenantId,
                    cfg.TenantSlug,
                    cfg.BranchId,
                    cfg.BranchCode,
                    cfg.ClockOffsetMs,
                    cfg.LicenceValidUntil,
                    cfg.LastSeenUtc,
                    cfg.IsOnline,
                    cfg.UpdateRequired,
                    cfg.MinSupportedVersion,
                    cfg.LastHeartbeatAt,
                    cfg.LastPushAt,
                    cfg.LastPullAt,
                    cfg.LastError);
        }
        finally
        {
            _lock.Release();
        }
    }

    public void InvalidateCache() => _snapshot = null;
}

internal sealed class EdgeLicenceGuard(IEdgeRuntimeState edgeState, TimeProvider clock) : ILicenceGuard
{
    public Result EnsureWriteAllowed()
    {
        if (!edgeState.IsEdgeMode || !edgeState.IsActivated)
        {
            return Result.Success();
        }

        var status = edgeState.GetLicenceStatus(clock.GetUtcNow());
        if (status == EdgeLicenceStatus.Expired)
        {
            return Error.Forbidden(
                "sync.licence_expired",
                "انتهت مهلة العمل أوفلاين (14 يوم). وصّل الإنترنت وقم بالمزامنة لتجديد الرخصة.");
        }

        return Result.Success();
    }
}

internal sealed class SyncTrigger : ISyncTrigger
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });

    public ChannelReader<bool> Reader => _channel.Reader;

    public void NotifyPendingChanges() => _channel.Writer.TryWrite(true);
}
