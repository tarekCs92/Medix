using Medix.SharedKernel;

namespace Medix.Modules.Inventory.Domain;

/// <summary>Stock adjustment / opening balance document (inventory.adjustments). Sync class: branch.</summary>
public sealed class StockAdjustment : BranchEntity
{
    public required string Number { get; set; }
    public string Reason { get; set; } = StockAdjustmentReason.Correction;
    public string Status { get; set; } = StockDocumentStatus.Draft;
    public DateTimeOffset? PostedAt { get; set; }
    public Guid? PostedBy { get; set; }
    public string? Notes { get; set; }

    public ICollection<StockAdjustmentLine> Lines { get; set; } = [];
}

public sealed class StockAdjustmentLine : DocumentLineEntity
{
    public Guid AdjustmentId { get; set; }
    public Guid ProductId { get; set; }
    public Guid BatchId { get; set; }
    public int QtyBase { get; set; }
    public decimal UnitCostBase { get; set; }
}

public static class StockAdjustmentReason
{
    public const string Damaged = "damaged";
    public const string Expired = "expired";
    public const string Lost = "lost";
    public const string Correction = "correction";
    public const string Opening = "opening";

    public static readonly string[] All = [Damaged, Expired, Lost, Correction, Opening];
}
