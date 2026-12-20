using Medix.SharedKernel;

namespace Medix.Modules.Sales.Domain;

/// <summary>Pure returnable quantity checks for sales returns against original invoice lines.</summary>
public static class ReturnCalculator
{
    public static int CalculateReturnableBase(int originalQtyBase, int previouslyReturnedBase) =>
        Math.Max(0, originalQtyBase - Math.Max(0, previouslyReturnedBase));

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
