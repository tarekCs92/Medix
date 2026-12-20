using Medix.SharedKernel;

namespace Medix.Modules.Identity.Domain;

/// <summary>
/// A role granting permissions (identity.roles).
/// <see cref="TenantId"/> is null for shared system templates (Owner, Manager, Pharmacist, Cashier).
/// </summary>
public sealed class Role : Entity, IAuditable, ISoftDelete, ISyncable
{
    public Guid? TenantId { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public bool IsSystem { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public bool IsDeleted { get; set; }
    public Guid? OriginNodeId { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public ICollection<RolePermission> Permissions { get; set; } = [];
}

public sealed class RolePermission
{
    public Guid RoleId { get; set; }
    public required string Permission { get; set; }
}

public sealed class UserRole
{
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
}

public sealed class UserBranch
{
    public Guid UserId { get; set; }
    public Guid BranchId { get; set; }
}
