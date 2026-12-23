using Medix.SharedKernel;

namespace Medix.Modules.Sales.Domain;

/// <summary>
/// Home delivery of one posted invoice (sales.delivery_orders). The invoice stays immutable: money collected at the
/// door is added as payment rows, and refused goods come back as a sales return. Sync class: branch.
/// </summary>
public sealed class DeliveryOrder : BranchEntity
{
    public Guid InvoiceId { get; set; }
    public Guid? CustomerId { get; set; }
    public string? ContactName { get; set; }
    public required string Phone { get; set; }
    public required string Address { get; set; }
    public string? CourierName { get; set; }

    /// <summary>Paid by the customer on top of the invoice; recorded as other income when collected.</summary>
    public decimal DeliveryFee { get; set; }
    public string Status { get; set; } = DeliveryStatus.Preparing;
    public string? Notes { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string? CollectedMethod { get; set; }

    /// <summary>Goods and fee together, as handed over by the courier.</summary>
    public decimal CollectedAmount { get; set; }
    public Guid? CollectedShiftId { get; set; }

    public bool IsOpen => Status is DeliveryStatus.Preparing or DeliveryStatus.Out;
}

public static class DeliveryStatus
{
    public const string Preparing = "preparing";
    public const string Out = "out";
    public const string Delivered = "delivered";
    public const string Returned = "returned";

    public static readonly string[] All = [Preparing, Out, Delivered, Returned];
    public static readonly string[] Open = [Preparing, Out];
}
