using Medix.Modules.Inventory.Domain;

namespace Medix.UnitTests;

public sealed class FefoAllocatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 20);

    [Fact]
    public void Picks_earliest_non_expired_batch_and_skips_expired_and_blocked()
    {
        var expired = new FefoCandidate(Guid.NewGuid(), "EXP", Today.AddDays(-1), 50m, 10, 4m, 100, false);
        var blocked = new FefoCandidate(Guid.NewGuid(), "BLK", Today.AddDays(5), 55m, 10, 4m, 100, true);
        var soon = new FefoCandidate(Guid.NewGuid(), "SOON", Today.AddDays(15), 60m, 10, 4.5m, 10, false);
        var later = new FefoCandidate(Guid.NewGuid(), "LATER", Today.AddDays(90), 65m, 10, 5m, 50, false);

        var result = FefoAllocator.Allocate([later, blocked, expired, soon], 8, Today, allowNegativeStock: false);

        Assert.True(result.Succeeded);
        var pick = Assert.Single(result.Allocations);
        Assert.Equal(soon.BatchId, pick.BatchId);
        Assert.Equal(8, pick.QtyBase);
    }

    [Fact]
    public void Splits_automatically_across_multiple_batches()
    {
        var first = new FefoCandidate(Guid.NewGuid(), "B1", Today.AddDays(20), 100m, 10, 8m, 10, false);
        var second = new FefoCandidate(Guid.NewGuid(), "B2", Today.AddDays(120), 120m, 10, 9m, 20, false);

        var result = FefoAllocator.Allocate([second, first], 15, Today, allowNegativeStock: false);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Allocations.Count);
        Assert.Equal(first.BatchId, result.Allocations[0].BatchId);
        Assert.Equal(10, result.Allocations[0].QtyBase);
        Assert.Equal(second.BatchId, result.Allocations[1].BatchId);
        Assert.Equal(5, result.Allocations[1].QtyBase);
    }

    [Fact]
    public void Fails_when_stock_short_and_negative_not_allowed()
    {
        var only = new FefoCandidate(Guid.NewGuid(), "B1", Today.AddDays(30), 100m, 10, 8m, 6, false);

        var result = FefoAllocator.Allocate([only], 10, Today, allowNegativeStock: false);

        Assert.False(result.Succeeded);
        Assert.Equal(4, result.ShortfallBase);
        Assert.Equal("inventory.insufficient_stock", result.ErrorCode);
    }

    [Fact]
    public void Allows_negative_shortfall_on_last_eligible_batch_only()
    {
        var expired = new FefoCandidate(Guid.NewGuid(), "EXP", Today.AddDays(-10), 50m, 10, 4m, 50, false);
        var blocked = new FefoCandidate(Guid.NewGuid(), "BLK", Today.AddDays(300), 70m, 10, 5m, 50, true);
        var b1 = new FefoCandidate(Guid.NewGuid(), "B1", Today.AddDays(10), 100m, 10, 8m, 5, false);
        var b2 = new FefoCandidate(Guid.NewGuid(), "B2", Today.AddDays(60), 110m, 10, 9m, 3, false);

        var result = FefoAllocator.Allocate([expired, blocked, b1, b2], 12, Today, allowNegativeStock: true);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Allocations.Count);
        Assert.Equal(b1.BatchId, result.Allocations[0].BatchId);
        Assert.Equal(5, result.Allocations[0].QtyBase);
        Assert.Equal(b2.BatchId, result.Allocations[1].BatchId);
        Assert.Equal(7, result.Allocations[1].QtyBase);
    }
}
