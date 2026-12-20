using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Catalog.Infrastructure;
using Medix.Modules.Platform.Contracts;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Catalog.Features;

internal sealed class CatalogLookup(
    CatalogDbContext db,
    IMasterDrugCatalog masterDrugs,
    ISharedSqlSession sqlSession) : ICatalogLookup
{
    public async Task<IReadOnlyDictionary<Guid, ProductCatalogInfo>> GetProductsByIdsAsync(
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken)
    {
        if (productIds.Count == 0)
        {
            return new Dictionary<Guid, ProductCatalogInfo>();
        }

        await sqlSession.EnlistAsync(db, cancellationToken);

        var products = await db.Products.AsNoTracking()
            .Include(p => p.Units)
            .Where(p => productIds.Contains(p.Id))
            .ToListAsync(cancellationToken);

        var dict = new Dictionary<Guid, ProductCatalogInfo>(products.Count);
        foreach (var p in products)
        {
            var units = p.Units
                .OrderByDescending(u => u.Factor)
                .Select(u => new ProductUnitInfo(u.Id, u.Name, u.Factor, u.IsBase, u.IsSellable, u.IsPurchasable))
                .ToList();

            int priceFactor = units.FirstOrDefault(u => u.Id == p.PriceUnitId)?.Factor
                ?? (units.Count > 0 ? units[0].Factor : 1);

            dict[p.Id] = new ProductCatalogInfo(
                p.Id,
                p.Code,
                p.NameAr,
                p.NameEn,
                p.MasterDrugId,
                p.TrackExpiry,
                p.TaxRate,
                p.PriceUnitId,
                priceFactor,
                null,
                units);
        }

        return dict;
    }

    public async Task<IReadOnlyList<ProductQuickPickDto>> QuickSearchAsync(
        string query,
        int limit,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        limit = Math.Clamp(limit, 1, 30);
        string trimmed = query.Trim();
        string norm = ArabicText.Normalize(trimmed);

        var barcodeMatch = await db.ProductBarcodes.AsNoTracking()
            .Where(b => b.Barcode == trimmed)
            .Select(b => new { b.ProductId, b.UnitId })
            .FirstOrDefaultAsync(cancellationToken);

        List<Domain.Product> products;
        if (barcodeMatch is not null)
        {
            products = await db.Products.AsNoTracking()
                .Include(p => p.Units)
                .Where(p => p.Id == barcodeMatch.ProductId && p.IsActive)
                .ToListAsync(cancellationToken);
        }
        else
        {
            products = await db.Products.AsNoTracking()
                .Include(p => p.Units)
                .Where(p => p.IsActive && (p.SearchText.Contains(norm) || p.Code == trimmed))
                .OrderBy(p => p.NameAr)
                .Take(limit)
                .ToListAsync(cancellationToken);
        }

        // Batch fetch official prices from master drugs (no N+1).
        var masterIds = products.Where(p => p.MasterDrugId.HasValue).Select(p => p.MasterDrugId!.Value).Distinct().ToList();
        var officialPrices = await masterDrugs.GetOfficialPricesAsync(masterIds, cancellationToken);

        var results = new List<ProductQuickPickDto>(products.Count);
        foreach (var p in products)
        {
            var units = p.Units
                .OrderByDescending(u => u.Factor)
                .Select(u => new ProductUnitInfo(u.Id, u.Name, u.Factor, u.IsBase, u.IsSellable, u.IsPurchasable))
                .ToList();

            int priceFactor = units.FirstOrDefault(u => u.Id == p.PriceUnitId)?.Factor
                ?? (units.Count > 0 ? units[0].Factor : 1);

            decimal? officialPrice = p.MasterDrugId is { } mid && officialPrices.TryGetValue(mid, out decimal op)
                ? op
                : null;

            Guid? matchedUnitId = barcodeMatch?.ProductId == p.Id ? barcodeMatch.UnitId : p.PriceUnitId;

            results.Add(new ProductQuickPickDto(
                p.Id,
                p.Code,
                p.NameAr,
                p.NameEn,
                p.TrackExpiry,
                p.TaxRate,
                p.PriceUnitId,
                priceFactor,
                officialPrice,
                matchedUnitId,
                units));
        }

        return results;
    }
}
