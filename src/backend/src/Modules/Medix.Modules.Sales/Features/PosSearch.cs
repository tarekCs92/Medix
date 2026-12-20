using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Sales.Domain;

namespace Medix.Modules.Sales.Features;

public sealed record PosUnitOptionDto(
    Guid UnitId,
    string Name,
    int Factor,
    bool IsBase,
    decimal SellPrice);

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
    IReadOnlyList<PosBatchStockInfo> Batches);

public sealed class PosProductSearchHandler(
    ICatalogLookup catalog,
    IInventoryPoster inventory,
    IBranchDirectory branches)
{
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

        limit = Math.Clamp(limit, 1, 50);
        var branch = await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return [];
        }

        var products = await catalog.QuickSearchAsync(query.Trim(), limit, ct);
        if (products.Count == 0)
        {
            return [];
        }

        var stockMap = await inventory.GetPosStockAsync(
            branch.Id,
            products.Select(p => p.Id).ToList(),
            branch.Settings.NearExpiryDays,
            ct);

        var items = new List<PosProductItemDto>(products.Count);
        foreach (var p in products)
        {
            stockMap.TryGetValue(p.Id, out var stock);
            decimal baseBatchPrice = stock?.FefoSellPrice ?? p.OfficialPrice ?? 0m;
            int priceUnitFactor = stock?.FefoPriceUnitFactor ?? Math.Max(1, p.PriceUnitFactor);

            var sellableUnits = p.Units
                .Where(u => u.IsSellable)
                .OrderByDescending(u => u.Factor)
                .Select(u => new PosUnitOptionDto(
                    u.Id,
                    u.Name,
                    u.Factor,
                    u.IsBase,
                    SalesCalculator.ComputeUnitSellPrice(baseBatchPrice, priceUnitFactor, u.Factor, branch.Settings.PriceRounding)))
                .ToList();

            if (sellableUnits.Count == 0)
            {
                sellableUnits = p.Units
                    .Select(u => new PosUnitOptionDto(
                        u.Id,
                        u.Name,
                        u.Factor,
                        u.IsBase,
                        SalesCalculator.ComputeUnitSellPrice(baseBatchPrice, priceUnitFactor, u.Factor, branch.Settings.PriceRounding)))
                    .ToList();
            }

            Guid defaultUnitId = p.MatchedUnitId
                ?? sellableUnits.FirstOrDefault(u => u.UnitId == p.PriceUnitId)?.UnitId
                ?? sellableUnits.FirstOrDefault()?.UnitId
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
                sellableUnits,
                stock?.Batches ?? []));
        }

        return items;
    }
}
