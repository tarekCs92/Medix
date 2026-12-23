using Medix.SharedKernel;

namespace Medix.Modules.Purchasing.Domain;

/// <summary>Purchase invoice (purchasing.purchase_invoices). Draft is editable; posted is immutable.</summary>
public sealed class PurchaseInvoice : BranchEntity
{
    public required string Number { get; set; }
    public Guid SupplierId { get; set; }
    public string? SupplierInvoiceNo { get; set; }

    /// <summary>The order this invoice delivers; posting updates what the order still expects.</summary>
    public Guid? PurchaseOrderId { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public string Status { get; set; } = PurchaseInvoiceStatus.Draft;
    public string PaymentType { get; set; } = PurchasePaymentType.Credit;
    public decimal Subtotal { get; set; }
    public decimal LinesDiscount { get; set; }
    public decimal InvoiceDiscount { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal Total { get; set; }
    public decimal PaidAmount { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public Guid? PostedBy { get; set; }
    public string? Notes { get; set; }

    public ICollection<PurchaseInvoiceLine> Lines { get; set; } = [];
}

public sealed class PurchaseInvoiceLine : DocumentLineEntity
{
    public Guid PurchaseInvoiceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid UnitId { get; set; }
    public int UnitFactor { get; set; }
    public decimal Qty { get; set; }
    public decimal BonusQty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal DiscountPct { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxRate { get; set; }
    public decimal LineTotal { get; set; }
    public string BatchNo { get; set; } = "-";
    public DateOnly? ExpiryDate { get; set; }
    public decimal SellPrice { get; set; }
    public Guid? BatchId { get; set; }
}

public static class PurchaseInvoiceStatus
{
    public const string Draft = "draft";
    public const string Posted = "posted";
    public const string Cancelled = "cancelled";

    public static readonly string[] All = [Draft, Posted, Cancelled];
}

public static class PurchasePaymentType
{
    public const string Cash = "cash";
    public const string Credit = "credit";

    public static readonly string[] All = [Cash, Credit];
}
