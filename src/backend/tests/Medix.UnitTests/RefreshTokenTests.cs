using Medix.Modules.Identity.Domain;

namespace Medix.UnitTests;

public class RefreshTokenTests
{
    [Fact]
    public void Hash_is_deterministic_and_distinct_per_token()
    {
        string raw1 = RefreshToken.GenerateRawToken();
        string raw2 = RefreshToken.GenerateRawToken();

        Assert.NotEqual(raw1, raw2);
        Assert.Equal(RefreshToken.HashToken(raw1), RefreshToken.HashToken(raw1));
        Assert.NotEqual(RefreshToken.HashToken(raw1), RefreshToken.HashToken(raw2));
        Assert.DoesNotContain(raw1, RefreshToken.HashToken(raw1));
    }

    [Fact]
    public void Active_state_respects_expiry_and_revocation()
    {
        var now = DateTimeOffset.UtcNow;
        var token = new RefreshToken
        {
            TokenHash = "abc",
            CreatedAt = now,
            ExpiresAt = now.AddDays(1),
        };

        Assert.True(token.IsActive(now));
        Assert.False(token.IsActive(now.AddDays(2)));

        token.RevokedAt = now;
        Assert.False(token.IsActive(now));
        Assert.True(token.IsRevoked);
    }
}
