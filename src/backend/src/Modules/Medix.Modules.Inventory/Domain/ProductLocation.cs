using Medix.SharedKernel;

namespace Medix.Modules.Inventory.Domain;

/// <summary>Where a product sits in one branch (inventory.product_locations). Sync class: branch.</summary>
public sealed class ProductLocation : BranchEntity
{
    public const int MaxShelfLength = 40;

    public Guid ProductId { get; set; }
    public required string Shelf { get; set; }

    /// <summary>"a 3" and "A-3" stay different, only spaces and letter case are unified.</summary>
    public static string NormalizeShelf(string? shelf) =>
        string.Join(' ', (shelf ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
