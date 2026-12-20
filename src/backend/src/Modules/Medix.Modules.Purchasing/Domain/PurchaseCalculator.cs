namespace Medix.Modules.Purchasing.Domain;

public sealed record PurchaseLineCalcInput(
    decimal Qty,
    decimal BonusQty,
    int UnitFactor,
    decimal UnitCost,
    decimal DiscountPct,
    decimal DiscountAmount,
    decimal TaxRate);

public sealed record PurchaseLineCalcResult(
    decimal Gross,
    decimal LineDiscount,
    decimal AllocatedInvoiceDiscount,
    decimal NetBeforeTax,
    decimal TaxAmount,
    decimal LineTotal,
    int TotalBaseQty,
    decimal UnitCostBase);

public sealed record PurchaseInvoiceCalcResult(
    decimal Subtotal,
    decimal LinesDiscount,
    decimal InvoiceDiscount,
    decimal TaxTotal,
    decimal Total,
    IReadOnlyList<PurchaseLineCalcResult> Lines);

/// <summary>Pure domain calculation for purchase invoices (discounts, bonus cost dilution, tax).</summary>
public static class PurchaseCalculator
{
    public static PurchaseInvoiceCalcResult Calculate(
        IReadOnlyList<PurchaseLineCalcInput> lines,
        decimal invoiceDiscount)
    {
        if (lines.Count == 0)
        {
            return new PurchaseInvoiceCalcResult(0m, 0m, 0m, 0m, 0m, []);
        }

        var working = new List<(decimal Gross, decimal LineDisc, decimal AfterLineDisc, decimal TaxRate, decimal Qty, decimal Bonus, int Factor)>(lines.Count);
        decimal subtotal = 0m;
        decimal linesDiscount = 0m;

        foreach (var line in lines)
        {
            decimal gross = RoundMoney(line.Qty * line.UnitCost);
            decimal pctDisc = line.DiscountPct > 0m ? RoundMoney(gross * line.DiscountPct / 100m) : 0m;
            decimal lineDisc = line.DiscountAmount > 0m ? RoundMoney(line.DiscountAmount) : pctDisc;
            if (lineDisc > gross)
            {
                lineDisc = gross;
            }

            decimal afterLine = gross - lineDisc;
            subtotal += gross;
            linesDiscount += lineDisc;
            working.Add((gross, lineDisc, afterLine, line.TaxRate, line.Qty, line.BonusQty, line.UnitFactor));
        }

        decimal baseForInvDisc = subtotal - linesDiscount;
        decimal clampedInvDisc = Math.Clamp(RoundMoney(invoiceDiscount), 0m, baseForInvDisc);

        var lineResults = new List<PurchaseLineCalcResult>(lines.Count);
        decimal allocatedSoFar = 0m;
        decimal taxTotal = 0m;
        decimal grandTotal = 0m;

        for (int i = 0; i < working.Count; i++)
        {
            var w = working[i];
            decimal allocDisc;
            if (clampedInvDisc == 0m || baseForInvDisc == 0m)
            {
                allocDisc = 0m;
            }
            else if (i == working.Count - 1)
            {
                // Adjust rounding remainder on the last line so sum matches exactly.
                allocDisc = clampedInvDisc - allocatedSoFar;
            }
            else
            {
                allocDisc = RoundMoney(clampedInvDisc * (w.AfterLineDisc / baseForInvDisc));
                allocatedSoFar += allocDisc;
            }

            decimal netBeforeTax = Math.Max(0m, w.AfterLineDisc - allocDisc);
            decimal taxAmount = w.TaxRate > 0m ? RoundMoney(netBeforeTax * w.TaxRate / 100m) : 0m;
            decimal lineTotal = netBeforeTax + taxAmount;

            decimal totalUnits = w.Qty + w.Bonus;
            decimal exactBase = totalUnits * w.Factor;
            int totalBaseQty = (int)decimal.Round(exactBase, 0, MidpointRounding.AwayFromZero);
            decimal unitCostBase = totalBaseQty > 0
                ? decimal.Round(lineTotal / totalBaseQty, 4, MidpointRounding.AwayFromZero)
                : 0m;

            taxTotal += taxAmount;
            grandTotal += lineTotal;

            lineResults.Add(new PurchaseLineCalcResult(
                w.Gross, w.LineDisc, allocDisc, netBeforeTax, taxAmount, lineTotal, totalBaseQty, unitCostBase));
        }

        return new PurchaseInvoiceCalcResult(
            RoundMoney(subtotal),
            RoundMoney(linesDiscount),
            clampedInvDisc,
            RoundMoney(taxTotal),
            RoundMoney(grandTotal),
            lineResults);
    }

    public static decimal RoundMoney(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
