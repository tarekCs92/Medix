using Medix.SharedKernel;

namespace Medix.Modules.Catalog.Domain;

/// <summary>Sell/purchase unit of a product (catalog.product_units).</summary>
public sealed class ProductUnit : TenantEntity
{
    public Guid ProductId { get; set; }
    public required string Name { get; set; }
    public int Factor { get; set; } = 1;
    public bool IsBase { get; set; }
    public bool IsSellable { get; set; } = true;
    public bool IsPurchasable { get; set; } = true;
    public int Sort { get; set; }
}
