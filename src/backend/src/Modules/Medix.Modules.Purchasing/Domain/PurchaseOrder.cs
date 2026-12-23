using Medix.SharedKernel;

namespace Medix.Modules.Purchasing.Domain;

/// <summary>Order sent to a supplier (purchasing.purchase_orders). Touches neither stock nor money. Sync class: branch.</summary>
public sealed class PurchaseOrder : BranchEntity
{
    public required string Number { get; set; }
    public Guid SupplierId { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDate { get; set; }
    public string Status { get; set; } = PurchaseOrderStatus.Draft;
    public decimal EstimatedTotal { get; set; }
    public string? Notes { get; set; }

    public ICollection<PurchaseOrderLine> Lines { get; set; } = [];

    /// <summary>Draft and sent orders can change until the first delivery arrives.</summary>
    public bool IsEditable => Status is PurchaseOrderStatus.Draft or PurchaseOrderStatus.Sent;

    public bool IsOpen => PurchaseOrderStatus.Open.Contains(Status);

    /// <summary>Adds what a posted invoice delivered (paid quantity, no bonus) and moves the status on.</summary>
    public void ApplyReceipt(IEnumerable<(Guid ProductId, int QtyBase)> received)
    {
        foreach (var group in received.GroupBy(r => r.ProductId))
        {
            int left = group.Sum(r => r.QtyBase);
            var lines = Lines.Where(l => l.ProductId == group.Key).OrderBy(l => l.LineNo).ToList();
            for (int i = 0; i < lines.Count && left > 0; i++)
            {
                // Anything above the ordered quantity lands on the product's last line.
                int take = i == lines.Count - 1 ? left : Math.Min(left, lines[i].RemainingBase);
                lines[i].ReceivedQtyBase += take;
                left -= take;
            }
        }

        if (Lines.All(l => l.RemainingBase == 0))
        {
            Status = PurchaseOrderStatus.Received;
        }
        else if (Lines.Any(l => l.ReceivedQtyBase > 0))
        {
            Status = PurchaseOrderStatus.Partial;
        }
    }
}

public sealed class PurchaseOrderLine : DocumentLineEntity
{
    public Guid PurchaseOrderId { get; set; }
    public Guid ProductId { get; set; }
    public Guid UnitId { get; set; }
    public int UnitFactor { get; set; }
    public decimal Qty { get; set; }
    public int QtyBase { get; set; }
    public int ReceivedQtyBase { get; set; }

    /// <summary>Expected cost of one unit, net of discount; an estimate only.</summary>
    public decimal UnitCost { get; set; }

    public int RemainingBase => Math.Max(0, QtyBase - ReceivedQtyBase);
}

public static class PurchaseOrderStatus
{
    public const string Draft = "draft";
    public const string Sent = "sent";
    public const string Partial = "partial";
    public const string Received = "received";

    /// <summary>Partly received and the rest will not come.</summary>
    public const string Closed = "closed";
    public const string Cancelled = "cancelled";

    public static readonly string[] All = [Draft, Sent, Partial, Received, Closed, Cancelled];
    public static readonly string[] Open = [Draft, Sent, Partial];
}
