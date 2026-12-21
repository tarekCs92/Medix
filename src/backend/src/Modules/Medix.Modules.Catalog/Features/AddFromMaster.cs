using FluentValidation;
using Medix.Modules.Catalog.Domain;
using Medix.Modules.Catalog.Infrastructure;
using Medix.Modules.Platform.Contracts;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Catalog.Features;

public sealed record MasterDrugSearchResultDto(
    Guid Id,
    string Code,
    string TradeNameAr,
    string TradeNameEn,
    string GenericName,
    string? Strength,
    string? Manufacturer,
    string? PackDescription,
    decimal OfficialPrice,
    string ProductType,
    bool RequiresPrescription,
    IReadOnlyList<UnitTemplateItem> Units,
    IReadOnlyList<MasterDrugBarcodeInfo> Barcodes,
    bool AlreadyInCatalog);

public sealed record AddFromMasterRequest(
    Guid MasterDrugId,
    string? Code = null,
    Guid? CategoryId = null,
    decimal TaxRate = 0m,
    int ReorderLevelBase = 0);

public sealed class AddFromMasterValidator : AbstractValidator<AddFromMasterRequest>
{
    public AddFromMasterValidator()
    {
        RuleFor(x => x.MasterDrugId).NotEmpty();
        RuleFor(x => x.Code).MaximumLength(64);
        RuleFor(x => x.TaxRate).InclusiveBetween(0, 100);
        RuleFor(x => x.ReorderLevelBase).GreaterThanOrEqualTo(0);
    }
}

public sealed class SearchMasterDrugsForPharmacyHandler(IMasterDrugCatalog masterDrugs, CatalogDbContext db)
{
    public async Task<IReadOnlyList<MasterDrugSearchResultDto>> Handle(
        string? query,
        string? barcode,
        int limit,
        CancellationToken ct)
    {
        var items = await masterDrugs.SearchAsync(query, barcode, limit, ct);
        if (items.Count == 0)
        {
            return [];
        }

        var ids = items.Select(i => i.Id).ToList();
        var addedIds = (await db.Products.AsNoTracking()
            .Where(p => p.MasterDrugId != null && ids.Contains(p.MasterDrugId.Value))
            .Select(p => p.MasterDrugId!.Value)
            .ToListAsync(ct))
            .ToHashSet();

        return items.Select(m => new MasterDrugSearchResultDto(
            m.Id, m.Code, m.TradeNameAr, m.TradeNameEn, m.GenericName, m.Strength,
            m.Manufacturer, m.PackDescription, m.OfficialPrice, m.ProductType,
            m.RequiresPrescription, m.Units, m.Barcodes, addedIds.Contains(m.Id))).ToList();
    }
}

public sealed class AddProductFromMasterHandler(IMasterDrugCatalog masterDrugs, CatalogDbContext db)
{
    public async Task<Result<ProductDetailDto>> Handle(AddFromMasterRequest request, CancellationToken ct)
    {
        var master = await masterDrugs.GetByIdAsync(request.MasterDrugId, ct);
        if (master is null)
        {
            return Error.NotFound("catalog.master_drug_not_found", "الدواء غير موجود في القاعدة المركزية");
        }

        if (await db.Products.AnyAsync(p => p.MasterDrugId == master.Id, ct))
        {
            return Error.Conflict("catalog.master_drug_already_added", "الصنف ده مضاف بالفعل في الصيدلية");
        }

        if (request.CategoryId is { } cid && !await db.Categories.AnyAsync(c => c.Id == cid, ct))
        {
            return Error.Validation("catalog.invalid_category", "التصنيف غير موجود");
        }

        string code = Product.NormalizeCode(string.IsNullOrWhiteSpace(request.Code) ? master.Code : request.Code);
        if (await db.Products.AnyAsync(p => p.Code == code, ct))
        {
            return Error.Conflict("catalog.product_code_exists", $"كود الصنف ({code}) مستخدم قبل كده، اختار كود مختلف");
        }

        var product = new Product
        {
            MasterDrugId = master.Id,
            Code = code,
            NameAr = master.TradeNameAr,
            NameEn = master.TradeNameEn,
            GenericName = master.GenericName,
            TherapeuticClass = master.TherapeuticClass,
            Manufacturer = master.Manufacturer,
            CategoryId = request.CategoryId,
            ProductType = master.ProductType,
            RequiresPrescription = master.RequiresPrescription,
            TrackExpiry = master.ProductType is ProductTypes.Drug or ProductTypes.Supplement or ProductTypes.Cosmetic,
            TaxRate = request.TaxRate,
            ReorderLevelBase = request.ReorderLevelBase,
            IsActive = true,
        };
        product.RebuildSearchText();

        var orderedUnits = master.Units.Count > 0 ? master.Units : UnitTemplateHelper.Default;
        var unitByFactor = new Dictionary<int, ProductUnit>();
        int sort = 0;
        foreach (var u in orderedUnits.OrderByDescending(x => x.Factor))
        {
            var unit = new ProductUnit
            {
                ProductId = product.Id,
                Name = u.Name,
                Factor = u.Factor,
                IsBase = u.Factor == 1,
                IsSellable = true,
                IsPurchasable = true,
                Sort = sort++,
            };
            product.Units.Add(unit);
            unitByFactor[u.Factor] = unit;
        }

        int maxFactor = unitByFactor.Keys.Max();
        product.PriceUnitId = unitByFactor[maxFactor].Id;
        product.DefaultSaleUnitId = unitByFactor[maxFactor].Id;

        if (master.Barcodes.Count > 0)
        {
            var candidateCodes = master.Barcodes.Select(b => b.Barcode).ToList();
            var existingBarcodes = (await db.ProductBarcodes.AsNoTracking()
                .Where(b => candidateCodes.Contains(b.Barcode))
                .Select(b => b.Barcode)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);

            foreach (var b in master.Barcodes)
            {
                if (existingBarcodes.Contains(b.Barcode))
                {
                    continue;
                }

                var unit = unitByFactor.TryGetValue(b.UnitFactor, out var matched)
                    ? matched
                    : unitByFactor[maxFactor];

                product.Barcodes.Add(new ProductBarcode
                {
                    ProductId = product.Id,
                    UnitId = unit.Id,
                    Barcode = b.Barcode,
                });
            }
        }

        db.Products.Add(product);
        await db.SaveChangesAsync(ct);

        string? catName = product.CategoryId is { } catId
            ? await db.Categories.AsNoTracking().Where(c => c.Id == catId).Select(c => c.NameAr).FirstOrDefaultAsync(ct)
            : null;
        return ProductMapping.ToDetail(product, catName);
    }
}
