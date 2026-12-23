using Medix.SharedKernel;

namespace Medix.Modules.Sales.Domain;

/// <summary>Pure quantity and refund rules for sales returns against original invoice lines.</summary>
public static class ReturnCalculator
{
    public static int CalculateReturnableBase(int originalQtyBase, int previouslyReturnedBase) =>
        Math.Max(0, originalQtyBase - Math.Max(0, previouslyReturnedBase));

    /// <summary>
    /// Refund for returning <paramref name="requestedBase"/> after <paramref name="previouslyReturnedBase"/>.
    /// Partial returns of one line always add up to what the customer paid for it, never more.
    /// </summary>
    public static decimal RefundFor(decimal linePaid, int originalQtyBase, int previouslyReturnedBase, int requestedBase)
    {
        if (originalQtyBase <= 0)
        {
            return 0m;
        }

        decimal UpTo(int qty) => SalesCalculator.RoundMoney(linePaid * Math.Min(qty, originalQtyBase) / originalQtyBase);
        return UpTo(previouslyReturnedBase + requestedBase) - UpTo(previouslyReturnedBase);
    }

    /// <summary>
    /// The most that can leave the drawer (or go back to a card) for one invoice: what was really paid, less what was
    /// already refunded that way. The credit part is refundable in cash only once the customer no longer owes it.
    /// </summary>
    public static decimal MaxCashRefund(
        decimal invoiceTotal,
        decimal creditPart,
        decimal refundedInCash,
        decimal refundedToAccount,
        decimal customerBalance)
    {
        decimal paidPartLeft = invoiceTotal - creditPart - refundedInCash;
        decimal creditLeft = Math.Max(0m, creditPart - refundedToAccount);
        decimal creditSettled = Math.Max(0m, creditLeft - Math.Max(0m, customerBalance));
        return Math.Max(0m, SalesCalculator.RoundMoney(paidPartLeft + creditSettled));
    }

    public static Result ValidateReturnQty(int originalQtyBase, int previouslyReturnedBase, int requestedBase)
    {
        if (requestedBase <= 0)
        {
            return Error.Validation("sales.invalid_return_qty", "كمية المرتجع يجب أن تكون أكبر من صفر");
        }

        int remaining = CalculateReturnableBase(originalQtyBase, previouslyReturnedBase);
        if (requestedBase > remaining)
        {
            return Error.Conflict(
                "sales.return_qty_exceeded",
                $"الكمية المطلوبة ({requestedBase}) أكبر من المتاح للإرجاع ({remaining})");
        }

        return Result.Success();
    }
}
