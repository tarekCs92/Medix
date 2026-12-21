using Medix.Modules.Sales.Domain;
using Medix.Modules.Treasury.Domain;
using Medix.SharedKernel;

namespace Medix.UnitTests;

public class ReportingCalculatorTests
{
    [Fact]
    public void Sales_profit_calculator_handles_tax_returns_and_margin()
    {
        // Sold 600 incl. 0 tax, COGS 400 -> profit 200 (33.33%)
        decimal cogs = SalesProfitCalculator.ComputeNetCogs(400m, 0m);
        decimal profit = SalesProfitCalculator.ComputeGrossProfit(600m, 0m, 0m, cogs);
        decimal margin = SalesProfitCalculator.ComputeMarginPct(600m, profit);
        Assert.Equal(400m, cogs);
        Assert.Equal(200m, profit);
        Assert.Equal(33.33m, margin);

        // Return 150 restocked (COGS -100) + 150 damaged (no COGS reversal)
        decimal netCogs = SalesProfitCalculator.ComputeNetCogs(400m, 100m);
        decimal netProfit = SalesProfitCalculator.ComputeGrossProfit(600m, 0m, 300m, netCogs);
        Assert.Equal(300m, netCogs);
        Assert.Equal(0m, netProfit);

        // Tax excluded from revenue when calculating profit
        decimal taxedProfit = SalesProfitCalculator.ComputeGrossProfit(114m, 14m, 0m, 80m);
        Assert.Equal(20m, taxedProfit);
        Assert.Equal(20m, SalesProfitCalculator.ComputeMarginPct(100m, taxedProfit));

        // Zero net sales guard
        Assert.Equal(0m, SalesProfitCalculator.ComputeMarginPct(0m, 0m));
    }

    [Fact]
    public void Manual_cash_movement_sign_matches_direction()
    {
        Assert.Equal(25.50m, CashMovementTypes.ToSignedManualAmount(CashMovementTypes.Income, 25.504m));
        Assert.Equal(-50.00m, CashMovementTypes.ToSignedManualAmount(CashMovementTypes.Expense, 50m));
        Assert.Equal(-100.00m, CashMovementTypes.ToSignedManualAmount(CashMovementTypes.Deposit, 100m));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CashMovementTypes.ToSignedManualAmount(CashMovementTypes.Sale, 10m));
    }

    [Fact]
    public void Cairo_utc_range_normalizes_order_and_spans_full_day()
    {
        var d1 = new DateOnly(2026, 12, 20);
        var d2 = new DateOnly(2026, 12, 22);
        var (start, end) = CairoTime.ToUtcRange(d2, d1);
        Assert.True(start < end);
        Assert.Equal(TimeSpan.FromDays(3), end - start);
    }
}
