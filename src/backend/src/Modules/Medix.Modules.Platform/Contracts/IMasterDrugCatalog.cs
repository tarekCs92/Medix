using Medix.SharedKernel;

namespace Medix.Modules.Platform.Contracts;

public sealed record MasterDrugBarcodeInfo(string Barcode, int UnitFactor);

public sealed record MasterDrugLookupDto(
    Guid Id,
    string Code,
    string TradeNameAr,
    string TradeNameEn,
    string GenericName,
    string? Strength,
    string? DosageForm,
    string? Manufacturer,
    string? PackDescription,
    IReadOnlyList<UnitTemplateItem> Units,
    decimal OfficialPrice,
    string ProductType,
    bool RequiresPrescription,
    string? EdaRegNo,
    IReadOnlyList<MasterDrugBarcodeInfo> Barcodes,
    string? TherapeuticClass = null);

/// <summary>Public read contract for the central master drug catalog.</summary>
public interface IMasterDrugCatalog
{
    Task<IReadOnlyList<MasterDrugLookupDto>> SearchAsync(string? query, string? barcode, int limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<MasterDrugLookupDto>> FindByGenericOrClassAsync(IReadOnlyCollection<string> genericTerms, string? therapeuticClass, Guid? excludeId, int limit, CancellationToken cancellationToken);
    Task<MasterDrugLookupDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<Guid, decimal>> GetOfficialPricesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}
