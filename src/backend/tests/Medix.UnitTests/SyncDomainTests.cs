using Medix.Modules.Identity.Domain;
using Medix.Modules.Sync.Domain;
using Medix.SharedKernel;

namespace Medix.UnitTests;

public sealed class SyncDomainTests
{
    [Fact]
    public void Lww_NewerTimestampWins()
    {
        var t1 = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        var t2 = t1.AddSeconds(5);
        var nodeA = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var nodeB = Guid.Parse("00000000-0000-0000-0000-000000000002");

        Assert.Equal(LwwOutcome.IncomingWins, SyncConflictResolver.ResolveLww(t2, nodeA, t1, nodeB));
        Assert.Equal(LwwOutcome.ExistingWins, SyncConflictResolver.ResolveLww(t1, nodeB, t2, nodeA));
    }

    [Fact]
    public void Lww_EqualTimestamp_HigherNodeIdWinsDeterministically()
    {
        var t = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        var low = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var high = Guid.Parse("00000000-0000-0000-0000-0000000000ff");

        Assert.Equal(LwwOutcome.IncomingWins, SyncConflictResolver.ResolveLww(t, high, t, low));
        Assert.Equal(LwwOutcome.ExistingWins, SyncConflictResolver.ResolveLww(t, low, t, high));
        Assert.Equal(LwwOutcome.ExistingWins, SyncConflictResolver.ResolveLww(t, null, t, low));
    }

    [Fact]
    public void RowVersionHelper_RoundTripsBigEndianInt64()
    {
        Assert.Equal(0L, RowVersionHelper.ToInt64([]));
        Assert.Equal(0L, RowVersionHelper.ToInt64(null));

        long[] samples = [1L, 255L, 0x0000000100020304L, long.MaxValue];
        foreach (long s in samples)
        {
            byte[] bytes = RowVersionHelper.ToBytes(s);
            Assert.Equal(8, bytes.Length);
            Assert.Equal(s, RowVersionHelper.ToInt64(bytes));
        }
    }

    [Fact]
    public void LicenceToken_SignVerify_AndGracePeriodEvaluation()
    {
        var (priv, pub) = LicenceTokenService.GenerateKeyPair();
        var issued = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var validUntil = issued.AddDays(14);

        var payload = new LicencePayload(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "standard", "{}", issued, validUntil);

        string token = LicenceTokenService.Sign(payload, priv);
        Assert.True(LicenceTokenService.TryVerify(token, pub, out var decoded));
        Assert.NotNull(decoded);
        Assert.Equal(payload.NodeId, decoded!.NodeId);
        Assert.Equal(validUntil, decoded.ValidUntil);

        // Tampered signature rejected.
        Assert.False(LicenceTokenService.TryVerify(token + "x", pub, out _));

        // Different public key rejected.
        var (_, otherPub) = LicenceTokenService.GenerateKeyPair();
        Assert.False(LicenceTokenService.TryVerify(token, otherPub, out _));

        // Day 5: Valid.
        var (s5, d5) = LicenceTokenService.EvaluateStatus(validUntil, issued.AddDays(5), null, warningThresholdDays: 4);
        Assert.Equal(EdgeLicenceStatus.Valid, s5);
        Assert.Equal(9, d5);

        // Day 10.5 (3.5 days left): Warning.
        var (s10, d10) = LicenceTokenService.EvaluateStatus(validUntil, issued.AddDays(10.5), null, warningThresholdDays: 4);
        Assert.Equal(EdgeLicenceStatus.Warning, s10);
        Assert.Equal(4, d10);

        // Day 15: Expired.
        var (s15, d15) = LicenceTokenService.EvaluateStatus(validUntil, issued.AddDays(15), null, warningThresholdDays: 4);
        Assert.Equal(EdgeLicenceStatus.Expired, s15);
        Assert.Equal(0, d15);

        // Clock rollback guard: Edge clock moved back to day 2, but lastSeenUtc was day 15 -> still Expired.
        var (sRollback, _) = LicenceTokenService.EvaluateStatus(validUntil, issued.AddDays(2), issued.AddDays(15), warningThresholdDays: 4);
        Assert.Equal(EdgeLicenceStatus.Expired, sRollback);
    }

    [Fact]
    public void ActivationCode_HashAndVerify_CaseAndDashInsensitive()
    {
        string raw = EdgeNode.GenerateActivationCode();
        string norm = EdgeNode.NormalizeActivationCode(raw);
        string hash = EdgeNode.HashSecret(norm);

        Assert.True(EdgeNode.VerifyHash(EdgeNode.NormalizeActivationCode(raw.ToLowerInvariant().Replace("-", " ")), hash));
        Assert.False(EdgeNode.VerifyHash("WRONG-CODE-0000", hash));
    }

    [Fact]
    public void VersionComparer_DetectsOutdatedEdge()
    {
        Assert.True(VersionComparer.IsOutdated("0.1.0", "0.2.0"));
        Assert.True(VersionComparer.IsOutdated(null, "0.1.0"));
        Assert.False(VersionComparer.IsOutdated("1.0.0", "1.0.0"));
        Assert.False(VersionComparer.IsOutdated("1.2.0", "1.0.0"));
        Assert.False(VersionComparer.IsOutdated("0.1.0", null));
    }
}
