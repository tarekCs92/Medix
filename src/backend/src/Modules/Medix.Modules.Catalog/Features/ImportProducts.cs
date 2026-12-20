using Medix.Infrastructure.Excel;
using Medix.Modules.Catalog.Domain;
using Medix.Modules.Catalog.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace Medix.Modules.Catalog.Features;

public static class ProductTemplateGenerator
{
    public static byte[] BuildXlsx()
    {
        var rows = new[]
        {
            new
            {
                code = "P-1001",
                name_ar = "فيتامين سي 1000 مجم",
                name_en = "Vitamin C 1000mg",
                generic_name = "Ascorbic Acid",
                manufacturer = "Local Pharma",
                category_name = "مكملات غذائية",
                product_type = "supplement",
                requires_prescription = "false",
                track_expiry = "true",
                tax_rate = 0m,
                reorder_level_base = 10,
                strip_count = 2,
                strip_units = 10,
                units_json = "",
                barcode = "6222000000001",
            },
            new
            {
                code = "P-1002",
                name_ar = "كريم مرطب للوجه",
                name_en = "Moisturizing Face Cream",
                generic_name = "",
                manufacturer = "Derma Co",
                category_name = "تجميل وعناية",
                product_type = "cosmetic",
                requires_prescription = "false",
                track_expiry = "true",
                tax_rate = 14m,
                reorder_level_base = 5,
                strip_count = 1,
                strip_units = 1,
                units_json = "",
                barcode = "6222000000002",
            },
        };

        using var ms = new MemoryStream();
        ms.SaveAs(rows, excelType: ExcelType.XLSX);
        return ms.ToArray();
    }
}

