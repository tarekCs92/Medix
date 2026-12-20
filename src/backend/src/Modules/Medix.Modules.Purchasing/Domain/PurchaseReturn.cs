using Medix.SharedKernel;

namespace Medix.Modules.Purchasing.Domain;

/// <summary>Return of purchased goods to a supplier (purchasing.purchase_returns). Sync class: branch.</summary>
public sealed class PurchaseReturn : BranchEntity
{
    public required string Number { get; set; }
    public Guid SupplierId { get; set; }
    public Guid? OriginalInvoiceId { get; set; }
    public DateOnly ReturnDate { get; set; }
    public string Status { get; set; } = PurchaseReturnStatus.Draft;
    public decimal Total { get; set; }
    public string Settlement { get; set; } = PurchaseReturnSettlement.CreditNote;
    public DateTimeOffset? PostedAt { get; set; }
    public Guid? PostedBy { get; set; }
    public string? Notes { get; set; }

    public ICollection<PurchaseReturnLine> Lines { get; set; } = [];
}

public sealed class PurchaseReturnLine : DocumentLineEntity
{
    public Guid PurchaseReturnId { get; set; }
    public Guid ProductId { get; set; }
    public Guid BatchId { get; set; }
    public Guid UnitId { get; set; }
    public int UnitFactor { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal LineTotal { get; set; }
    public string? Reason { get; set; }
}

public static class PurchaseReturnStatus
{
    public const string Draft = "draft";
    public const string Posted = "posted";
    public const string Cancelled = "cancelled";

    public static readonly string[] All = [Draft, Posted, Cancelled];
}

public static class PurchaseReturnSettlement
{
    public const string CreditNote = "credit_note";
    public const string Cash = "cash";

    public static readonly string[] All = [CreditNote, Cash];
}
