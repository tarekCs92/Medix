using Medix.Modules.Treasury.Domain;

namespace Medix.Modules.Sales.Domain;

public sealed record PaymentCalculationResult(
    bool Succeeded,
    decimal PaidTotal,
    decimal ChangeDue,
    decimal NetCash,
    string? ErrorCode,
    string? ErrorMessage);

/// <summary>Pure pricing, rounding, discount limit, and split-payment rules for POS sales.</summary>
public static class SalesCalculator
{
    public static decimal ComputeUnitSellPrice(
        decimal batchSellPrice,
        int priceUnitFactor,
        int selectedUnitFactor,
        decimal priceRounding)
    {
        if (priceUnitFactor <= 0)
        {
            priceUnitFactor = 1;
        }

        if (selectedUnitFactor <= 0)
        {
            selectedUnitFactor = 1;
        }

        if (selectedUnitFactor == priceUnitFactor)
        {
            return RoundMoney(batchSellPrice);
        }

        decimal raw = batchSellPrice * selectedUnitFactor / priceUnitFactor;
        if (priceRounding <= 0m)
        {
            return RoundMoney(raw);
        }

        // Round partial-unit prices cleanly to the nearest configured step (away from zero).
        decimal steps = decimal.Round(raw / priceRounding, 0, MidpointRounding.AwayFromZero);
        decimal rounded = steps * priceRounding;
        if (rounded <= 0m && raw > 0m)
        {
            rounded = priceRounding;
        }

        return RoundMoney(rounded);
    }

    public static (decimal RoundedTotal, decimal RoundingDelta) RoundTotal(decimal rawTotal, decimal priceRounding)
    {
        decimal baseTotal = RoundMoney(rawTotal);
        if (priceRounding <= 0m)
        {
            return (baseTotal, 0m);
        }

        decimal rounded = RoundMoney(decimal.Round(baseTotal / priceRounding, 0, MidpointRounding.AwayFromZero) * priceRounding);
        return (rounded, RoundMoney(rounded - baseTotal));
    }

    public static decimal MaxAllowedDiscountPercent(
        bool isOwner,
        bool hasDiscountPermission,
        bool hasPriceOverridePermission,
        decimal branchMaxCashierDiscountPercent)
    {
        if (isOwner || hasPriceOverridePermission)
        {
            return 100m;
        }

        if (!hasDiscountPermission)
        {
            return 0m;
        }

        return Math.Clamp(branchMaxCashierDiscountPercent, 0m, 100m);
    }

    public static PaymentCalculationResult CalculatePayments(
        decimal invoiceTotal,
        IReadOnlyList<(string Method, decimal Amount)> payments)
    {
        decimal total = RoundMoney(invoiceTotal);
        if (total < 0m)
        {
            return new(false, 0m, 0m, 0m, "sales.invalid_total", "إجمالي الفاتورة غير صحيح");
        }

        if (payments.Count == 0)
        {
            if (total == 0m)
            {
                // Loyalty points covered everything.
                return new(true, 0m, 0m, 0m, null, null);
            }

            return new(false, 0m, 0m, 0m, "sales.payment_required", "أدخل طريقة دفع واحدة على الأقل");
        }

        decimal cashTotal = 0m;
        decimal nonCashTotal = 0m;

        foreach (var (method, amount) in payments)
        {
            if (!PaymentMethods.AllSaleMethods.Contains(method))
            {
                return new(false, 0m, 0m, 0m, "sales.invalid_payment_method", $"طريقة دفع غير مدعومة: {method}");
            }

            if (amount < 0m)
            {
                return new(false, 0m, 0m, 0m, "sales.negative_payment", "قيمة الدفع لا يمكن أن تكون سالبة");
            }

            decimal rounded = RoundMoney(amount);
            if (method == PaymentMethods.Cash)
            {
                cashTotal += rounded;
            }
            else
            {
                nonCashTotal += rounded;
            }
        }

        if (nonCashTotal > total)
        {
            return new(false, 0m, 0m, 0m, "sales.non_cash_exceeds_total", "مجموع المدفوعات غير النقدية يتجاوز إجمالي الفاتورة");
        }

        decimal paidTotal = RoundMoney(cashTotal + nonCashTotal);
        if (paidTotal < total)
        {
            return new(false, paidTotal, 0m, 0m, "sales.underpaid", $"المبلغ المدفوع أقل من الإجمالي (متبقي {total - paidTotal:0.00})");
        }

        decimal changeDue = RoundMoney(paidTotal - total);
        decimal netCash = RoundMoney(cashTotal - changeDue);
        return new(true, paidTotal, changeDue, netCash, null, null);
    }

    /// <summary>
    /// Splits an amount over weights to the piaster. The parts always add up to the amount exactly
    /// (cumulative rounding), and the same inputs always give the same parts.
    /// </summary>
    public static IReadOnlyList<decimal> Allocate(decimal amount, IReadOnlyList<decimal> weights)
    {
        var parts = new decimal[weights.Count];
        decimal totalWeight = weights.Sum();
        if (totalWeight <= 0m)
        {
            return parts;
        }

        decimal cumulativeWeight = 0m;
        decimal allocated = 0m;
        for (int i = 0; i < weights.Count; i++)
        {
            cumulativeWeight += weights[i];
            decimal upToHere = RoundMoney(amount * cumulativeWeight / totalWeight);
            parts[i] = upToHere - allocated;
            allocated = upToHere;
        }

        return parts;
    }

    public static decimal RoundMoney(decimal value) =>
        decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
