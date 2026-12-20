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
    IReadOnlyList<ProductUnitInfo> Units);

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
    IReadOnlyList<ProductUnitInfo> Units);

/// <summary>Public read contract of Catalog for Purchasing, Inventory, and Sales.</summary>
public interface ICatalogLookup
{
    Task<IReadOnlyDictionary<Guid, ProductCatalogInfo>> GetProductsByIdsAsync(
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ProductQuickPickDto>> QuickSearchAsync(
        string query,
        int limit,
        CancellationToken cancellationToken);
}
