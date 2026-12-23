using Medix.Modules.Customers.Domain;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Sales.Domain;

namespace Medix.UnitTests;

public sealed class Wave3RulesTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);

    [Theory]
    [InlineData(99.99, 10, 9)]
    [InlineData(100, 10, 10)]
    [InlineData(100, 0, 0)]
    [InlineData(-5, 10, 0)]
    public void Points_are_earned_on_whole_steps_only(decimal amount, decimal earnPer, int expected) =>
        Assert.Equal(expected, LoyaltyRules.Earned(amount, earnPer));

    [Fact]
    public void Partial_returns_give_back_exactly_all_the_points()
    {
        int total = 0;
        decimal before = 0m;
        foreach (decimal after in new[] { 1m / 3m, 2m / 3m, 1m })
        {
            total += LoyaltyRules.ReturnShare(10, before, after);
            before = after;
        }

        Assert.Equal(10, total);
    }

    [Fact]
    public void Refill_date_follows_the_quantity_and_what_is_still_at_home()
    {
        // First purchase, usual quantity.
        Assert.Equal(Day.AddDays(30), RefillSchedule.NextDue(Day, Day.AddDays(5), false, 30, 3, 3));
        // Double quantity lasts double.
        Assert.Equal(Day.AddDays(60), RefillSchedule.NextDue(Day, Day, true, 30, 3, 6));
        // Bought 5 days early: the 5 days are not lost.
        Assert.Equal(Day.AddDays(35), RefillSchedule.NextDue(Day, Day.AddDays(5), true, 30, 3, 3));
        // Overdue: counts from today.
        Assert.Equal(Day.AddDays(30), RefillSchedule.NextDue(Day, Day.AddDays(-9), true, 30, 3, 3));
    }

    [Fact]
    public void Return_window_counts_cairo_days_and_zero_means_no_limit()
    {
        // 23:30 in Cairo, then 00:30 the next day.
        var sold = new DateTimeOffset(2026, 12, 1, 21, 30, 0, TimeSpan.Zero);
        Assert.Equal(1, ReturnPolicy.DaysSinceSale(sold, sold.AddHours(1)));
        Assert.False(ReturnPolicy.IsLate(sold, sold.AddDays(14), 14));
        Assert.True(ReturnPolicy.IsLate(sold, sold.AddDays(15), 14));
        Assert.False(ReturnPolicy.IsLate(sold, sold.AddDays(900), 0));
    }

    [Theory]
    [InlineData("1234", true, true)]
    [InlineData("7777", true, true)]
    [InlineData("4829", true, false)]
    [InlineData("482", false, false)]
    [InlineData("48a9", false, false)]
    public void Pin_must_be_digits_and_not_obvious(string pin, bool wellFormed, bool easy)
    {
        Assert.Equal(wellFormed, ManagerPin.IsWellFormed(pin));
        if (wellFormed)
        {
            Assert.Equal(easy, ManagerPin.IsTooEasy(pin));
        }
    }

    [Fact]
    public void Saving_branch_settings_keeps_keys_this_version_does_not_know()
    {
        string merged = (BranchSettings.Default with { ReturnDays = 14 }).MergeInto("""{"ReturnDays":3,"futureKey":"x"}""");
        Assert.Equal(14, BranchSettings.Parse(merged).ReturnDays);
        Assert.Contains("futureKey", merged);
    }
}
