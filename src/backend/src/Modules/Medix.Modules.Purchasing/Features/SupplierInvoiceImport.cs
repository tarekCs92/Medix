using System.Globalization;
using System.Text.Json;
using Medix.Infrastructure.Excel;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace Medix.Modules.Purchasing.Features;

/// <summary>The file as a plain grid plus the best guess of what each column is.</summary>
public sealed record SupplierFileDto(
    IReadOnlyList<string?[]> Rows,
    int HeaderRow,
    Dictionary<string, int> Mapping,
    bool FromSavedMapping);

public sealed record MatchSupplierFileRequest(
    Guid SupplierId,
    IReadOnlyList<string?[]> Rows,
    int HeaderRow,
    Dictionary<string, int> Mapping);

public static class ImportMatchKinds
{
    public const string Barcode = "barcode";
    public const string Learned = "learned";
    public const string Name = "name";
    public const string Suggested = "suggested";
    public const string None = "none";
}

public sealed record ImportProductDto(
    Guid Id,
    string Code,
    string NameAr,
    string NameEn,
    bool TrackExpiry,
    IReadOnlyList<ProductUnitInfo> Units);

/// <summary>One file row ready for review. A "suggested" product must be confirmed by the user.</summary>
public sealed record ImportedLineDto(
    int RowNo,
    string? SourceCode,
    string? SourceName,
    string MatchKind,
    ImportProductDto? Product,
    Guid? UnitId,
    decimal Qty,
    decimal BonusQty,
    decimal UnitCost,
    decimal DiscountPct,
    decimal TaxRate,
    string BatchNo,
    DateOnly? ExpiryDate,
    bool ExpiryUnreadable,
    decimal SellPrice);

public sealed record MatchedSupplierFileDto(IReadOnlyList<ImportedLineDto> Lines, IReadOnlyList<int> SkippedRows);

public sealed record ImportInvoiceLineInput(string? SourceCode, string? SourceName, PurchaseInvoiceLineInput Line);

public sealed record CreateImportedInvoiceRequest(
    Guid SupplierId,
    string? SupplierInvoiceNo,
    DateOnly InvoiceDate,
    Guid? PurchaseOrderId,
    IReadOnlyList<string?>? Header,
    Dictionary<string, int>? Mapping,
    IReadOnlyList<ImportInvoiceLineInput> Lines);

public sealed class ReadSupplierFileHandler(PurchasingDbContext db)
{
    public const int MaxRows = 2000;
    private const int MaxColumns = 40;

    public async Task<Result<SupplierFileDto>> Handle(Guid supplierId, Stream file, string fileName, CancellationToken ct)
    {
        if (!ExcelRowReader.TryResolveExcelType(fileName, out var type))
        {
            return Error.Validation("purchasing.import_type", "الملف لازم يكون ‎.xlsx أو ‎.csv. لو معاك ‎.xls افتحه في Excel واحفظه ‎.xlsx");
        }

        List<string?[]> rows;
        try
        {
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            rows = ReadGrid(buffer, type);
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or IOException or NotSupportedException or InvalidOperationException or System.Xml.XmlException)
        {
            return Error.Validation("purchasing.import_unreadable", "الملف مش مقروء. افتحه في Excel واحفظه من جديد وجرّب تاني");
        }

        if (rows.Count < 2)
        {
            return Error.Validation("purchasing.import_empty", "الملف مفيهوش بيانات");
        }

        if (rows.Count > MaxRows)
        {
            return Error.Validation("purchasing.import_too_long", $"الملف فيه أكتر من {MaxRows} سطر");
        }

        var (headerRow, mapping) = SupplierInvoiceParser.Detect(rows);
        var saved = await LoadSavedAsync(supplierId, ct);
        if (saved.Count > 0)
        {
            for (int r = 0; r < Math.Min(rows.Count, 30); r++)
            {
                var headers = rows[r].Select(SupplierInvoiceParser.NormalizeWords).ToList();
                if (saved.Values.All(headers.Contains))
                {
                    return new SupplierFileDto(rows, r, saved.ToDictionary(kv => kv.Key, kv => headers.IndexOf(kv.Value)), true);
                }
            }
        }

        return new SupplierFileDto(rows, headerRow, mapping, false);
    }

    private async Task<Dictionary<string, string>> LoadSavedAsync(Guid supplierId, CancellationToken ct)
    {
        string? json = await db.SupplierImportProfiles.AsNoTracking()
            .Where(p => p.SupplierId == supplierId).Select(p => p.Mapping).FirstOrDefaultAsync(ct);
        return json is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
    }

