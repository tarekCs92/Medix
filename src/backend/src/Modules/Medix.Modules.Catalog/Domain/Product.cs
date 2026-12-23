using Medix.SharedKernel;

namespace Medix.Modules.Catalog.Domain;

/// <summary>A pharmacy's product (catalog.products). Copied from master_drugs or added manually. Sync class: shared.</summary>
public sealed class Product : TenantEntity
{
    public const int SearchTextMaxLength = 400;

    public Guid? MasterDrugId { get; set; }
    public required string Code { get; set; }
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? GenericName { get; set; }
    public string? TherapeuticClass { get; set; }
    public string? Manufacturer { get; set; }
    public Guid? CategoryId { get; set; }
    public string ProductType { get; set; } = ProductTypes.Drug;
    public bool RequiresPrescription { get; set; }
    public bool TrackExpiry { get; set; } = true;

    /// <summary>False for items that must not come back once sold (fridge items, opened devices): a return needs a manager.</summary>
    public bool IsReturnable { get; set; } = true;
    public decimal TaxRate { get; set; }
    public Guid PriceUnitId { get; set; }
    public Guid DefaultSaleUnitId { get; set; }
    public int ReorderLevelBase { get; set; }
    public bool IsActive { get; set; } = true;
    public int AlternativeSearchCount { get; set; }
    public DateTimeOffset? LastAlternativeSearchedAt { get; set; }
    public string SearchText { get; set; } = string.Empty;

    public ICollection<ProductUnit> Units { get; set; } = [];
    public ICollection<ProductBarcode> Barcodes { get; set; } = [];

    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    public void RebuildSearchText()
    {
        string text = ArabicText.BuildSearchText(Code, NameAr, NameEn, GenericName, TherapeuticClass, Manufacturer);
        SearchText = text.Length <= SearchTextMaxLength ? text : text[..SearchTextMaxLength];
    }
}
