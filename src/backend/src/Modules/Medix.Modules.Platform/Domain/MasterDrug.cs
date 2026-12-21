using Medix.SharedKernel;

namespace Medix.Modules.Platform.Domain;

/// <summary>
/// Central Egyptian drug catalog shared by all tenants (platform.master_drugs).
/// Read-only for pharmacies; managed by platform admins. Sync class: platform (Cloud → Edge).
/// </summary>
public sealed class MasterDrug : Entity, IAuditable, ISyncable
{
    public const int SearchTextMaxLength = 400;

    public required string Code { get; set; }
    public required string TradeNameEn { get; set; }
    public required string TradeNameAr { get; set; }
    public required string GenericName { get; set; }
    public string? TherapeuticClass { get; set; }
    public string? Strength { get; set; }
    public string? DosageForm { get; set; }
    public string? Manufacturer { get; set; }
    public string? PackDescription { get; set; }
    public string UnitsTemplate { get; set; } = """[{"name":"علبة","factor":1}]""";
    public decimal OfficialPrice { get; set; }
    public string ProductType { get; set; } = ProductTypes.Drug;
    public bool RequiresPrescription { get; set; }
    public string? EdaRegNo { get; set; }
    public bool IsActive { get; set; } = true;
    public string SearchText { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public Guid? OriginNodeId { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public ICollection<MasterDrugBarcode> Barcodes { get; set; } = [];

    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    public void RebuildSearchText()
    {
        string text = ArabicText.BuildSearchText(
            Code, TradeNameAr, TradeNameEn, GenericName, TherapeuticClass, Strength, Manufacturer, EdaRegNo);
        SearchText = text.Length <= SearchTextMaxLength ? text : text[..SearchTextMaxLength];
    }
}

/// <summary>Global barcodes linked to a central master drug (platform.master_drug_barcodes).</summary>
public sealed class MasterDrugBarcode : Entity
{
    public Guid MasterDrugId { get; set; }
    public required string Barcode { get; set; }
    public int UnitFactor { get; set; } = 1;

    public static string NormalizeBarcode(string barcode) => barcode.Trim();
}
