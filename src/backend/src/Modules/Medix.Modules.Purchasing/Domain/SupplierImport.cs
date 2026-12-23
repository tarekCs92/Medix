using Medix.SharedKernel;

namespace Medix.Modules.Purchasing.Domain;

/// <summary>Which file column holds which field, remembered per supplier (purchasing.supplier_import_profiles). Sync class: local.</summary>
public sealed class SupplierImportProfile : TenantEntity
{
    public Guid SupplierId { get; set; }

    /// <summary>JSON: field → normalized header text, so a moved column is still found.</summary>
    public string Mapping { get; set; } = "{}";
}

/// <summary>A supplier's own item code or name and the product it means (purchasing.supplier_item_matches). Sync class: local.</summary>
public sealed class SupplierItemMatch : TenantEntity
{
    public const int MaxKeyLength = 200;

    public Guid SupplierId { get; set; }
    public required string ItemKey { get; set; }
    public Guid ProductId { get; set; }
    public Guid UnitId { get; set; }

    public static IEnumerable<string> KeysFor(string? code, string? name)
    {
        string c = ArabicText.Normalize(code);
        if (c.Length > 0)
        {
            yield return Cut("c:" + c);
        }

        string n = SupplierInvoiceParser.NormalizeWords(name);
        if (n.Length > 0)
        {
            yield return Cut("n:" + n);
        }
    }

    private static string Cut(string key) => key.Length <= MaxKeyLength ? key : key[..MaxKeyLength];
}
