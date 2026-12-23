using Medix.SharedKernel;

namespace Medix.Modules.Inventory.Domain;

/// <summary>A posted change of batch selling prices, old and new kept (inventory.price_changes). Immutable. Sync class: branch.</summary>
public sealed class PriceChange : BranchEntity
{
    public required string Number { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public string? Reason { get; set; }

    public ICollection<PriceChangeLine> Lines { get; set; } = [];
}

public sealed class PriceChangeLine : DocumentLineEntity
{
    public Guid PriceChangeId { get; set; }
    public Guid ProductId { get; set; }
    public Guid BatchId { get; set; }
    public decimal OldPrice { get; set; }
    public decimal NewPrice { get; set; }
    public int PriceUnitFactor { get; set; }

    /// <summary>Stock of the batch at that moment, so the effect on stock value can be read later.</summary>
    public int QtyBase { get; set; }
}
