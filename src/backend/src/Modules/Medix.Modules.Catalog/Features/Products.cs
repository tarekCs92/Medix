using FluentValidation;
using Medix.Modules.Catalog.Domain;
using Medix.Modules.Catalog.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Catalog.Features;

public sealed record ProductUnitDto(
    Guid Id,
    string Name,
    int Factor,
    bool IsBase,
    bool IsSellable,
    bool IsPurchasable,
    int Sort);

public sealed record ProductBarcodeDto(
    Guid Id,
    Guid UnitId,
    string UnitName,
    int UnitFactor,
    string Barcode);

public sealed record ProductListItemDto(
    Guid Id,
    Guid? MasterDrugId,
    string Code,
    string NameAr,
    string NameEn,
    string? GenericName,
    string? Manufacturer,
    Guid? CategoryId,
    string? CategoryNameAr,
    string ProductType,
    bool RequiresPrescription,
    bool IsActive,
    string? PrimaryBarcode,
    int UnitsCount);

public sealed record ProductDetailDto(
    Guid Id,
    Guid? MasterDrugId,
    string Code,
    string NameAr,
    string NameEn,
    string? GenericName,
    string? Manufacturer,
    Guid? CategoryId,
    string? CategoryNameAr,
    string ProductType,
    bool RequiresPrescription,
    bool TrackExpiry,
    decimal TaxRate,
    Guid PriceUnitId,
    Guid DefaultSaleUnitId,
    int ReorderLevelBase,
    bool IsActive,
    IReadOnlyList<ProductUnitDto> Units,
    IReadOnlyList<ProductBarcodeDto> Barcodes,
    DateTimeOffset UpdatedAt,
    string? TherapeuticClass = null,
    bool IsReturnable = true);

public sealed record BarcodeLookupDto(
    Guid ProductId,
    string Code,
    string NameAr,
    string NameEn,
    Guid UnitId,
    string UnitName,
    int UnitFactor,
    string Barcode,
    bool IsActive);

public sealed record ProductUnitInput(
    string Name,
    int Factor,
    bool IsBase = false,
    bool IsSellable = true,
    bool IsPurchasable = true,
    int Sort = 0);

public sealed record ProductBarcodeInput(string Barcode, int UnitFactor = 1);

public sealed record CreateProductRequest(
    string Code,
    string? NameAr,
    string? NameEn,
    string? GenericName,
    string? Manufacturer,
    Guid? CategoryId,
    string ProductType,
    bool RequiresPrescription,
    bool TrackExpiry,
    decimal TaxRate,
    int ReorderLevelBase,
    int? PriceUnitFactor,
    int? DefaultSaleUnitFactor,
    bool IsActive,
    IReadOnlyList<ProductUnitInput> Units,
    IReadOnlyList<ProductBarcodeInput>? Barcodes,
    string? TherapeuticClass = null,
    bool IsReturnable = true);

public sealed record UpdateProductRequest(
    string? NameAr,
    string? NameEn,
    string? GenericName,
    string? Manufacturer,
    Guid? CategoryId,
    string ProductType,
    bool RequiresPrescription,
    bool TrackExpiry,
    decimal TaxRate,
    int ReorderLevelBase,
    int? PriceUnitFactor,
    int? DefaultSaleUnitFactor,
    bool IsActive,
    IReadOnlyList<ProductUnitInput> Units,
    IReadOnlyList<ProductBarcodeInput>? Barcodes,
    string? TherapeuticClass = null,
    bool IsReturnable = true);

internal static class ProductMapping
{
    public static ProductDetailDto ToDetail(Product p, string? categoryName)
    {
        var units = p.Units
            .OrderByDescending(u => u.Factor)
            .ThenBy(u => u.Sort)
            .Select(u => new ProductUnitDto(u.Id, u.Name, u.Factor, u.IsBase, u.IsSellable, u.IsPurchasable, u.Sort))
            .ToList();

        var unitMap = p.Units.ToDictionary(u => u.Id);
        var barcodes = p.Barcodes
            .Select(b =>
            {
                unitMap.TryGetValue(b.UnitId, out var u);
                return new ProductBarcodeDto(b.Id, b.UnitId, u?.Name ?? "", u?.Factor ?? 1, b.Barcode);
            })
            .OrderByDescending(b => b.UnitFactor)
            .ThenBy(b => b.Barcode)
            .ToList();

        return new ProductDetailDto(
            p.Id, p.MasterDrugId, p.Code, p.NameAr, p.NameEn, p.GenericName, p.Manufacturer,
            p.CategoryId, categoryName, p.ProductType, p.RequiresPrescription, p.TrackExpiry,
            p.TaxRate, p.PriceUnitId, p.DefaultSaleUnitId, p.ReorderLevelBase, p.IsActive,
            units, barcodes, p.UpdatedAt, p.TherapeuticClass, p.IsReturnable);
    }

