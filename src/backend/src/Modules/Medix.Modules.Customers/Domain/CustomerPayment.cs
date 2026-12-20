using Medix.SharedKernel;

namespace Medix.Modules.Customers.Domain;

/// <summary>Customer collection/payment receipt (customers.customer_payments). Sync class: branch.</summary>
public sealed class CustomerPayment : BranchEntity
{
    public required string Number { get; set; }
    public Guid CustomerId { get; set; }
    public decimal Amount { get; set; }
    public required string Method { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public Guid ShiftId { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Append-only customer balance ledger (customers.customer_ledger). Balance = SUM(Amount). Sync class: ledger.</summary>
public sealed class CustomerLedgerEntry : LedgerEntity
{
    public Guid CustomerId { get; set; }
    public required string EntryType { get; set; }
    public decimal Amount { get; set; }
    public required string DocType { get; set; }
    public Guid DocId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string? Note { get; set; }
}

public static class CustomerLedgerEntryTypes
{
    public const string Opening = "opening";
    public const string Sale = "sale";
    public const string Return = "return";
    public const string Payment = "payment";
    public const string Adjustment = "adjustment";

    public static readonly string[] All = [Opening, Sale, Return, Payment, Adjustment];
}

public static class CustomerPaymentMethods
{
    public const string Cash = "cash";
    public const string Card = "card";
    public const string Wallet = "wallet";

    public static readonly string[] All = [Cash, Card, Wallet];
}
