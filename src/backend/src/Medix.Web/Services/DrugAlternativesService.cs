using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Catalog.Domain;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Platform.Contracts;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Features;

namespace Medix.Web.Services;

public static class AlternativeMatchKinds
{
    public const string ExactGeneric = "exact_generic";
    public const string TherapeuticAlternative = "therapeutic_alternative";
}

public sealed record AlternativeItemDto(
    Guid? ProductId,
    Guid? MasterDrugId,
    string Code,
    string NameAr,
    string NameEn,
    string? GenericName,
    string? TherapeuticClass,
    string MatchKind,
    bool InPharmacyCatalog,
    int TotalSellableBase,
    decimal? SellPrice,
    string? DefaultUnitName,
    Guid? DefaultUnitId,
    DateOnly? NearestExpiry,
    bool HasNearExpiry,
    decimal TaxRate,
    IReadOnlyList<PosUnitOptionDto> Units);

public sealed record DrugAlternativesResponse(
    string Query,
    string SourceKind,
    Guid? SourceProductId,
    string? SourceNameAr,
    string? SourceNameEn,
    string? ActiveIngredient,
    string? TherapeuticClass,
    int? SourceStockBase,
    bool UsedOnlineLookup,
    bool OnlineAvailable,
    string? Notice,
    IReadOnlyList<AlternativeItemDto> ExactGenerics,
    IReadOnlyList<AlternativeItemDto> TherapeuticAlternatives,
    decimal? SourceSellPrice = null,
    string? SourceDefaultUnitName = null,
    int? SourceDefaultUnitFactor = null,
    string? SourceCode = null);

public sealed record MostSearchedDrugDto(
    Guid ProductId,
    string Code,
    string NameAr,
    string NameEn,
    string? GenericName,
    string? TherapeuticClass,
    int TotalSellableBase,
    decimal? SellPrice,
    string? DefaultUnitName,
    int DefaultUnitFactor,
    bool HasNearExpiry,
    int ExactGenericCount,
    int TherapeuticAltCount,
    int SearchCount,
    DateTimeOffset? LastSearchedAt);

public sealed record MostSearchedAlternativesDto(
    IReadOnlyList<MostSearchedDrugDto> Drugs,
    int TotalActiveProducts);

