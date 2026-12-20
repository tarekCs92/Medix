namespace Medix.Modules.Platform.Contracts;

/// <summary>Creates initial branch (and optional owner user) when Platform creates a new tenant.</summary>
public interface ITenantProvisioner
{
    Task ProvisionNewTenantAsync(Guid tenantId, TenantOwnerSeed? owner, CancellationToken cancellationToken);
}

public sealed record TenantOwnerSeed(string UserName, string FullName, string Password);
