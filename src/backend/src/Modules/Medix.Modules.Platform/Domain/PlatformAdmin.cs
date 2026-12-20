using Medix.SharedKernel;

namespace Medix.Modules.Platform.Domain;

/// <summary>Platform operator account (platform.platform_admins). Cloud only.</summary>
public sealed class PlatformAdmin : Entity, IAuditable
{
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    public required string UserName { get; set; }
    public required string FullName { get; set; }
    public string? Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public bool IsActive { get; set; } = true;
    public int FailedLogins { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }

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