public sealed class DrugAlternativesService(
    ICatalogLookup catalog,
    IMasterDrugCatalog masterDrugs,
    IInventoryPoster inventory,
    IBranchDirectory branches,
    IOnlineDrugLookup onlineLookup)
{
    public async Task<DrugAlternativesResponse> FindAsync(
        string? query,
        Guid? productId,
        bool includeOnline,
        CancellationToken ct,
        bool recordSearch = true)
    {
        string trimmedQuery = query?.Trim() ?? string.Empty;
        if (productId is null && string.IsNullOrWhiteSpace(trimmedQuery))
        {
            return new("", "none", null, null, null, null, null, null, false, true, null, [], []);
        }

        var branch = await branches.ResolveBranchAsync(null, ct);
        int nearExpiryDays = branch?.Settings.NearExpiryDays ?? 60;
        decimal priceRounding = branch?.Settings.PriceRounding ?? 0.25m;

        // Batch-load pharmacy active products once (no N+1).
        var allProducts = await catalog.ListActiveForAlternativesAsync(ct);

        ProductCatalogInfo? sourceProduct = null;
        MasterDrugLookupDto? sourceMaster = null;
        string? activeIngredient = null;
        string? therapeuticClass = null;
        string sourceKind = "none";
        bool usedOnline = false;
        bool onlineAvailable = true;
        string? notice = null;

        if (productId is { } pid && pid != Guid.Empty)
        {
            sourceProduct = allProducts.FirstOrDefault(p => p.Id == pid);
            if (sourceProduct is not null)
            {
                sourceKind = "product";
                activeIngredient = sourceProduct.GenericName;
                therapeuticClass = sourceProduct.TherapeuticClass;
                trimmedQuery = string.IsNullOrWhiteSpace(trimmedQuery) ? sourceProduct.NameAr : trimmedQuery;
            }
        }

        if (sourceProduct is null && !string.IsNullOrWhiteSpace(trimmedQuery))
        {
            var quickHits = await catalog.QuickSearchAsync(trimmedQuery, 5, ct);
            if (quickHits.Count > 0)
            {
                sourceProduct = allProducts.FirstOrDefault(p => p.Id == quickHits[0].Id);
                if (sourceProduct is not null)
                {
                    sourceKind = "product";
                    activeIngredient = sourceProduct.GenericName;
                    therapeuticClass = sourceProduct.TherapeuticClass;
                }
            }
        }

        if (recordSearch && sourceProduct is not null)
        {
            await catalog.RecordAlternativeSearchAsync(sourceProduct.Id, ct);
        }

        if (sourceProduct is null && !string.IsNullOrWhiteSpace(trimmedQuery))
        {
            var masterHits = await masterDrugs.SearchAsync(trimmedQuery, null, 5, ct);
            if (masterHits.Count > 0)
            {
                sourceMaster = masterHits[0];
                sourceKind = "master";
                activeIngredient = sourceMaster.GenericName;
                therapeuticClass = sourceMaster.TherapeuticClass;
            }
        }

        if (string.IsNullOrWhiteSpace(activeIngredient) && !string.IsNullOrWhiteSpace(trimmedQuery) && includeOnline)
        {
            usedOnline = true;
            var online = await onlineLookup.LookupAsync(trimmedQuery, ct);
            onlineAvailable = online.OnlineAvailable;
            notice = online.Message;
            if (online.Found && online.ActiveIngredients.Count > 0)
            {
                sourceKind = "online";
                activeIngredient = string.Join(" + ", online.ActiveIngredients);
            }
        }
        else if (string.IsNullOrWhiteSpace(activeIngredient) && !string.IsNullOrWhiteSpace(trimmedQuery))
        {
            // Direct active-ingredient search (offline).
            sourceKind = "ingredient";
            activeIngredient = trimmedQuery;
        }

        // Batch-fetch stock for all active products in the branch.
        var stockMap = branch is null || allProducts.Count == 0
            ? new Dictionary<Guid, PosProductStockSummary>()
            : await inventory.GetPosStockAsync(branch.Id, allProducts.Select(p => p.Id).ToList(), nearExpiryDays, ct);

        int? sourceStockBase = null;
        decimal? sourceSellPrice = null;
        string? sourceDefaultUnitName = null;
        int? sourceDefaultUnitFactor = null;
        string? sourceCode = null;
        if (sourceProduct is not null)
        {
            stockMap.TryGetValue(sourceProduct.Id, out var srcStock);
            sourceStockBase = srcStock?.TotalSellableBase ?? 0;
            var srcMapped = MapProductItem(sourceProduct, srcStock, AlternativeMatchKinds.ExactGeneric, priceRounding);
            var srcDefaultUnit = srcMapped.Units.FirstOrDefault(u => u.UnitId == srcMapped.DefaultUnitId) ?? srcMapped.Units.FirstOrDefault();
            sourceSellPrice = srcMapped.SellPrice;
            sourceDefaultUnitName = srcMapped.DefaultUnitName;
            sourceDefaultUnitFactor = srcDefaultUnit?.Factor ?? Math.Max(1, sourceProduct.PriceUnitFactor);
            sourceCode = sourceProduct.Code;
        }
        else if (sourceMaster is not null)
        {
            var srcUnit = sourceMaster.Units.FirstOrDefault();
            sourceSellPrice = sourceMaster.OfficialPrice;
            sourceDefaultUnitName = srcUnit?.Name;
            sourceDefaultUnitFactor = srcUnit?.Factor;
            sourceCode = sourceMaster.Code;
        }

        var exactList = new List<AlternativeItemDto>();
        var therapeuticList = new List<AlternativeItemDto>();
        var addedMasterIds = new HashSet<Guid>();
        var addedProductIds = new HashSet<Guid>();

        if (sourceProduct is not null)
        {
            addedProductIds.Add(sourceProduct.Id);
            if (sourceProduct.MasterDrugId.HasValue)
            {
                addedMasterIds.Add(sourceProduct.MasterDrugId.Value);
            }
        }

        if (sourceMaster is not null)
        {
            addedMasterIds.Add(sourceMaster.Id);
        }

        foreach (var p in allProducts)
        {
            if (addedProductIds.Contains(p.Id))
            {
                continue;
            }

            bool isExact = DrugAlternativeMatcher.IsExactGenericMatch(activeIngredient, p.GenericName);
            bool isTherapeutic = !isExact && DrugAlternativeMatcher.IsTherapeuticClassMatch(therapeuticClass, p.TherapeuticClass);

            if (!isExact && !isTherapeutic)
            {
                continue;
            }

            stockMap.TryGetValue(p.Id, out var stock);
            var item = MapProductItem(p, stock, isExact ? AlternativeMatchKinds.ExactGeneric : AlternativeMatchKinds.TherapeuticAlternative, priceRounding);
            addedProductIds.Add(p.Id);
            if (p.MasterDrugId.HasValue)
            {
                addedMasterIds.Add(p.MasterDrugId.Value);
            }

            if (isExact)
            {
                exactList.Add(item);
            }
            else
            {
                therapeuticList.Add(item);
            }
        }

        // Include central MasterDrugs not yet added to pharmacy catalog so owner/pharmacist sees full market options.
        var genericTerms = DrugAlternativeMatcher.SplitIngredients(activeIngredient);
        if (genericTerms.Count > 0 || !string.IsNullOrWhiteSpace(therapeuticClass))
        {
            var masterCandidates = await masterDrugs.FindByGenericOrClassAsync(
                genericTerms,
                therapeuticClass,
                sourceMaster?.Id ?? sourceProduct?.MasterDrugId,
                50,
                ct);

            foreach (var m in masterCandidates)
            {
                if (addedMasterIds.Contains(m.Id))
                {
                    continue;
                }

                bool isExact = DrugAlternativeMatcher.IsExactGenericMatch(activeIngredient, m.GenericName);
                bool isTherapeutic = !isExact && DrugAlternativeMatcher.IsTherapeuticClassMatch(therapeuticClass, m.TherapeuticClass);
                if (!isExact && !isTherapeutic)
                {
                    continue;
                }

                var dto = new AlternativeItemDto(
                    null,
                    m.Id,
                    m.Code,
                    m.TradeNameAr,
                    m.TradeNameEn,
                    m.GenericName,
                    m.TherapeuticClass,
                    isExact ? AlternativeMatchKinds.ExactGeneric : AlternativeMatchKinds.TherapeuticAlternative,
                    InPharmacyCatalog: false,
                    TotalSellableBase: 0,
                    SellPrice: m.OfficialPrice,
                    DefaultUnitName: m.Units.FirstOrDefault()?.Name,
                    DefaultUnitId: null,
                    NearestExpiry: null,
                    HasNearExpiry: false,
                    TaxRate: 0m,
                    Units: []);

                addedMasterIds.Add(m.Id);
                if (isExact)
                {
                    exactList.Add(dto);
                }
                else
                {
                    therapeuticList.Add(dto);
                }
            }
        }

        static List<AlternativeItemDto> SortItems(List<AlternativeItemDto> list) =>
            list.OrderByDescending(i => i.TotalSellableBase > 0)
                .ThenByDescending(i => i.InPharmacyCatalog)
                .ThenByDescending(i => i.TotalSellableBase)
                .ThenBy(i => i.SellPrice ?? decimal.MaxValue)
                .ThenBy(i => i.NameAr, StringComparer.OrdinalIgnoreCase)
                .ToList();

        return new DrugAlternativesResponse(
            trimmedQuery,
            sourceKind,
            sourceProduct?.Id,
            sourceProduct?.NameAr ?? sourceMaster?.TradeNameAr,
            sourceProduct?.NameEn ?? sourceMaster?.TradeNameEn,
            activeIngredient,
            therapeuticClass,
            sourceStockBase,
            usedOnline,
            onlineAvailable,
            notice,
            SortItems(exactList),
            SortItems(therapeuticList),
            sourceSellPrice,
            sourceDefaultUnitName,
            sourceDefaultUnitFactor,
            sourceCode);
    }

    public async Task<MostSearchedAlternativesDto> GetMostSearchedOverviewAsync(int limit = 20, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 50);

        var allProducts = await catalog.ListActiveForAlternativesAsync(ct);
        if (allProducts.Count == 0)
        {
            return new([], 0);
        }

        var topSearched = allProducts
            .Where(p => p.AlternativeSearchCount > 0)
            .OrderByDescending(p => p.AlternativeSearchCount)
            .ThenByDescending(p => p.LastAlternativeSearchedAt)
            .ThenBy(p => p.NameAr, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();

        if (topSearched.Count == 0)
        {
            return new([], allProducts.Count);
        }

        var branch = await branches.ResolveBranchAsync(null, ct);
        int nearExpiryDays = branch?.Settings.NearExpiryDays ?? 60;
        decimal priceRounding = branch?.Settings.PriceRounding ?? 0.25m;

        // Batch-fetch stock only for the top searched products.
        var stockMap = branch is null
            ? new Dictionary<Guid, PosProductStockSummary>()
            : await inventory.GetPosStockAsync(branch.Id, topSearched.Select(p => p.Id).ToList(), nearExpiryDays, ct);

        // Pre-compute normalized generic & class keys across all active products (O(N)).
        var genericCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var classCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var classGenericCounts = new Dictionary<(string ClassKey, string GenericKey), int>();

        foreach (var p in allProducts)
        {
            string gKey = DrugAlternativeMatcher.CanonicalGenericKey(p.GenericName);
            string cKey = p.TherapeuticClass?.Trim().ToLowerInvariant() ?? string.Empty;

            if (gKey.Length > 0)
            {
                genericCounts[gKey] = genericCounts.GetValueOrDefault(gKey) + 1;
            }

            if (cKey.Length > 0)
            {
                classCounts[cKey] = classCounts.GetValueOrDefault(cKey) + 1;
                if (gKey.Length > 0)
                {
                    var pair = (cKey, gKey);
                    classGenericCounts[pair] = classGenericCounts.GetValueOrDefault(pair) + 1;
                }
            }
        }

        var items = new List<MostSearchedDrugDto>(topSearched.Count);
        foreach (var p in topSearched)
        {
            string gKey = DrugAlternativeMatcher.CanonicalGenericKey(p.GenericName);
            string cDisplay = p.TherapeuticClass?.Trim() ?? string.Empty;
            string cKey = cDisplay.ToLowerInvariant();

            stockMap.TryGetValue(p.Id, out var stock);
            var mapped = MapProductItem(p, stock, AlternativeMatchKinds.ExactGeneric, priceRounding);
            var defaultUnit = mapped.Units.FirstOrDefault(u => u.UnitId == mapped.DefaultUnitId) ?? mapped.Units.FirstOrDefault();

            int exactCount = gKey.Length > 0 ? Math.Max(0, genericCounts.GetValueOrDefault(gKey) - 1) : 0;
            int therapeuticCount = 0;
            if (cKey.Length > 0)
            {
                int sameClassTotal = classCounts.GetValueOrDefault(cKey);
                int sameClassSameGeneric = gKey.Length > 0
                    ? classGenericCounts.GetValueOrDefault((cKey, gKey))
                    : 1;
                therapeuticCount = Math.Max(0, sameClassTotal - sameClassSameGeneric);
            }

            items.Add(new MostSearchedDrugDto(
                p.Id,
                p.Code,
                p.NameAr,
                p.NameEn,
                p.GenericName,
                cDisplay.Length > 0 ? cDisplay : null,
                mapped.TotalSellableBase,
                mapped.SellPrice,
                mapped.DefaultUnitName,
                defaultUnit?.Factor ?? Math.Max(1, p.PriceUnitFactor),
                mapped.HasNearExpiry,
                exactCount,
                therapeuticCount,
                p.AlternativeSearchCount,
                p.LastAlternativeSearchedAt));
        }

        return new MostSearchedAlternativesDto(items, allProducts.Count);
    }

    private static AlternativeItemDto MapProductItem(
        ProductCatalogInfo p,
        PosProductStockSummary? stock,
        string matchKind,
        decimal priceRounding)
    {
        decimal basePrice = stock?.FefoSellPrice ?? p.OfficialPrice ?? 0m;
        int priceFactor = stock?.FefoPriceUnitFactor ?? Math.Max(1, p.PriceUnitFactor);

        var sellableUnits = p.Units
            .Where(u => u.IsSellable)
            .OrderByDescending(u => u.Factor)
            .Select(u => new PosUnitOptionDto(
                u.Id,
                u.Name,
                u.Factor,
                u.IsBase,
                SalesCalculator.ComputeUnitSellPrice(basePrice, priceFactor, u.Factor, priceRounding)))
            .ToList();

        if (sellableUnits.Count == 0)
        {
            sellableUnits = p.Units
                .Select(u => new PosUnitOptionDto(
                    u.Id,
                    u.Name,
                    u.Factor,
                    u.IsBase,
                    SalesCalculator.ComputeUnitSellPrice(basePrice, priceFactor, u.Factor, priceRounding)))
                .ToList();
        }

        var defaultUnit = sellableUnits.FirstOrDefault(u => u.UnitId == p.PriceUnitId) ?? sellableUnits.FirstOrDefault();

        return new AlternativeItemDto(
            p.Id,
            p.MasterDrugId,
            p.Code,
            p.NameAr,
            p.NameEn,
            p.GenericName,
            p.TherapeuticClass,
            matchKind,
            InPharmacyCatalog: true,
            TotalSellableBase: stock?.TotalSellableBase ?? 0,
            SellPrice: defaultUnit?.SellPrice,
            DefaultUnitName: defaultUnit?.Name,
            DefaultUnitId: defaultUnit?.UnitId,
            NearestExpiry: stock?.NearestExpiry,
            HasNearExpiry: stock?.HasNearExpiry ?? false,
            TaxRate: p.TaxRate,
            Units: sellableUnits);
    }
}
