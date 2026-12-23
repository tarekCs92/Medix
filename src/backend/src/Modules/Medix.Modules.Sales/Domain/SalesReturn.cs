using Medix.SharedKernel;

namespace Medix.Modules.Sales.Domain;

/// <summary>Posted sales return document (sales.sales_returns). Sync class: branch.</summary>
public sealed class SalesReturn : BranchEntity
{
    public required string Number { get; set; }
    public Guid? OriginalInvoiceId { get; set; }
    public Guid ShiftId { get; set; }
    public Guid CashierId { get; set; }
    public Guid? CustomerId { get; set; }
    public DateTimeOffset IssuedAt { get; set; }
    public decimal Total { get; set; }
    public required string RefundMethod { get; set; }
    public string? Reason { get; set; }

    /// <summary>Same purpose as on the sales invoice: one screen submission, one document. Local to the node.</summary>
    public Guid? ClientRequestId { get; set; }

    public ICollection<SalesReturnLine> Lines { get; set; } = [];
}

/// <summary>Line of a sales return (sales.sales_return_lines).</summary>
public sealed class SalesReturnLine : DocumentLineEntity
{
    public Guid ReturnId { get; set; }
    public Guid? OriginalLineId { get; set; }
    public Guid ProductId { get; set; }
    public Guid BatchId { get; set; }
    public Guid UnitId { get; set; }
    public int UnitFactor { get; set; }
    public decimal Qty { get; set; }
    public int QtyBase { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
    public decimal UnitCostBase { get; set; }
    public bool Restock { get; set; } = true;
}

public static class SalesRefundMethods
{
    public const string Cash = "cash";
    public const string Card = "card";
    public const string Credit = "credit";

    /// <summary>Goods of a delivery nobody paid for yet: nothing is handed back, the courier just collects less.</summary>
    public const string OnDelivery = "cod";

    public static readonly string[] All = [Cash, Card, Credit, OnDelivery];
}
