using Medix.SharedKernel;

namespace Medix.Modules.Identity.Domain;

/// <summary>A pharmacy staff member (identity.users). Unique user name per tenant.</summary>
public sealed class User : TenantEntity
{
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    /// <summary>Stored normalized (trimmed, lower-case).</summary>
    public required string UserName { get; set; }
    public required string FullName { get; set; }
    public string? Phone { get; set; }
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>Changes on password/role change; tokens carrying an old stamp are rejected.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

    public bool IsOwner { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid? DefaultBranchId { get; set; }

    // Local counters (not synced).
    public int FailedLogins { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }

    public ICollection<UserRole> UserRoles { get; set; } = [];
    public ICollection<UserBranch> UserBranches { get; set; } = [];

    public static string NormalizeUserName(string userName) => userName.Trim().ToLowerInvariant();

    public bool IsLockedOut(DateTimeOffset now) => LockoutEnd is { } end && end > now;

    public void RegisterFailedLogin(DateTimeOffset now)
    {
        FailedLogins++;
        if (FailedLogins >= MaxFailedLogins)
        {
            LockoutEnd = now + LockoutDuration;
            FailedLogins = 0;
        }
    }

    public void RegisterSuccessfulLogin()
    {
        FailedLogins = 0;
        LockoutEnd = null;
    }

    public void RotateSecurityStamp() => SecurityStamp = Guid.NewGuid().ToString("N");
}
