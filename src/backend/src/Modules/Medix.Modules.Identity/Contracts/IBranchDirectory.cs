namespace Medix.Modules.Identity.Contracts;

public sealed record BranchSummary(Guid Id, string Code, string Name, bool IsMain, bool IsActive);

/// <summary>Public read contract for tenant branches.</summary>
public interface IBranchDirectory
{
    Task<BranchSummary?> FindByIdAsync(Guid branchId, CancellationToken cancellationToken);
    Task<BranchSummary?> ResolveBranchAsync(Guid? requestedBranchId, CancellationToken cancellationToken);
    Task<IReadOnlyList<BranchSummary>> ListActiveAsync(CancellationToken cancellationToken);
}
