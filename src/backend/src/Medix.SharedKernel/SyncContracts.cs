using System.Buffers.Binary;

namespace Medix.SharedKernel;

public enum EdgeLicenceStatus
{
    None,
    Valid,
    Warning,
    Expired,
}

public sealed record EdgeSyncStatusDto(
    bool IsEdgeMode,
    bool IsActivated,
    bool IsOnline,
    Guid? NodeId,
    Guid? TenantId,
    string? TenantName,
    Guid? BranchId,
    string? BranchCode,
    string? BranchName,
    string? CloudUrl,
    long ClockOffsetMs,
    int PendingOutboxCount,
    int RejectedOutboxCount,
    int UnreviewedConflictsCount,
    DateTimeOffset? LastHeartbeatAt,
    DateTimeOffset? LastPushAt,
    DateTimeOffset? LastPullAt,
    string? LastError,
    EdgeLicenceStatus LicenceStatus,
    DateTimeOffset? LicenceValidUntil,
    int? LicenceDaysRemaining,
    bool UpdateRequired,
    string? MinSupportedVersion);

/// <summary>Cached runtime state for an Edge installation (node identity, clock offset, licence).</summary>
public interface IEdgeRuntimeState
{
    bool IsEdgeMode { get; }
    bool IsActivated { get; }
    Guid? NodeId { get; }
    Guid? TenantId { get; }
    Guid? BranchId { get; }
    string? TenantCode { get; }
    string? BranchCode { get; }
    long ClockOffsetMs { get; }
    DateTimeOffset? LicenceValidUntil { get; }
    DateTimeOffset GetCorrectedUtcNow(TimeProvider clock);
    EdgeLicenceStatus GetLicenceStatus(DateTimeOffset now);
    Task EnsureLoadedAsync(CancellationToken ct = default);
    void InvalidateCache();
}

/// <summary>Blocks new sales and purchases on an Edge node whose 14-day offline licence has expired.</summary>
public interface ILicenceGuard
{
    Result EnsureWriteAllowed();
}

/// <summary>Signals the Edge background sync worker that new outbox rows are ready to push.</summary>
public interface ISyncTrigger
{
    void NotifyPendingChanges();
}

/// <summary>
/// Marks the current async flow as applying synced rows from Cloud/Bootstrap.
/// Suppresses AuditInterceptor mutations and OutboxInterceptor capture.
/// </summary>
public static class SyncApplyScope
{
    private static readonly AsyncLocal<bool> Current = new();

    public static bool IsApplying => Current.Value;

    public static IDisposable Begin()
    {
        bool previous = Current.Value;
        Current.Value = true;
        return new Restore(previous);
    }

    private sealed class Restore(bool previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}

/// <summary>Converts SQL Server 8-byte big-endian rowversion values to/from Int64 cursors.</summary>
public static class RowVersionHelper
{
    public static long ToInt64(byte[]? rowVersion)
    {
        if (rowVersion is null || rowVersion.Length == 0)
        {
            return 0L;
        }

        if (rowVersion.Length == 8)
        {
            return BinaryPrimitives.ReadInt64BigEndian(rowVersion);
        }

        Span<byte> buffer = stackalloc byte[8];
        int copyLength = Math.Min(rowVersion.Length, 8);
        rowVersion.AsSpan(rowVersion.Length - copyLength, copyLength).CopyTo(buffer[(8 - copyLength)..]);
        return BinaryPrimitives.ReadInt64BigEndian(buffer);
    }

    public static byte[] ToBytes(long cursor)
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, cursor);
        return bytes;
    }
}

/// <summary>Bound from the "Sync" configuration section.</summary>
public sealed class SyncOptions
{
    public const string Section = "Sync";

    public int ProtocolVersion { get; set; } = 1;
    public int MinSupportedProtocolVersion { get; set; } = 1;
    public string MinSupportedEdgeVersion { get; set; } = "0.1.0";
    public int PushBatchSize { get; set; } = 200;
    public int PullPageSize { get; set; } = 1000;
    public int WorkerIntervalSeconds { get; set; } = 15;
    public bool WorkerEnabled { get; set; } = true;
    public int LicenceGraceDays { get; set; } = 14;
    public int LicenceWarningThresholdDays { get; set; } = 4;
    public string? LicencePrivateKeyPem { get; set; }
    public string? LicencePublicKeyPem { get; set; }
}