public sealed class ImportProductsHandler(CatalogDbContext db)
{
    public async Task<Result<ImportResultDto>> Handle(Stream stream, string fileName, CancellationToken ct)
    {
        if (!ExcelRowReader.TryResolveExcelType(fileName, out var excelType))
        {
            return Error.Validation("catalog.invalid_file_type", "صيغة الملف لازم تكون .xlsx أو .csv");
        }

        IReadOnlyList<Dictionary<string, string?>> rows;
        try
        {
            rows = ExcelRowReader.ReadRows(stream, excelType);
        }
        catch (Exception)
        {
            return Error.Validation("catalog.invalid_excel", "الملف غير صالح أو مش قابل للقراءة");
        }

        if (rows.Count == 0)
        {
            return Error.Validation("catalog.empty_import", "الملف فاضي ومفيهوش صفوف");
        }

        // Preload tenant's categories, products, and barcodes to avoid N+1 queries.
        var categoriesByName = await db.Categories
            .ToDictionaryAsync(c => c.NameAr.Trim(), StringComparer.OrdinalIgnoreCase, ct);

        var existingProducts = await db.Products
            .Include(p => p.Units)
            .Include(p => p.Barcodes)
            .ToDictionaryAsync(p => p.Code, StringComparer.Ordinal, ct);

        var barcodeOwner = await db.ProductBarcodes.AsNoTracking()
            .ToDictionaryAsync(b => b.Barcode, b => b.ProductId, StringComparer.Ordinal, ct);

        int created = 0, updated = 0, skipped = 0;
        var errors = new List<ImportRowError>();

        for (int i = 0; i < rows.Count; i++)
        {
            int rowNumber = i + 2;
            var row = rows[i];

            string? rawCode = ExcelRowReader.GetString(row, "code", "sku");
            string? nameAr = ExcelRowReader.GetString(row, "name_ar", "trade_name_ar");
            string? nameEn = ExcelRowReader.GetString(row, "name_en", "trade_name_en");

            if (string.IsNullOrWhiteSpace(rawCode) || (string.IsNullOrWhiteSpace(nameAr) && string.IsNullOrWhiteSpace(nameEn)))
            {
                skipped++;
                errors.Add(new ImportRowError(rowNumber, rawCode, "الكود واسم الصنف (عربي أو إنجليزي) مطلوبين"));
                continue;
            }

            string code = Product.NormalizeCode(rawCode);
            string rawType = ExcelRowReader.GetString(row, "product_type", "type") ?? ProductTypes.Drug;
            if (!ProductTypes.IsValid(rawType))
            {
                skipped++;
                errors.Add(new ImportRowError(rowNumber, code, $"نوع الصنف ({rawType}) غير صحيح"));
                continue;
            }

            decimal taxRate = ExcelRowReader.GetDecimal(row, "tax_rate", "vat") ?? 0m;
            if (taxRate is < 0 or > 100)
            {
                skipped++;
                errors.Add(new ImportRowError(rowNumber, code, "نسبة الضريبة لازم تكون بين 0 و100"));
                continue;
            }

            string? unitsJsonRaw = ExcelRowReader.GetString(row, "units_json", "units_template");
            IReadOnlyList<UnitTemplateItem> units;
            if (!string.IsNullOrWhiteSpace(unitsJsonRaw))
            {
                units = UnitTemplateHelper.Deserialize(unitsJsonRaw);
                if (UnitTemplateHelper.Validate(units) is { } unitErr)
                {
                    skipped++;
                    errors.Add(new ImportRowError(rowNumber, code, unitErr));
                    continue;
                }
            }
            else
            {
                int? stripCount = ExcelRowReader.GetInt(row, "strip_count", "strips");
                int? stripUnits = ExcelRowReader.GetInt(row, "strip_units", "units_per_strip");
                units = UnitTemplateHelper.BuildFromShorthand(null, stripCount, stripUnits);
            }

            Guid? categoryId = null;
            string? catName = ExcelRowReader.GetString(row, "category_name", "category");
            if (!string.IsNullOrWhiteSpace(catName))
            {
                if (!categoriesByName.TryGetValue(catName, out var cat))
                {
                    cat = new Category { NameAr = catName };
                    db.Categories.Add(cat);
                    categoriesByName[catName] = cat;
                }

                categoryId = cat.Id;
            }

            bool isNew = !existingProducts.TryGetValue(code, out var product);
            if (isNew)
            {
                product = new Product { Code = code };
                db.Products.Add(product);
                existingProducts[code] = product;
                created++;
            }
            else
            {
                updated++;
            }

            product!.NameAr = nameAr ?? string.Empty;
            product.NameEn = nameEn ?? string.Empty;
            product.GenericName = ExcelRowReader.GetString(row, "generic_name", "active_ingredient");
            product.Manufacturer = ExcelRowReader.GetString(row, "manufacturer", "company");
            if (categoryId.HasValue)
            {
                product.CategoryId = categoryId;
            }

            product.ProductType = ProductTypes.Normalize(rawType);
            product.RequiresPrescription = ExcelRowReader.GetBool(row, "requires_prescription", "rx") ?? false;
            product.TrackExpiry = ExcelRowReader.GetBool(row, "track_expiry") ?? true;
            product.TaxRate = taxRate;
            product.ReorderLevelBase = Math.Max(0, ExcelRowReader.GetInt(row, "reorder_level_base", "reorder_level") ?? 0);
            product.IsActive = true;
            product.RebuildSearchText();

            var unitByFactor = product.Units.ToDictionary(u => u.Factor);
            if (isNew || product.Units.Count == 0)
            {
                int sort = 0;
                foreach (var u in units.OrderByDescending(x => x.Factor))
                {
                    if (unitByFactor.ContainsKey(u.Factor))
                    {
                        continue;
                    }

                    var entity = new ProductUnit
                    {
                        ProductId = product.Id,
                        Name = u.Name,
                        Factor = u.Factor,
                        IsBase = u.Factor == 1,
                        IsSellable = true,
                        IsPurchasable = true,
                        Sort = sort++,
                    };
                    product.Units.Add(entity);
                    unitByFactor[u.Factor] = entity;
                }

                int maxFactor = unitByFactor.Keys.Max();
                product.PriceUnitId = unitByFactor[maxFactor].Id;
                product.DefaultSaleUnitId = unitByFactor[maxFactor].Id;
            }

            string? rawBarcode = ExcelRowReader.GetString(row, "barcode");
            if (!string.IsNullOrWhiteSpace(rawBarcode))
            {
                string barcode = ProductBarcode.NormalizeBarcode(rawBarcode);
                if (barcodeOwner.TryGetValue(barcode, out var ownerId) && ownerId != product.Id)
                {
                    errors.Add(new ImportRowError(rowNumber, code, $"الباركود {barcode} مربوط بصنف تاني وتم تخطي الباركود فقط"));
                }
                else if (!product.Barcodes.Any(b => b.Barcode == barcode))
                {
                    int maxFactor = unitByFactor.Keys.Max();
                    product.Barcodes.Add(new ProductBarcode
                    {
                        ProductId = product.Id,
                        UnitId = unitByFactor[maxFactor].Id,
                        Barcode = barcode,
                    });
                    barcodeOwner[barcode] = product.Id;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return new ImportResultDto(rows.Count, created, updated, skipped, errors);
    }
}
