using Medix.SharedKernel;

namespace Medix.Modules.Catalog.Domain;

/// <summary>Barcode mapping to a product + specific unit (catalog.product_barcodes).</summary>
public sealed class ProductBarcode : TenantEntity
{
    public Guid ProductId { get; set; }
    public Guid UnitId { get; set; }
    public required string Barcode { get; set; }

    public static string NormalizeBarcode(string barcode) => barcode.Trim();
}
