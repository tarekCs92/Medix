using Medix.SharedKernel;

namespace Medix.Modules.Inventory.Domain;

/// <summary>A stock lot per branch (inventory.batches). Sync class: branch.</summary>
public sealed class Batch : BranchEntity
{
    public Guid ProductId { get; set; }
    public string BatchNo { get; set; } = "-";
    public DateOnly? ExpiryDate { get; set; }
    public decimal SellPrice { get; set; }
    public int PriceUnitFactor { get; set; } = 1;
    public decimal UnitCostBase { get; set; }
    public string Source { get; set; } = BatchSources.Purchase;
    public DateTimeOffset FirstReceivedAt { get; set; }
    public bool IsBlocked { get; set; }

    public static string NormalizeBatchNo(string? batchNo) =>
        string.IsNullOrWhiteSpace(batchNo) ? "-" : batchNo.Trim().ToUpperInvariant();
}

public static class BatchSources
{
    public const string Purchase = "purchase";
    public const string Opening = "opening";
    public const string Adjustment = "adjustment";
    public const string Transfer = "transfer";

    public static readonly string[] All = [Purchase, Opening, Adjustment, Transfer];
}
