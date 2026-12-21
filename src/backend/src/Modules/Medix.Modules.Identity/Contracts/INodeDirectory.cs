using Medix.SharedKernel;

namespace Medix.Modules.Identity.Contracts;

public sealed record ActivatedNodeResult(
    Guid NodeId,
    string NodeSecret,
    Guid TenantId,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    string NodeName);

public sealed record NodeCredentialInfo(
    Guid NodeId,
    Guid TenantId,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    string NodeName);

/// <summary>Public contract for Sync module to activate Edge nodes and record heartbeat telemetry.</summary>
public interface INodeDirectory
{
    Task<Result<ActivatedNodeResult>> ActivateAsync(
        string activationCode,
        string? nodeName,
        string? appVersion,
        CancellationToken cancellationToken);

    Task<Result<NodeCredentialInfo>> VerifyCredentialsAsync(
        Guid nodeId,
        string nodeSecret,
        CancellationToken cancellationToken);

    Task RecordHeartbeatAsync(
        Guid nodeId,
        string? appVersion,
        int clockOffsetMs,
        int pendingOutboxCount,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    Task RecordPushAsync(Guid nodeId, DateTimeOffset now, CancellationToken cancellationToken);
    Task RecordPullAsync(Guid nodeId, DateTimeOffset now, CancellationToken cancellationToken);
}
