namespace Medix.Modules.Identity.Contracts;

/// <summary>
/// Single writer per branch: a branch with an active Edge node is written only on that node, and an Edge node
/// writes only its own branch. Document numbering already applies it; call it for branch data without a number.
/// </summary>
public interface IBranchWriterGuard
{
    /// <summary>Throws <see cref="Medix.SharedKernel.BusinessRuleException"/> when this node must not write the branch.</summary>
    Task EnsureWriterAsync(Guid branchId, CancellationToken cancellationToken);
}
