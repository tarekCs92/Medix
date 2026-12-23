using Medix.Modules.Inventory.Domain;
using Medix.Modules.Sales.Domain;
using Medix.SharedKernel;
using Medix.Web.Services;

namespace Medix.UnitTests;

public sealed class PosRulesTests
{
    [Theory]
    [InlineData(100, new[] { 33.33, 33.33, 33.34 })]
    [InlineData(0.05, new[] { 10.0, 10.0, 10.0 })]
    [InlineData(7.77, new[] { 0.0, 45.5, 12.25, 0.01 })]
    public void Allocate_splits_an_amount_without_losing_a_piaster(double amount, double[] weights)
    {
        var parts = SalesCalculator.Allocate((decimal)amount, weights.Select(w => (decimal)w).ToList());

        Assert.Equal(weights.Length, parts.Count);
        Assert.Equal((decimal)amount, parts.Sum());
        Assert.All(parts, p => Assert.True(p >= 0m));
    }

    [Fact]
    public void Partial_refunds_add_up_to_what_was_paid()
    {
        // 100.00 paid for 3 strips: 33.33 + 33.34 + 33.33
        decimal total = 0m;
        for (int returned = 0; returned < 3; returned++)
        {
            total += ReturnCalculator.RefundFor(100m, 3, returned, 1);
        }

        Assert.Equal(100m, total);
        Assert.Equal(0m, ReturnCalculator.RefundFor(100m, 3, 3, 1));
        Assert.Equal(0m, ReturnCalculator.RefundFor(100m, 0, 0, 1));
    }

    [Theory]
    [InlineData(100, 0, 0, 0, 0, 100)] // cash sale
    [InlineData(100, 0, 30, 0, 0, 70)] // part already refunded
    [InlineData(100, 100, 0, 0, 100, 0)] // unpaid credit sale: nothing leaves the drawer
    [InlineData(100, 60, 0, 0, 60, 40)] // mixed payment
    [InlineData(100, 100, 0, 0, 0, 100)] // credit since settled by the customer
    [InlineData(100, 100, 0, 100, 0, 0)] // already returned to the account
    public void Cash_refund_never_exceeds_what_was_paid(
        decimal total, decimal credit, decimal refundedCash, decimal refundedAccount, decimal balance, decimal expected) =>
        Assert.Equal(expected, ReturnCalculator.MaxCashRefund(total, credit, refundedCash, refundedAccount, balance));

    [Fact]
    public void Pack_quantity_reads_like_a_pharmacist_says_it()
    {
        (string, int)[] units = [("قرص", 1), ("علبة", 20), ("شريط", 10)];

        Assert.Equal("5 علبة + 1 شريط + 3 قرص", PackQuantity.Format(113, units));
        Assert.Equal("2 علبة", PackQuantity.Format(40, units));
        Assert.Equal("0", PackQuantity.Format(0, units));
        Assert.Equal("-(1 شريط)", PackQuantity.Format(-10, units));
        Assert.Equal("7", PackQuantity.Format(7, []));
    }

    [Fact]
    public void Reorder_plan_covers_the_period_in_whole_packs()
    {
        // 60 strips in 30 days = 2 a day; 10 left = 5 days; 15 days need 30, so 20 missing = 2 boxes of 10.
        var plan = ReorderPlanner.Plan(10, 0, 60, 30, 15, 10);
        Assert.Equal(ReorderReasons.RunsOutSoon, plan.Reason);
        Assert.Equal(5, plan.DaysOfCover);
        Assert.Equal(20, plan.SuggestedQtyBase);

        Assert.Equal(ReorderReasons.OutOfStock, ReorderPlanner.Plan(0, 4, 0, 30, 15, 2).Reason);
        Assert.Equal(ReorderReasons.BelowLevel, ReorderPlanner.Plan(3, 4, 0, 30, 15, 2).Reason);
        Assert.Equal(2, ReorderPlanner.Plan(3, 4, 0, 30, 15, 2).SuggestedQtyBase);

        var enough = ReorderPlanner.Plan(500, 4, 60, 30, 15, 10);
        Assert.Null(enough.Reason);
        Assert.Equal(0, enough.SuggestedQtyBase);
    }

    [Fact]
    public void Reorder_plan_does_not_exaggerate_a_new_product()
    {
        // 14 sold on the first day counts as 2 a day, not 14.
        Assert.Equal(2m, ReorderPlanner.Plan(100, 0, 14, 1, 15, 1).DailyAverage);
    }

    [Fact]
    public void Code128_has_start_checksum_and_stop()
    {
        const string number = "B01-S26-000057";
        var symbols = Code128SvgGenerator.Encode(number)!;

        Assert.Equal(104, symbols[0]);
        Assert.Equal(106, symbols[^1]);
        Assert.Equal(number, string.Concat(symbols.Skip(1).Take(number.Length).Select(s => (char)(s + 32))));
        int checksum = 104 + number.Select((c, i) => (c - 32) * (i + 1)).Sum();
        Assert.Equal(checksum % 103, symbols[^2]);

        Assert.StartsWith("<svg", Code128SvgGenerator.ToSvg(number));
        Assert.Null(Code128SvgGenerator.Encode("فاتورة"));
    }
}
