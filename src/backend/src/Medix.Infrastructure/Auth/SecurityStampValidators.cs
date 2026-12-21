namespace Medix.Infrastructure.Auth;

/// <summary>Checks whether a pharmacy user's security stamp is still current and the user is active.</summary>
public interface IUserStampValidator
{
    Task<bool> IsValidAsync(Guid tenantId, Guid userId, string securityStamp, CancellationToken ct);
}

/// <summary>Checks whether a platform admin's security stamp is still current and the admin is active.</summary>
public interface IPlatformAdminStampValidator
{
    Task<bool> IsValidAsync(Guid adminId, string securityStamp, CancellationToken ct);
}

/// <summary>Checks whether an Edge sync node is still active for its tenant.</summary>
public interface INodeTokenValidator
{
    Task<bool> IsActiveAsync(Guid tenantId, Guid nodeId, CancellationToken ct);
}
