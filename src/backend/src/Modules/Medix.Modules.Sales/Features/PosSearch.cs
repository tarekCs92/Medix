using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Sales.Domain;
using Medix.SharedKernel;

namespace Medix.Modules.Sales.Features;

public sealed record PosUnitOptionDto(
    Guid UnitId,
    string Name,
    int Factor,
    bool IsBase,
    decimal SellPrice);

/// <summary>Any unit of the product, sellable or not: used only to word stock as packs.</summary>
public sealed record PosStockUnitDto(string Name, int Factor);

/// <summary>
/// A product on the sell screen. <c>RefPrice</c>/<c>RefPriceFactor</c> price it when no batch is in stock;
/// <c>Batches</c> are the sellable ones in FEFO order. <c>IsExactMatch</c>: found by barcode or code, not by name.
/// </summary>
public sealed record PosProductItemDto(
    Guid ProductId,
    string Code,
    string NameAr,
    string NameEn,
    decimal TaxRate,
    Guid DefaultUnitId,
    Guid? MatchedUnitId,
    int TotalSellableBase,
    DateOnly? NearestExpiry,
    bool HasNearExpiry,
    IReadOnlyList<PosUnitOptionDto> Units,
    IReadOnlyList<PosBatchStockInfo> Batches,
    IReadOnlyList<PosStockUnitDto> StockUnits,
    decimal RefPrice,
    int RefPriceFactor,
    bool IsExactMatch,
    string? Shelf = null);

public sealed class PosProductSearchHandler(
    ICatalogLookup catalog,
    IInventoryPoster inventory,
    IProductLocations locations,
    IBranchDirectory branches)
{
    private const int MaxRefreshProducts = 200;

    public async Task<IReadOnlyList<PosProductItemDto>> Handle(
        Guid? branchId,
        string query,
        int limit,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var products = await catalog.QuickSearchAsync(query.Trim(), Math.Clamp(limit, 1, 50), ct);
        var items = await BuildAsync(branchId, products, ct);

        // An exact hit first, then names that start with what was typed (even out of stock, so a similar name is not
        // sold by mistake), then what can be sold now.
        string typed = ArabicText.Normalize(query.Trim());
        return items
            .OrderByDescending(i => i.IsExactMatch)
            .ThenByDescending(i => ArabicText.Normalize(i.NameAr).StartsWith(typed, StringComparison.Ordinal)
                || ArabicText.Normalize(i.NameEn).StartsWith(typed, StringComparison.Ordinal))
            .ThenByDescending(i => i.TotalSellableBase > 0)
            .ToList();
    }

    /// <summary>Current price and stock of known products: refreshes a resumed cart or one whose price changed.</summary>
    public async Task<IReadOnlyList<PosProductItemDto>> GetByIdsAsync(
        Guid? branchId,
        IReadOnlyCollection<Guid> productIds,
        CancellationToken ct)
    {
        var products = await catalog.GetProductsByIdsAsync(productIds.Distinct().Take(MaxRefreshProducts).ToList(), ct);
        return await BuildAsync(
            branchId,
            products.Values
                .Where(p => p.IsActive)
                .Select(p => new ProductQuickPickDto(
                    p.Id, p.Code, p.NameAr, p.NameEn, p.TrackExpiry, p.TaxRate, p.PriceUnitId, p.PriceUnitFactor,
                    p.OfficialPrice, null, p.Units))
                .ToList(),
            ct);
    }

    private async Task<List<PosProductItemDto>> BuildAsync(
        Guid? branchId,
        IReadOnlyList<ProductQuickPickDto> products,
        CancellationToken ct)
    {
        var branch = products.Count == 0 ? null : await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return [];
        }

        var stockMap = await inventory.GetPosStockAsync(
            branch.Id,
            products.Select(p => p.Id).ToList(),
            branch.Settings.NearExpiryDays,
            ct);

        var shelves = await locations.GetShelvesAsync(branch.Id, products.Select(p => p.Id).ToList(), ct);

        var items = new List<PosProductItemDto>(products.Count);
        foreach (var p in products)
        {
            stockMap.TryGetValue(p.Id, out var stock);
            decimal refPrice = stock?.FefoSellPrice ?? p.OfficialPrice ?? 0m;
            int refFactor = stock?.FefoPriceUnitFactor ?? Math.Max(1, p.PriceUnitFactor);

            var ordered = p.Units.OrderByDescending(u => u.Factor).ToList();
            var sellable = ordered.Where(u => u.IsSellable).ToList();
            var units = (sellable.Count > 0 ? sellable : ordered)
                .Select(u => new PosUnitOptionDto(
                    u.Id,
                    u.Name,
                    u.Factor,
                    u.IsBase,
                    SalesCalculator.ComputeUnitSellPrice(refPrice, refFactor, u.Factor, branch.Settings.PriceRounding)))
                .ToList();

            Guid defaultUnitId = units.FirstOrDefault(u => u.UnitId == p.MatchedUnitId)?.UnitId
                ?? units.FirstOrDefault(u => u.UnitId == p.PriceUnitId)?.UnitId
                ?? units.FirstOrDefault()?.UnitId
                ?? p.PriceUnitId;

            items.Add(new PosProductItemDto(
                p.Id,
                p.Code,
                p.NameAr,
                p.NameEn,
                p.TaxRate,
                defaultUnitId,
                p.MatchedUnitId,
                stock?.TotalSellableBase ?? 0,
                stock?.NearestExpiry,
                stock?.HasNearExpiry ?? false,
                units,
                stock?.Batches ?? [],
                ordered.Select(u => new PosStockUnitDto(u.Name, u.Factor)).ToList(),
                refPrice,
                refFactor,
                p.IsExactMatch,
                shelves.GetValueOrDefault(p.Id)));
        }

        return items;
    }
}
