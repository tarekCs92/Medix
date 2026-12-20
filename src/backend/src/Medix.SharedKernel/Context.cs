namespace Medix.SharedKernel;

public enum AppMode
{
    Cloud,
    Edge,
}

/// <summary>Bound from the "Medix" configuration section.</summary>
public sealed class MedixOptions
{
    public const string Section = "Medix";

    public AppMode Mode { get; set; } = AppMode.Cloud;

    /// <summary>Edge only: this installation's node id (set on activation).</summary>
    public Guid? NodeId { get; set; }

    /// <summary>Edge only: the single tenant this node serves.</summary>
    public Guid? EdgeTenantId { get; set; }

    /// <summary>Edge only: the branch this node writes for.</summary>
    public Guid? EdgeBranchId { get; set; }
}

/// <summary>Who is calling. Resolved per request from the JWT (Cloud) or pinned by config (Edge).</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
    Guid? UserId { get; }
    Guid? BranchId { get; }
    bool IsOwner { get; }
    string? FullName { get; }
    bool HasPermission(string permission);
}
