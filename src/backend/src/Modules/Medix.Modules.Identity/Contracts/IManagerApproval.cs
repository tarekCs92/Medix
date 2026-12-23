using Medix.SharedKernel;

namespace Medix.Modules.Identity.Contracts;

/// <summary>Sent with a sale or a return the cashier may not post alone: the manager picked their name and typed their PIN.</summary>
public sealed record ManagerApprovalInput(Guid ApproverId, string Pin);

public sealed record ApproverInfo(Guid Id, string FullName);

/// <summary>A manager whose PIN was just checked, with everything they are allowed to do.</summary>
public sealed record VerifiedApprover(Guid Id, string FullName, bool IsOwner, IReadOnlyCollection<string> Permissions)
{
    public bool HasPermission(string permission) => IsOwner || Permissions.Contains(permission);
}

/// <summary>
/// Lets a manager approve one action on the cashier's screen without signing the cashier out.
/// Call it before opening the shared transaction, so a wrong PIN is counted even though nothing is posted.
/// </summary>
public interface IManagerApproval
{
    /// <summary>Active users of the branch who have a PIN and can approve something at the till.</summary>
    Task<IReadOnlyList<ApproverInfo>> ListApproversAsync(Guid branchId, CancellationToken cancellationToken);

    /// <summary>Null input gives a null approver: the action is judged on the user's own permissions.</summary>
    Task<Result<VerifiedApprover?>> VerifyAsync(Guid branchId, ManagerApprovalInput? input, CancellationToken cancellationToken);
}
