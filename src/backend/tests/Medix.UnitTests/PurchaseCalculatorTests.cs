using Medix.Modules.Purchasing.Domain;

namespace Medix.UnitTests;

public class PurchaseCalculatorTests
{
    [Fact]
    public void Bonus_lowers_real_unit_cost_base()
    {
        // Buy 10 packs + 2 bonus packs, each pack = 10 base units (120 base units total), cost 120 per pack = 1200 total.
        var result = PurchaseCalculator.Calculate(
            [new PurchaseLineCalcInput(Qty: 10, BonusQty: 2, UnitFactor: 10, UnitCost: 120m, DiscountPct: 0m, DiscountAmount: 0m, TaxRate: 0m)],
            invoiceDiscount: 0m);

        Assert.Equal(1200m, result.Total);
        Assert.Equal(120, result.Lines[0].TotalBaseQty);
        Assert.Equal(10m, result.Lines[0].UnitCostBase); // 1200 / 120 = 10 (instead of 12)
    }

    [Fact]
    public void Invoice_discount_spreads_proportionally_and_preserves_exact_penny_sum()
    {
        var result = PurchaseCalculator.Calculate(
            [
                new(1, 0, 1, 100m, 0m, 0m, 0m),
                new(1, 0, 1, 100m, 0m, 0m, 0m),
                new(1, 0, 1, 100m, 0m, 0m, 0m),
            ],
            invoiceDiscount: 10m);

        Assert.Equal(10m, result.Lines.Sum(l => l.AllocatedInvoiceDiscount));
        Assert.Equal(290m, result.Total);
        Assert.Equal(290m, result.Lines.Sum(l => l.LineTotal));
    }

    [Fact]
    public void Line_discount_and_tax_apply_in_order()
    {
        // 10 * 100 = 1000; 10% discount = 100 -> net 900; 14% tax = 126 -> total 1026.
        var result = PurchaseCalculator.Calculate(
            [new(10, 0, 1, 100m, 10m, 0m, 14m)],
            invoiceDiscount: 0m);

        Assert.Equal(1000m, result.Subtotal);
        Assert.Equal(100m, result.LinesDiscount);
        Assert.Equal(126m, result.TaxTotal);
        Assert.Equal(1026m, result.Total);
        Assert.Equal(102.6000m, result.Lines[0].UnitCostBase);
    }
}
