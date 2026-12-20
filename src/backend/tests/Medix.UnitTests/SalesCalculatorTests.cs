using Medix.Modules.Sales.Domain;
using Medix.Modules.Treasury.Domain;

namespace Medix.UnitTests;

public sealed class SalesCalculatorTests
{
    [Fact]
    public void Computes_exact_price_on_price_unit_and_rounds_partial_units()
    {
        Assert.Equal(100.00m, SalesCalculator.ComputeUnitSellPrice(100m, 10, 10, 0.25m));
        Assert.Equal(33.25m, SalesCalculator.ComputeUnitSellPrice(100m, 3, 1, 0.25m));
        Assert.Equal(33.50m, SalesCalculator.ComputeUnitSellPrice(100m, 3, 1, 0.50m));
        Assert.Equal(33.33m, SalesCalculator.ComputeUnitSellPrice(100m, 3, 1, 0m));
    }

    [Fact]
    public void Rounds_invoice_total_and_returns_delta()
    {
        var (rounded, delta) = SalesCalculator.RoundTotal(51.14m, 0.25m);
        Assert.Equal(51.25m, rounded);
        Assert.Equal(0.11m, delta);

        var (exact, zeroDelta) = SalesCalculator.RoundTotal(51.14m, 0m);
        Assert.Equal(51.14m, exact);
        Assert.Equal(0m, zeroDelta);
    }

    [Fact]
    public void Enforces_discount_limit_by_role_and_permissions()
    {
        Assert.Equal(0m, SalesCalculator.MaxAllowedDiscountPercent(false, false, false, 10m));
        Assert.Equal(10m, SalesCalculator.MaxAllowedDiscountPercent(false, true, false, 10m));
        Assert.Equal(100m, SalesCalculator.MaxAllowedDiscountPercent(false, true, true, 10m));
        Assert.Equal(100m, SalesCalculator.MaxAllowedDiscountPercent(true, false, false, 5m));
    }

    [Fact]
    public void Calculates_split_payments_and_rejects_over_card_or_underpaid()
    {
        var ok = SalesCalculator.CalculatePayments(160m, [(PaymentMethods.Card, 100m), (PaymentMethods.Cash, 100m)]);
        Assert.True(ok.Succeeded);
        Assert.Equal(200m, ok.PaidTotal);
        Assert.Equal(40m, ok.ChangeDue);
        Assert.Equal(60m, ok.NetCash);

        var overCard = SalesCalculator.CalculatePayments(100m, [(PaymentMethods.Card, 120m)]);
        Assert.False(overCard.Succeeded);
        Assert.Equal("sales.non_cash_exceeds_total", overCard.ErrorCode);

        var underpaid = SalesCalculator.CalculatePayments(100m, [(PaymentMethods.Cash, 80m)]);
        Assert.False(underpaid.Succeeded);
        Assert.Equal("sales.underpaid", underpaid.ErrorCode);
    }
}
