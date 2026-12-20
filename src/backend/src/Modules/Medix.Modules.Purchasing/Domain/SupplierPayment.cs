using Medix.SharedKernel;

namespace Medix.Modules.Purchasing.Domain;

/// <summary>Payment made to a supplier (purchasing.supplier_payments).</summary>
public sealed class SupplierPayment : BranchEntity
{
    public required string Number { get; set; }
    public Guid SupplierId { get; set; }
    public decimal Amount { get; set; }
    public string Method { get; set; } = SupplierPaymentMethod.Cash;
    public string? Reference { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    public Guid? ShiftId { get; set; }
    public string? Notes { get; set; }
}

public static class SupplierPaymentMethod
{
    public const string Cash = "cash";
    public const string Bank = "bank";
    public const string Cheque = "cheque";

    public static readonly string[] All = [Cash, Bank, Cheque];
}

/// <summary>Append-only supplier ledger (purchasing.supplier_ledger). + = we owe more.</summary>
public sealed class SupplierLedgerEntry : LedgerEntity
{
    public Guid SupplierId { get; set; }
    public required string EntryType { get; set; }
    public decimal Amount { get; set; }
    public required string DocType { get; set; }
    public Guid DocId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string? Note { get; set; }
}

public static class SupplierLedgerEntryType
{
    public const string Opening = "opening";
    public const string Invoice = "invoice";
    public const string Return = "return";
    public const string Payment = "payment";
    public const string Adjustment = "adjustment";

    public static readonly string[] All = [Opening, Invoice, Return, Payment, Adjustment];
}