    public static string? ValidateUnits(IReadOnlyList<ProductUnitInput>? units)
    {
        if (units is null || units.Count == 0)
        {
            return "لازم تضيف وحدة واحدة على الأقل";
        }

        var factors = new HashSet<int>();
        int baseCount = 0;
        foreach (var u in units)
        {
            if (string.IsNullOrWhiteSpace(u.Name))
            {
                return "اسم الوحدة مطلوب";
            }

            if (u.Factor < 1)
            {
                return "معامل الوحدة لازم يكون 1 أو أكبر";
            }

            if (!factors.Add(u.Factor))
            {
                return $"معامل الوحدة ({u.Factor}) متكرر";
            }

            if (u.Factor == 1)
            {
                baseCount++;
            }
        }

        if (baseCount != 1)
        {
            return "لازم يكون في وحدة أساسية واحدة بالظبط معاملها = 1";
        }

        return null;
    }

    public static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class CreateProductValidator : AbstractValidator<CreateProductRequest>
{
    public CreateProductValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.NameAr) || !string.IsNullOrWhiteSpace(x.NameEn))
            .WithMessage("اكتب اسم الصنف بالعربي أو بالإنجليزي على الأقل");
        RuleFor(x => x.NameAr).MaximumLength(200);
        RuleFor(x => x.NameEn).MaximumLength(200);
        RuleFor(x => x.GenericName).MaximumLength(300);
        RuleFor(x => x.Manufacturer).MaximumLength(200);
        RuleFor(x => x.ProductType).Must(ProductTypes.IsValid).WithMessage("نوع الصنف غير صحيح");
        RuleFor(x => x.TaxRate).InclusiveBetween(0, 100);
        RuleFor(x => x.ReorderLevelBase).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Units).Custom((units, ctx) =>
        {
            if (ProductMapping.ValidateUnits(units) is { } err)
            {
                ctx.AddFailure(err);
            }
        });
    }
}

public sealed class UpdateProductValidator : AbstractValidator<UpdateProductRequest>
{
    public UpdateProductValidator()
    {
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.NameAr) || !string.IsNullOrWhiteSpace(x.NameEn))
            .WithMessage("اكتب اسم الصنف بالعربي أو بالإنجليزي على الأقل");
        RuleFor(x => x.NameAr).MaximumLength(200);
        RuleFor(x => x.NameEn).MaximumLength(200);
        RuleFor(x => x.GenericName).MaximumLength(300);
        RuleFor(x => x.Manufacturer).MaximumLength(200);
        RuleFor(x => x.ProductType).Must(ProductTypes.IsValid).WithMessage("نوع الصنف غير صحيح");
        RuleFor(x => x.TaxRate).InclusiveBetween(0, 100);
        RuleFor(x => x.ReorderLevelBase).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Units).Custom((units, ctx) =>
        {
            if (ProductMapping.ValidateUnits(units) is { } err)
            {
                ctx.AddFailure(err);
            }
        });
    }
}

public sealed class SearchProductsHandler(CatalogDbContext db)
{
    public async Task<PagedResult<ProductListItemDto>> Handle(
        string? search,
        Guid? categoryId,
        string? productType,
        bool? activeOnly,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.Products.AsNoTracking();

        if (categoryId is { } cid && cid != Guid.Empty)
        {
            query = query.Where(p => p.CategoryId == cid);
        }

        if (!string.IsNullOrWhiteSpace(productType) && ProductTypes.IsValid(productType))
        {
            string type = ProductTypes.Normalize(productType);
            query = query.Where(p => p.ProductType == type);
        }

        if (activeOnly == true)
        {
            query = query.Where(p => p.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string trimmed = search.Trim();
            string norm = ArabicText.Normalize(trimmed);
            query = query.Where(p =>
                p.SearchText.Contains(norm) || p.Barcodes.Any(b => b.Barcode == trimmed));
        }

        int total = await query.CountAsync(ct);

        var items = await query
            .OrderBy(p => p.NameAr)
            .ThenBy(p => p.NameEn)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new ProductListItemDto(
                p.Id,
                p.MasterDrugId,
                p.Code,
                p.NameAr,
                p.NameEn,
                p.GenericName,
                p.Manufacturer,
                p.CategoryId,
                db.Categories.Where(c => c.Id == p.CategoryId).Select(c => c.NameAr).FirstOrDefault(),
                p.ProductType,
                p.RequiresPrescription,
                p.IsActive,
                p.Barcodes.OrderBy(b => b.Barcode).Select(b => b.Barcode).FirstOrDefault(),
                p.Units.Count))
            .ToListAsync(ct);

        return new PagedResult<ProductListItemDto>(items, total, page, pageSize);
    }
}

