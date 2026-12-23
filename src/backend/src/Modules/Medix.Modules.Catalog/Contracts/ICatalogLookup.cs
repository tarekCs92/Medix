namespace Medix.Modules.Catalog.Contracts;

public sealed record ProductUnitInfo(
    Guid Id,
    string Name,
    int Factor,
    bool IsBase,
    bool IsSellable,
    bool IsPurchasable);

public sealed record ProductCatalogInfo(
    Guid Id,
    string Code,
    string NameAr,
    string NameEn,
    Guid? MasterDrugId,
    bool TrackExpiry,
    decimal TaxRate,
    Guid PriceUnitId,
    int PriceUnitFactor,
    decimal? OfficialPrice,
    IReadOnlyList<ProductUnitInfo> Units,
    Guid? CategoryId = null,
    string? CategoryNameAr = null,
    int ReorderLevelBase = 0,
    bool IsActive = true,
    string? GenericName = null,
    string? TherapeuticClass = null,
    int AlternativeSearchCount = 0,
    DateTimeOffset? LastAlternativeSearchedAt = null,
    bool IsReturnable = true);

public sealed record ProductQuickPickDto(
    Guid Id,
    string Code,
    string NameAr,
    string NameEn,
    bool TrackExpiry,
    decimal TaxRate,
    Guid PriceUnitId,
    int PriceUnitFactor,
    decimal? OfficialPrice,
    Guid? MatchedUnitId,
    IReadOnlyList<ProductUnitInfo> Units,
    bool IsExactMatch = false);

public sealed record BarcodeMatch(Guid ProductId, Guid? UnitId);

/// <summary>Public read contract of Catalog for Purchasing, Inventory, and Sales.</summary>
public interface ICatalogLookup
{
    Task<IReadOnlyDictionary<Guid, ProductCatalogInfo>> GetProductsByIdsAsync(
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, ProductCatalogInfo>> GetProductsByCodesAsync(
        IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken);

    /// <summary>Barcode → product and the unit it is printed on, for active products only.</summary>
    Task<IReadOnlyDictionary<string, BarcodeMatch>> FindByBarcodesAsync(
        IReadOnlyCollection<string> barcodes,
        CancellationToken cancellationToken);

    /// <summary>First barcode of each product (its price unit when it has one there).</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetPrimaryBarcodesAsync(
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ProductCatalogInfo>> ListActiveProductsAsync(
        Guid? categoryId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ProductCatalogInfo>> ListActiveForAlternativesAsync(
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ProductQuickPickDto>> QuickSearchAsync(
        string query,
        int limit,
        CancellationToken cancellationToken);

    Task RecordAlternativeSearchAsync(
        Guid productId,
        CancellationToken cancellationToken);
}
