using Medix.SharedKernel;

namespace Medix.Modules.Inventory.Domain;

public static class ShortageNoteStatus
{
    public const string Open = "open";
    public const string Ordered = "ordered";
    public const string Done = "done";

    public static readonly string[] All = [Open, Ordered, Done];
}

/// <summary>
/// One line of the shortage notebook (inventory.shortage_notes): an item customers asked for and did not find.
/// A working list, not a stock document. Node-local like held carts: not synced.
/// </summary>
public sealed class ShortageNote : TenantEntity
{
    public Guid BranchId { get; set; }

    /// <summary>Null when the item is not in the pharmacy catalog yet.</summary>
    public Guid? ProductId { get; set; }
    public required string ItemName { get; set; }

    /// <summary>How many times it was asked for while still open: a measure of lost sales.</summary>
    public int RequestCount { get; set; } = 1;
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? Notes { get; set; }
    public string Status { get; set; } = ShortageNoteStatus.Open;
    public DateTimeOffset LastRequestedAt { get; set; }
}