public sealed class LookupByBarcodeHandler(CatalogDbContext db)
{
    public async Task<Result<BarcodeLookupDto>> Handle(string barcode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return Error.Validation("catalog.invalid_barcode", "الباركود مطلوب");
        }

        string normalized = ProductBarcode.NormalizeBarcode(barcode);
        var match = await (
            from b in db.ProductBarcodes.AsNoTracking()
            join p in db.Products.AsNoTracking() on b.ProductId equals p.Id
            join u in db.ProductUnits.AsNoTracking() on b.UnitId equals u.Id
            where b.Barcode == normalized
            select new BarcodeLookupDto(
                p.Id, p.Code, p.NameAr, p.NameEn, u.Id, u.Name, u.Factor, b.Barcode, p.IsActive))
            .FirstOrDefaultAsync(ct);

        return match is null
            ? Error.NotFound("catalog.barcode_not_found", "مفيش صنف بالباركود ده")
            : match;
    }
}

public sealed class GetProductHandler(CatalogDbContext db)
{
    public async Task<Result<ProductDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking()
            .Include(p => p.Units)
            .Include(p => p.Barcodes)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (product is null)
        {
            return Error.NotFound("catalog.product_not_found", "الصنف غير موجود");
        }

        string? catName = product.CategoryId is { } cid
            ? await db.Categories.AsNoTracking().Where(c => c.Id == cid).Select(c => c.NameAr).FirstOrDefaultAsync(ct)
            : null;

        return ProductMapping.ToDetail(product, catName);
    }
}

public sealed class CreateProductHandler(CatalogDbContext db)
{
    public async Task<Result<ProductDetailDto>> Handle(CreateProductRequest request, CancellationToken ct)
    {
        string code = Product.NormalizeCode(request.Code);
        if (await db.Products.AnyAsync(p => p.Code == code, ct))
        {
            return Error.Conflict("catalog.product_code_exists", "كود الصنف مستخدم قبل كده");
        }

        if (request.CategoryId is { } cid && !await db.Categories.AnyAsync(c => c.Id == cid, ct))
        {
            return Error.Validation("catalog.invalid_category", "التصنيف غير موجود");
        }

        var normalizedBarcodes = NormalizeBarcodes(request.Barcodes, request.Units, out string? barcodeError);
        if (barcodeError is not null)
        {
            return Error.Validation("catalog.invalid_barcode", barcodeError);
        }

        if (normalizedBarcodes.Count > 0)
        {
            var codes = normalizedBarcodes.Select(b => b.Barcode).ToList();
            string? conflict = await db.ProductBarcodes.AsNoTracking()
                .Where(b => codes.Contains(b.Barcode))
                .Select(b => b.Barcode)
                .FirstOrDefaultAsync(ct);
            if (conflict is not null)
            {
                return Error.Conflict("catalog.barcode_exists", $"الباركود {conflict} مربوط بصنف تاني");
            }
        }

        var product = new Product
        {
            Code = code,
            NameAr = request.NameAr?.Trim() ?? string.Empty,
            NameEn = request.NameEn?.Trim() ?? string.Empty,
            GenericName = ProductMapping.Clean(request.GenericName),
            TherapeuticClass = ProductMapping.Clean(request.TherapeuticClass),
            Manufacturer = ProductMapping.Clean(request.Manufacturer),
            CategoryId = request.CategoryId,
            ProductType = ProductTypes.Normalize(request.ProductType),
            RequiresPrescription = request.RequiresPrescription,
            TrackExpiry = request.TrackExpiry,
            IsReturnable = request.IsReturnable,
            TaxRate = request.TaxRate,
            ReorderLevelBase = request.ReorderLevelBase,
            IsActive = request.IsActive,
        };
        product.RebuildSearchText();

        var unitByFactor = new Dictionary<int, ProductUnit>();
        int sort = 0;
        foreach (var u in request.Units.OrderByDescending(x => x.Factor))
        {
            var entity = new ProductUnit
            {
                ProductId = product.Id,
                Name = u.Name.Trim(),
                Factor = u.Factor,
                IsBase = u.Factor == 1,
                IsSellable = u.IsSellable,
                IsPurchasable = u.IsPurchasable,
                Sort = u.Sort > 0 ? u.Sort : sort++,
            };
            product.Units.Add(entity);
            unitByFactor[u.Factor] = entity;
        }

        int maxFactor = unitByFactor.Keys.Max();
        int priceFactor = request.PriceUnitFactor is { } pf && unitByFactor.ContainsKey(pf) ? pf : maxFactor;
        int saleFactor = request.DefaultSaleUnitFactor is { } sf && unitByFactor.ContainsKey(sf) ? sf : priceFactor;
        product.PriceUnitId = unitByFactor[priceFactor].Id;
        product.DefaultSaleUnitId = unitByFactor[saleFactor].Id;

        foreach (var b in normalizedBarcodes)
        {
            product.Barcodes.Add(new ProductBarcode
            {
                ProductId = product.Id,
                UnitId = unitByFactor[b.UnitFactor].Id,
                Barcode = b.Barcode,
            });
        }

        db.Products.Add(product);
        await db.SaveChangesAsync(ct);

        string? catName = product.CategoryId is { } catId
            ? await db.Categories.AsNoTracking().Where(c => c.Id == catId).Select(c => c.NameAr).FirstOrDefaultAsync(ct)
            : null;
        return ProductMapping.ToDetail(product, catName);
    }

