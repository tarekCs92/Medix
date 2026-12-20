using Medix.SharedKernel;

namespace Medix.Modules.Customers.Domain;

/// <summary>Pure credit eligibility and credit-limit validation rules.</summary>
public static class CustomerCreditRules
{
    public static Result CanChargeCredit(
        bool isActive,
        bool allowCredit,
        decimal? creditLimit,
        decimal currentBalance,
        decimal chargeAmount)
    {
        if (chargeAmount <= 0m)
        {
            return Error.Validation("customers.invalid_credit_amount", "قيمة البيع الآجل يجب أن تكون أكبر من صفر");
        }

        if (!isActive)
        {
            return Error.Conflict("customers.inactive", "العميل موقوف ولا يمكن تسجيل آجل عليه");
        }

        if (!allowCredit)
        {
            return Error.Forbidden("customers.credit_not_allowed", "البيع الآجل غير مفعّل لهذا العميل");
        }

        if (creditLimit is { } limit && limit >= 0m)
        {
            decimal projected = decimal.Round(currentBalance + chargeAmount, 2, MidpointRounding.AwayFromZero);
            if (projected > limit)
            {
                return Error.Conflict(
                    "customers.credit_limit_exceeded",
                    $"تجاوز حد الائتمان للعميل (الرصيد الحالي {currentBalance:0.00}، الحد {limit:0.00}، المطلوب {chargeAmount:0.00})");
            }
        }

        return Result.Success();
    }
}
