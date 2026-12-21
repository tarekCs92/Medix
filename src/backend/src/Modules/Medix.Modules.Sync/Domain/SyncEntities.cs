namespace Medix.Modules.Sync.Domain;

public static class OutboxStatus
{
    public const string Pending = "pending";
    public const string Sent = "sent";
    public const string Rejected = "rejected";

    public static readonly string[] All = [Pending, Sent, Rejected];
}

public static class InboxResult
{
    public const string Applied = "applied";
    public const string Duplicate = "duplicate";
    public const string Rejected = "rejected";

    public static readonly string[] All = [Applied, Duplicate, Rejected];
}

public static class SyncStreams
{
    public const string Platform = "platform";
    public const string Shared = "shared";

    public static readonly string[] All = [Platform, Shared];
}

/// <summary>Edge outbound queue row (sync.outbox, local).</summary>
public sealed class OutboxMessage
{
    public long Seq { get; set; }
    public Guid MessageId { get; set; }
    public required string Type { get; set; }
    public Guid AggregateId { get; set; }
    public int SchemaVersion { get; set; } = 1;
    public required string Payload { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string Status { get; set; } = OutboxStatus.Pending;
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? SentAt { get; set; }
}

/// <summary>Cloud idempotency inbox row (sync.inbox, local).</summary>
public sealed class InboxMessage
{
    public Guid MessageId { get; set; }
    public Guid NodeId { get; set; }
    public Guid TenantId { get; set; }
    public required string Type { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public required string Result { get; set; }
    public string? Error { get; set; }
}

/// <summary>Edge pull cursor per stream (sync.state, local).</summary>
public sealed class SyncState
{
    public required string Stream { get; set; }
    public long Cursor { get; set; }
    public DateTimeOffset? LastPullAt { get; set; }
}

/// <summary>LWW conflict audit row (sync.conflicts, local copy on Cloud/Edge).</summary>
public sealed class SyncConflict
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Entity { get; set; }
    public Guid EntityId { get; set; }
    public required string WinnerPayload { get; set; }
    public required string LoserPayload { get; set; }
    public Guid? WinnerNodeId { get; set; }
    public Guid? LoserNodeId { get; set; }
    public DateTimeOffset DetectedAt { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

/// <summary>
/// Single-row (Id = 1) local sync state table (sync.edge_config, local).
/// On Edge: stores activation credentials, licence token, clock offset, and status telemetry.
/// On Cloud: optionally persists the auto-generated ECDSA P-256 licence signing key.
/// </summary>
public sealed class EdgeConfig
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public Guid? NodeId { get; set; }
    public Guid? TenantId { get; set; }
    public string? TenantSlug { get; set; }
    public string? TenantNameAr { get; set; }
    public Guid? BranchId { get; set; }
    public string? BranchCode { get; set; }
    public string? BranchName { get; set; }
    public string? CloudUrl { get; set; }
    public string? NodeSecret { get; set; }
    public string? LicencePublicKeyPem { get; set; }
    public string? LicenceToken { get; set; }
    public DateTimeOffset? LicenceValidUntil { get; set; }
    public long ClockOffsetMs { get; set; }
    public bool IsOnline { get; set; }
    public string? MinSupportedVersion { get; set; }
    public bool UpdateRequired { get; set; }
    public DateTimeOffset? LastHeartbeatAt { get; set; }
    public DateTimeOffset? LastPushAt { get; set; }
    public DateTimeOffset? LastPullAt { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? LastSeenUtc { get; set; }
    public string? ServerSigningPrivateKeyPem { get; set; }
}
