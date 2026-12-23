using Medix.SharedKernel;

namespace Medix.Modules.Treasury.Domain;

/// <summary>Append-only cash/payment ledger linked to a shift (treasury.cash_movements). Sync class: ledger.</summary>
public sealed class CashMovement : LedgerEntity
{
    public Guid ShiftId { get; set; }
    public required string Type { get; set; }
    public required string Method { get; set; }
    public decimal Amount { get; set; }
    public required string DocType { get; set; }
    public Guid DocId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string? Note { get; set; }
}

public static class CashMovementTypes
{
    public const string Sale = "sale";
    public const string SaleReturn = "sale_return";
    public const string CustomerPayment = "customer_payment";
    public const string SupplierPayment = "supplier_payment";
    public const string PurchaseCash = "purchase_cash";
    public const string Expense = "expense";
    public const string Income = "income";
    public const string Deposit = "deposit";

    public static readonly string[] All =
    [
        Sale, SaleReturn, CustomerPayment, SupplierPayment,
        PurchaseCash, Expense, Income, Deposit,
    ];

    public static readonly string[] ManualTypes = [Expense, Income, Deposit];

    public static decimal ToSignedManualAmount(string type, decimal positiveAmount)
    {
        decimal rounded = decimal.Round(Math.Abs(positiveAmount), 2, MidpointRounding.AwayFromZero);
        return type switch
        {
            Income => rounded,
            Expense or Deposit => -rounded,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported manual cash movement type."),
        };
    }
}

public static class PaymentMethods
{
    public const string Cash = "cash";
    public const string Card = "card";
    public const string Wallet = "wallet";
    public const string Credit = "credit";

    /// <summary>Still with the courier: no money yet. Settled later by a negative row plus a row of the real method.</summary>
    public const string OnDelivery = "cod";

    public static readonly string[] CashMovementMethods = [Cash, Card, Wallet];
    public static readonly string[] AllSaleMethods = [Cash, Card, Wallet, Credit, OnDelivery];
}
