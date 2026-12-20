using Medix.Modules.Platform.Domain;

namespace Medix.UnitTests;

public class PlatformAdminLockoutTests
{
    [Fact]
    public void Locks_after_max_failed_logins_and_resets_on_success()
    {
        var now = DateTimeOffset.UtcNow;
        var admin = new PlatformAdmin { UserName = "ops", FullName = "Ops" };

        for (int i = 0; i < PlatformAdmin.MaxFailedLogins - 1; i++)
        {
            admin.RegisterFailedLogin(now);
            Assert.False(admin.IsLockedOut(now));
        }

        admin.RegisterFailedLogin(now);
        Assert.True(admin.IsLockedOut(now));
        Assert.False(admin.IsLockedOut(now + PlatformAdmin.LockoutDuration + TimeSpan.FromSeconds(1)));

        admin.RegisterSuccessfulLogin();
        Assert.False(admin.IsLockedOut(now));
        Assert.Equal(0, admin.FailedLogins);
    }

    [Fact]
    public void Rotating_security_stamp_changes_value()
    {
        var admin = new PlatformAdmin { UserName = "ops", FullName = "Ops" };
        string oldStamp = admin.SecurityStamp;
        admin.RotateSecurityStamp();
        Assert.NotEqual(oldStamp, admin.SecurityStamp);
    }
}
