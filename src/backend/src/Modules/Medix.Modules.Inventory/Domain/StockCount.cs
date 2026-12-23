using Medix.SharedKernel;

namespace Medix.Modules.Inventory.Domain;

/// <summary>Physical stock count document (inventory.stock_counts). Sync class: branch.</summary>
public sealed class StockCount : BranchEntity
{
    public required string Number { get; set; }
    public string Scope { get; set; } = StockCountScope.Full;
    public Guid? CategoryId { get; set; }
    public string? Shelf { get; set; }
    public string Status { get; set; } = StockDocumentStatus.Draft;
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public Guid? PostedBy { get; set; }
    public string? Notes { get; set; }

    public ICollection<StockCountLine> Lines { get; set; } = [];
}

public sealed class StockCountLine : DocumentLineEntity
{
    public Guid CountId { get; set; }
    public Guid ProductId { get; set; }
    public Guid BatchId { get; set; }
    public int SystemQtyBase { get; set; }
    public int CountedQtyBase { get; set; }
    public int DiffQtyBase { get; set; }
}

public static class StockCountScope
{
    public const string Full = "full";
    public const string Partial = "partial";
    public const string Category = "category";

    public const string Shelf = "shelf";

    public static readonly string[] All = [Full, Partial, Category, Shelf];
}

public static class StockDocumentStatus
{
    public const string Draft = "draft";
    public const string Posted = "posted";
    public const string Cancelled = "cancelled";

    public static readonly string[] All = [Draft, Posted, Cancelled];
}
