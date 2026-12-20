using Medix.Modules.Identity.Domain;

namespace Medix.UnitTests;

public class UserLockoutTests
{
    private static User NewUser() => new() { UserName = "cashier", FullName = "كاشير" };

    [Fact]
    public void Locks_out_after_max_failed_logins()
    {
        var user = NewUser();
        var now = DateTimeOffset.UtcNow;

        for (int i = 0; i < User.MaxFailedLogins - 1; i++)
        {
            user.RegisterFailedLogin(now);
        }

        Assert.False(user.IsLockedOut(now));

        user.RegisterFailedLogin(now);

        Assert.True(user.IsLockedOut(now));
        Assert.False(user.IsLockedOut(now + User.LockoutDuration + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Successful_login_resets_counters()
    {
        var user = NewUser();
        var now = DateTimeOffset.UtcNow;
        user.RegisterFailedLogin(now);

        user.RegisterSuccessfulLogin();

        Assert.Equal(0, user.FailedLogins);
        Assert.Null(user.LockoutEnd);
    }

    [Theory]
    [InlineData("  Admin ", "admin")]
    [InlineData("CASHIER1", "cashier1")]
    public void NormalizeUserName_trims_and_lowercases(string input, string expected) =>
        Assert.Equal(expected, User.NormalizeUserName(input));
}
