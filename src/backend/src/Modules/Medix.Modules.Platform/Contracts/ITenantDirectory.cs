namespace Medix.Modules.Platform.Contracts;

/// <summary>Public read API of the Platform module for other modules.</summary>
public interface ITenantDirectory
{
    Task<TenantSummary?> FindBySlugAsync(string slug, CancellationToken cancellationToken);
    Task<TenantSummary?> FindByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<int?> GetMaxBranchesAsync(Guid tenantId, CancellationToken cancellationToken);
}

public sealed record TenantSummary(Guid Id, string Slug, string NameAr, string? NameEn, string Status, bool CanSignIn);