    private static List<string?[]> ReadGrid(MemoryStream stream, ExcelType type)
    {
        var rows = new List<string?[]>();
        foreach (var raw in stream.Query(useHeaderRow: false, excelType: type))
        {
            var cells = ((IDictionary<string, object?>)raw).Values.Take(MaxColumns).Select(Format).ToArray();
            rows.Add(cells);
            if (rows.Count > MaxRows)
            {
                break;
            }
        }

        return rows;
    }

    private static string? Format(object? value) => value switch
    {
        null => null,
        DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        // Long codes and barcodes stored as numbers must not come out as 6.22E+12.
        double n => n.ToString("0.############", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()?.Trim(),
    };
}

public sealed class MatchSupplierFileHandler(
    PurchasingDbContext db,
    ICatalogLookup catalog,
    IBranchDirectory branches,
    IInventoryPoster inventory)
{
    public async Task<Result<MatchedSupplierFileDto>> Handle(MatchSupplierFileRequest request, CancellationToken ct)
    {
        var mapping = (request.Mapping ?? []).Where(m => ImportFields.All.Contains(m.Key) && m.Value >= 0).ToDictionary();
        if (request.Rows is null || request.Rows.Count is 0 or > ReadSupplierFileHandler.MaxRows || request.HeaderRow < 0)
        {
            return Error.Validation("purchasing.import_empty", "الملف مفيهوش بيانات");
        }

        bool hasItem = mapping.ContainsKey(ImportFields.Name) || mapping.ContainsKey(ImportFields.Code) || mapping.ContainsKey(ImportFields.Barcode);
        if (!hasItem || !mapping.ContainsKey(ImportFields.Qty))
        {
            return Error.Validation("purchasing.import_mapping", "حدد عمود الصنف وعمود الكمية على الأقل");
        }

        var parsed = SupplierInvoiceParser.Parse(request.Rows, request.HeaderRow, mapping);
        if (parsed.Rows.Count == 0)
        {
            return Error.Validation("purchasing.import_no_lines", "مفيش سطور فيها صنف وكمية. راجع اختيار الأعمدة");
        }

        var products = await catalog.ListActiveForAlternativesAsync(ct);
        var byId = products.ToDictionary(p => p.Id);

        // Some suppliers put the barcode in the code column.
        var barcodes = await catalog.FindByBarcodesAsync(
            parsed.Rows.SelectMany(r => new[] { r.Barcode, r.Code }).Where(b => b is { Length: >= 8 and <= 64 }).Select(b => b!).Distinct().ToList(), ct);
        var keys = parsed.Rows.SelectMany(r => SupplierItemMatch.KeysFor(r.Code, r.Name)).Distinct().ToList();
        var learned = await db.SupplierItemMatches.AsNoTracking()
            .Where(m => m.SupplierId == request.SupplierId && keys.Contains(m.ItemKey))
            .ToDictionaryAsync(m => m.ItemKey, ct);
        var names = new ProductNameMatcher(products.Select(p => (p.Id, (string?)p.NameAr, (string?)p.NameEn)));

        (ParsedInvoiceRow Row, string Kind, ProductCatalogInfo? Product, Guid? UnitId) Match(ParsedInvoiceRow row)
        {
            foreach (string? code in new[] { row.Barcode, row.Code })
            {
                if (code is not null && barcodes.TryGetValue(code, out var hit) && byId.ContainsKey(hit.ProductId))
                {
                    return (row, ImportMatchKinds.Barcode, byId[hit.ProductId], hit.UnitId);
                }
            }

            foreach (string key in SupplierItemMatch.KeysFor(row.Code, row.Name))
            {
                if (learned.TryGetValue(key, out var match) && byId.TryGetValue(match.ProductId, out var known))
                {
                    return (row, ImportMatchKinds.Learned, known, match.UnitId);
                }
            }

            return names.Find(row.Name) is { } found
                ? (row, found.Exact ? ImportMatchKinds.Name : ImportMatchKinds.Suggested, byId[found.ProductId], null)
                : (row, ImportMatchKinds.None, null, null);
        }

        var matched = parsed.Rows.Select(Match).ToList();

        // Price of the last batch, for files without a public price.
        var branch = await branches.ResolveBranchAsync(null, ct);
        var noPrice = matched.Where(m => m.Product is not null && m.Row.SellPrice is null).Select(m => m.Product!.Id).Distinct().ToList();
        var lastBatches = branch is null || noPrice.Count == 0
            ? new Dictionary<Guid, IReadOnlyList<BatchInfo>>()
            : await inventory.ListRecentBatchesAsync(branch.Id, noPrice, 1, ct);

        var lines = matched.Select(m =>
        {
            var (row, kind, product, unitId) = m;
            var unit = product?.Units.FirstOrDefault(u => u.Id == unitId) ?? product?.Units.FirstOrDefault(u => u.Id == product.PriceUnitId);
            decimal sell = row.SellPrice
                ?? product?.OfficialPrice
                ?? (product is not null && lastBatches.TryGetValue(product.Id, out var last) && last.Count > 0 ? last[0].SellPrice : 0m);
            return new ImportedLineDto(
                row.RowNo, row.Code ?? row.Barcode, row.Name, kind,
                product is null ? null : new ImportProductDto(product.Id, product.Code, product.NameAr, product.NameEn, product.TrackExpiry, product.Units),
                unit?.Id, row.Qty, row.BonusQty, row.UnitCost ?? 0m, row.DiscountPct, row.TaxRate ?? product?.TaxRate ?? 0m,
                row.BatchNo ?? "-", row.ExpiryDate, row.ExpiryUnreadable, sell);
        }).ToList();

        return new MatchedSupplierFileDto(lines, parsed.SkippedRows);
    }
}

public sealed class CreateImportedInvoiceHandler(
    PurchasingDbContext db,
    CreatePurchaseInvoiceHandler createInvoice)
{
    /// <summary>Saves a draft invoice, then remembers the columns and the confirmed products for the next file.</summary>
    public async Task<Result<PurchaseInvoiceDetailDto>> Handle(CreateImportedInvoiceRequest request, CancellationToken ct)
    {
        var save = new SavePurchaseInvoiceRequest(
            null, request.SupplierId, request.SupplierInvoiceNo, request.InvoiceDate, null, PurchasePaymentType.Credit,
            0m, 0m, null, (request.Lines ?? []).Select(l => l.Line).ToList(), request.PurchaseOrderId);
        var problem = new SavePurchaseInvoiceValidator().Validate(save);
        if (!problem.IsValid)
        {
            return Error.Validation("purchasing.import_invalid", problem.Errors[0].ErrorMessage);
        }

        var created = await createInvoice.Handle(save, ct);
        if (!created.IsSuccess)
        {
            return created;
        }

        await RememberColumnsAsync(request, ct);
        await RememberProductsAsync(request, ct);
        await db.SaveChangesAsync(ct);
        return created;
    }

    private async Task RememberColumnsAsync(CreateImportedInvoiceRequest request, CancellationToken ct)
    {
        var headers = (request.Header ?? []).Select(SupplierInvoiceParser.NormalizeWords).ToList();
        var mapping = (request.Mapping ?? [])
            .Where(m => ImportFields.All.Contains(m.Key) && m.Value >= 0 && m.Value < headers.Count && headers[m.Value].Length > 0)
            .ToDictionary(m => m.Key, m => headers[m.Value]);

        // Two columns with the same title cannot be told apart next time.
        if (mapping.Count == 0 || mapping.Values.Any(h => headers.Count(x => x == h) > 1))
        {
            return;
        }

        var profile = await db.SupplierImportProfiles.FirstOrDefaultAsync(p => p.SupplierId == request.SupplierId, ct);
        if (profile is null)
        {
            db.SupplierImportProfiles.Add(profile = new SupplierImportProfile { SupplierId = request.SupplierId });
        }

        profile.Mapping = JsonSerializer.Serialize(mapping);
    }

    private async Task RememberProductsAsync(CreateImportedInvoiceRequest request, CancellationToken ct)
    {
        var wanted = new Dictionary<string, PurchaseInvoiceLineInput>();
        foreach (var line in request.Lines)
        {
            foreach (string key in SupplierItemMatch.KeysFor(line.SourceCode, line.SourceName))
            {
                wanted[key] = line.Line;
            }
        }

        var existing = await db.SupplierItemMatches
            .Where(m => m.SupplierId == request.SupplierId && wanted.Keys.Contains(m.ItemKey))
            .ToDictionaryAsync(m => m.ItemKey, ct);
        foreach (var (key, line) in wanted)
        {
            if (!existing.TryGetValue(key, out var match))
            {
                match = new SupplierItemMatch { SupplierId = request.SupplierId, ItemKey = key };
                db.SupplierItemMatches.Add(match);
            }

            (match.ProductId, match.UnitId) = (line.ProductId, line.UnitId);
        }
    }
}