    internal static List<(string Barcode, int UnitFactor)> NormalizeBarcodes(
        IReadOnlyList<ProductBarcodeInput>? input,
        IReadOnlyList<ProductUnitInput> units,
        out string? error)
    {
        error = null;
        if (input is null || input.Count == 0)
        {
            return [];
        }

        var validFactors = units.Select(u => u.Factor).ToHashSet();
        int maxFactor = units.Max(u => u.Factor);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<(string, int)>();

        foreach (var b in input)
        {
            if (string.IsNullOrWhiteSpace(b.Barcode))
            {
                continue;
            }

            string code = ProductBarcode.NormalizeBarcode(b.Barcode);
            if (!seen.Add(code))
            {
                error = $"الباركود {code} متكرر";
                return [];
            }

            int factor = b.UnitFactor < 1 ? maxFactor : b.UnitFactor;
            if (!validFactors.Contains(factor))
            {
                error = $"معامل وحدة الباركود ({factor}) مش موجود ضمن وحدات الصنف";
                return [];
            }

            list.Add((code, factor));
        }

        return list;
    }
}

public sealed class UpdateProductHandler(CatalogDbContext db)
{
    public async Task<Result<ProductDetailDto>> Handle(Guid id, UpdateProductRequest request, CancellationToken ct)
    {
        var product = await db.Products
            .Include(p => p.Units)
            .Include(p => p.Barcodes)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (product is null)
        {
            return Error.NotFound("catalog.product_not_found", "الصنف غير موجود");
        }

        if (request.CategoryId is { } cid && !await db.Categories.AnyAsync(c => c.Id == cid, ct))
        {
            return Error.Validation("catalog.invalid_category", "التصنيف غير موجود");
        }

        var normalizedBarcodes = CreateProductHandler.NormalizeBarcodes(request.Barcodes, request.Units, out string? barcodeError);
        if (barcodeError is not null)
        {
            return Error.Validation("catalog.invalid_barcode", barcodeError);
        }

        if (normalizedBarcodes.Count > 0)
        {
            var codes = normalizedBarcodes.Select(b => b.Barcode).ToList();
            string? conflict = await db.ProductBarcodes.AsNoTracking()
                .Where(b => b.ProductId != id && codes.Contains(b.Barcode))
                .Select(b => b.Barcode)
                .FirstOrDefaultAsync(ct);
            if (conflict is not null)
            {
                return Error.Conflict("catalog.barcode_exists", $"الباركود {conflict} مربوط بصنف تاني");
            }
        }

        product.NameAr = request.NameAr?.Trim() ?? string.Empty;
        product.NameEn = request.NameEn?.Trim() ?? string.Empty;
        product.GenericName = ProductMapping.Clean(request.GenericName);
        product.TherapeuticClass = ProductMapping.Clean(request.TherapeuticClass);
        product.Manufacturer = ProductMapping.Clean(request.Manufacturer);
        product.CategoryId = request.CategoryId;
        product.ProductType = ProductTypes.Normalize(request.ProductType);
        product.RequiresPrescription = request.RequiresPrescription;
        product.TrackExpiry = request.TrackExpiry;
        product.IsReturnable = request.IsReturnable;
        product.TaxRate = request.TaxRate;
        product.ReorderLevelBase = request.ReorderLevelBase;
        product.IsActive = request.IsActive;
        product.RebuildSearchText();

        // Sync units by factor (preserves existing unit IDs for stable references).
        var unitByFactor = product.Units.ToDictionary(u => u.Factor);
        var desiredFactors = request.Units.Select(u => u.Factor).ToHashSet();

        foreach (var existing in product.Units.Where(u => !desiredFactors.Contains(u.Factor)).ToList())
        {
            // Remove barcodes linked to deleted unit first so FK NoAction never fails.
            foreach (var b in product.Barcodes.Where(x => x.UnitId == existing.Id).ToList())
            {
                db.ProductBarcodes.Remove(b);
                product.Barcodes.Remove(b);
            }

            db.ProductUnits.Remove(existing);
            product.Units.Remove(existing);
            unitByFactor.Remove(existing.Factor);
        }

        int sort = 0;
        foreach (var u in request.Units.OrderByDescending(x => x.Factor))
        {
            if (unitByFactor.TryGetValue(u.Factor, out var existing))
            {
                existing.Name = u.Name.Trim();
                existing.IsBase = u.Factor == 1;
                existing.IsSellable = u.IsSellable;
                existing.IsPurchasable = u.IsPurchasable;
                existing.Sort = u.Sort > 0 ? u.Sort : sort++;
            }
            else
            {
                var added = new ProductUnit
                {
                    ProductId = product.Id,
                    Name = u.Name.Trim(),
                    Factor = u.Factor,
                    IsBase = u.Factor == 1,
                    IsSellable = u.IsSellable,
                    IsPurchasable = u.IsPurchasable,
                    Sort = u.Sort > 0 ? u.Sort : sort++,
                };
                product.Units.Add(added);
                unitByFactor[u.Factor] = added;
            }
        }

        int maxFactor = unitByFactor.Keys.Max();
        int priceFactor = request.PriceUnitFactor is { } pf && unitByFactor.ContainsKey(pf) ? pf : maxFactor;
        int saleFactor = request.DefaultSaleUnitFactor is { } sf && unitByFactor.ContainsKey(sf) ? sf : priceFactor;
        product.PriceUnitId = unitByFactor[priceFactor].Id;
        product.DefaultSaleUnitId = unitByFactor[saleFactor].Id;

        var desiredBarcodes = normalizedBarcodes.ToDictionary(b => b.Barcode, b => unitByFactor[b.UnitFactor].Id, StringComparer.Ordinal);
        foreach (var existing in product.Barcodes.ToList())
        {
            if (desiredBarcodes.TryGetValue(existing.Barcode, out var newUnitId))
            {
                existing.UnitId = newUnitId;
                desiredBarcodes.Remove(existing.Barcode);
            }
            else
            {
                db.ProductBarcodes.Remove(existing);
            }
        }

        foreach (var (code, unitId) in desiredBarcodes)
        {
            product.Barcodes.Add(new ProductBarcode
            {
                ProductId = product.Id,
                UnitId = unitId,
                Barcode = code,
            });
        }

        await db.SaveChangesAsync(ct);

        string? catName = product.CategoryId is { } catId
            ? await db.Categories.AsNoTracking().Where(c => c.Id == catId).Select(c => c.NameAr).FirstOrDefaultAsync(ct)
            : null;
        return ProductMapping.ToDetail(product, catName);
    }
}

public sealed class DeleteProductHandler(CatalogDbContext db)
{
    public async Task<Result> Handle(Guid id, CancellationToken ct)
    {
        var product = await db.Products
            .Include(p => p.Units)
            .Include(p => p.Barcodes)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (product is null)
        {
            return Error.NotFound("catalog.product_not_found", "الصنف غير موجود");
        }

        // Soft-delete children too so their barcodes/codes are freed for reuse.
        foreach (var b in product.Barcodes)
        {
            db.ProductBarcodes.Remove(b);
        }

        foreach (var u in product.Units)
        {
            db.ProductUnits.Remove(u);
        }

        db.Products.Remove(product);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
