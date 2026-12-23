using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Catalog.Domain;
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

        var categoryNames = await LoadCategoryNamesAsync(products, cancellationToken);
        return products.ToDictionary(p => p.Id, p => MapInfo(p, categoryNames));
    }

    public async Task<IReadOnlyDictionary<string, ProductCatalogInfo>> GetProductsByCodesAsync(
        IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken)
    {
        if (codes.Count == 0)
        {
            return new Dictionary<string, ProductCatalogInfo>(StringComparer.OrdinalIgnoreCase);
        }

        await sqlSession.EnlistAsync(db, cancellationToken);

        var normalized = codes.Select(Product.NormalizeCode).Distinct().ToList();
        var products = await db.Products.AsNoTracking()
            .Include(p => p.Units)
            .Where(p => normalized.Contains(p.Code))
            .ToListAsync(cancellationToken);

        var categoryNames = await LoadCategoryNamesAsync(products, cancellationToken);
        var dict = new Dictionary<string, ProductCatalogInfo>(products.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var p in products)
        {
            dict[p.Code] = MapInfo(p, categoryNames);
        }

        return dict;
    }

    public async Task<IReadOnlyDictionary<string, BarcodeMatch>> FindByBarcodesAsync(
        IReadOnlyCollection<string> barcodes,
        CancellationToken cancellationToken)
    {
        if (barcodes.Count == 0)
        {
            return new Dictionary<string, BarcodeMatch>();
        }

        var rows = await (
            from b in db.ProductBarcodes.AsNoTracking()
            join p in db.Products.AsNoTracking() on b.ProductId equals p.Id
            where p.IsActive && barcodes.Contains(b.Barcode)
            select new { b.Barcode, b.ProductId, b.UnitId })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.Barcode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => new BarcodeMatch(g.First().ProductId, g.First().UnitId), StringComparer.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetPrimaryBarcodesAsync(
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken)
    {
        if (productIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var rows = await (
            from b in db.ProductBarcodes.AsNoTracking()
            join p in db.Products.AsNoTracking() on b.ProductId equals p.Id
            where productIds.Contains(b.ProductId)
            select new { b.ProductId, b.Barcode, IsPriceUnit = b.UnitId == p.PriceUnitId })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.ProductId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.IsPriceUnit).ThenBy(x => x.Barcode).First().Barcode);
    }

    public async Task<IReadOnlyList<ProductCatalogInfo>> ListActiveProductsAsync(
        Guid? categoryId,
        CancellationToken cancellationToken)
    {
        await sqlSession.EnlistAsync(db, cancellationToken);

        var query = db.Products.AsNoTracking().Include(p => p.Units).Where(p => p.IsActive);
        if (categoryId is { } cid && cid != Guid.Empty)
        {
            query = query.Where(p => p.CategoryId == cid);
        }

        var products = await query.OrderBy(p => p.NameAr).ThenBy(p => p.NameEn).ToListAsync(cancellationToken);
        var categoryNames = await LoadCategoryNamesAsync(products, cancellationToken);
        return products.Select(p => MapInfo(p, categoryNames)).ToList();
    }

    public async Task<IReadOnlyList<ProductCatalogInfo>> ListActiveForAlternativesAsync(
        CancellationToken cancellationToken)
    {
        var products = await db.Products.AsNoTracking()
            .Include(p => p.Units)
            .Where(p => p.IsActive)
            .OrderBy(p => p.NameAr)
            .ThenBy(p => p.NameEn)
            .ToListAsync(cancellationToken);

        var masterIds = products.Where(p => p.MasterDrugId.HasValue).Select(p => p.MasterDrugId!.Value).Distinct().ToList();
        var officialPrices = await masterDrugs.GetOfficialPricesAsync(masterIds, cancellationToken);
        var categoryNames = await LoadCategoryNamesAsync(products, cancellationToken);

        return products.Select(p =>
        {
            var info = MapInfo(p, categoryNames);
            decimal? official = p.MasterDrugId is { } mid && officialPrices.TryGetValue(mid, out decimal op) ? op : null;
            return info with { OfficialPrice = official };
        }).ToList();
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

        List<Product> products;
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
                .OrderByDescending(p => p.Code == trimmed)
                .ThenByDescending(p => p.NameAr.StartsWith(trimmed) || p.NameEn.StartsWith(trimmed))
                .ThenBy(p => p.NameAr)
                .Take(limit)
                .ToListAsync(cancellationToken);
        }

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
                p.Id, p.Code, p.NameAr, p.NameEn, p.TrackExpiry, p.TaxRate,
                p.PriceUnitId, priceFactor, officialPrice, matchedUnitId, units,
                barcodeMatch is not null || string.Equals(p.Code, trimmed, StringComparison.OrdinalIgnoreCase)));
        }

        return results;
    }

    public async Task RecordAlternativeSearchAsync(
        Guid productId,
        CancellationToken cancellationToken)
    {
        if (productId == Guid.Empty)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        await db.Products
            .Where(p => p.Id == productId && p.IsActive)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(p => p.AlternativeSearchCount, p => p.AlternativeSearchCount + 1)
                    .SetProperty(p => p.LastAlternativeSearchedAt, now),
                cancellationToken);
    }

    private async Task<Dictionary<Guid, string>> LoadCategoryNamesAsync(List<Product> products, CancellationToken ct)
    {
        var catIds = products.Where(p => p.CategoryId.HasValue).Select(p => p.CategoryId!.Value).Distinct().ToList();
        return catIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Categories.AsNoTracking()
                .Where(c => catIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.NameAr, ct);
    }

    private static ProductCatalogInfo MapInfo(Product p, IReadOnlyDictionary<Guid, string> categoryNames)
    {
        var units = p.Units
            .OrderByDescending(u => u.Factor)
            .Select(u => new ProductUnitInfo(u.Id, u.Name, u.Factor, u.IsBase, u.IsSellable, u.IsPurchasable))
            .ToList();

        int priceFactor = units.FirstOrDefault(u => u.Id == p.PriceUnitId)?.Factor
            ?? (units.Count > 0 ? units[0].Factor : 1);

        string? catName = p.CategoryId is { } cid && categoryNames.TryGetValue(cid, out string? n) ? n : null;

        return new ProductCatalogInfo(
            p.Id, p.Code, p.NameAr, p.NameEn, p.MasterDrugId, p.TrackExpiry, p.TaxRate,
            p.PriceUnitId, priceFactor, null, units,
            p.CategoryId, catName, p.ReorderLevelBase, p.IsActive, p.GenericName, p.TherapeuticClass,
            p.AlternativeSearchCount, p.LastAlternativeSearchedAt, p.IsReturnable);
    }
}
