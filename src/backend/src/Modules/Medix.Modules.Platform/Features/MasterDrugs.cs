using FluentValidation;
using Medix.Modules.Platform.Contracts;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Platform.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Platform.Features;

public sealed record MasterDrugDto(
    Guid Id,
    string Code,
    string TradeNameAr,
    string TradeNameEn,
    string GenericName,
    string? Strength,
    string? DosageForm,
    string? Manufacturer,
    string? PackDescription,
    IReadOnlyList<UnitTemplateItem> Units,
    decimal OfficialPrice,
    string ProductType,
    bool RequiresPrescription,
    string? EdaRegNo,
    bool IsActive,
    IReadOnlyList<MasterDrugBarcodeInfo> Barcodes,
    DateTimeOffset UpdatedAt,
    string? TherapeuticClass = null)
{
    public static MasterDrugDto From(MasterDrug m) => new(
        m.Id,
        m.Code,
        m.TradeNameAr,
        m.TradeNameEn,
        m.GenericName,
        m.Strength,
        m.DosageForm,
        m.Manufacturer,
        m.PackDescription,
        UnitTemplateHelper.Deserialize(m.UnitsTemplate),
        m.OfficialPrice,
        m.ProductType,
        m.RequiresPrescription,
        m.EdaRegNo,
        m.IsActive,
        m.Barcodes.OrderByDescending(b => b.UnitFactor).Select(b => new MasterDrugBarcodeInfo(b.Barcode, b.UnitFactor)).ToList(),
        m.UpdatedAt,
        m.TherapeuticClass);
}

public sealed record CreateMasterDrugRequest(
    string Code,
    string TradeNameAr,
    string TradeNameEn,
    string GenericName,
    string? Strength,
    string? DosageForm,
    string? Manufacturer,
    string? PackDescription,
    IReadOnlyList<UnitTemplateItem> Units,
    decimal OfficialPrice,
    string ProductType,
    bool RequiresPrescription,
    string? EdaRegNo,
    bool IsActive,
    IReadOnlyList<MasterDrugBarcodeInfo>? Barcodes,
    string? TherapeuticClass = null);

public sealed record UpdateMasterDrugRequest(
    string TradeNameAr,
    string TradeNameEn,
    string GenericName,
    string? Strength,
    string? DosageForm,
    string? Manufacturer,
    string? PackDescription,
    IReadOnlyList<UnitTemplateItem> Units,
    decimal OfficialPrice,
    string ProductType,
    bool RequiresPrescription,
    string? EdaRegNo,
    bool IsActive,
    IReadOnlyList<MasterDrugBarcodeInfo>? Barcodes,
    string? TherapeuticClass = null);

public sealed class CreateMasterDrugValidator : AbstractValidator<CreateMasterDrugRequest>
{
    public CreateMasterDrugValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.TradeNameAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.TradeNameEn).NotEmpty().MaximumLength(200);
        RuleFor(x => x.GenericName).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Strength).MaximumLength(100);
        RuleFor(x => x.DosageForm).MaximumLength(100);
        RuleFor(x => x.Manufacturer).MaximumLength(200);
        RuleFor(x => x.PackDescription).MaximumLength(200);
        RuleFor(x => x.EdaRegNo).MaximumLength(64);
        RuleFor(x => x.OfficialPrice).GreaterThanOrEqualTo(0);
        RuleFor(x => x.ProductType).Must(ProductTypes.IsValid).WithMessage("نوع الصنف غير صحيح");
        RuleFor(x => x.Units).Custom((units, ctx) =>
        {
            if (UnitTemplateHelper.Validate(units) is { } err)
            {
                ctx.AddFailure(err);
            }
        });
    }
}

public sealed class UpdateMasterDrugValidator : AbstractValidator<UpdateMasterDrugRequest>
{
    public UpdateMasterDrugValidator()
    {
        RuleFor(x => x.TradeNameAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.TradeNameEn).NotEmpty().MaximumLength(200);
        RuleFor(x => x.GenericName).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Strength).MaximumLength(100);
        RuleFor(x => x.DosageForm).MaximumLength(100);
        RuleFor(x => x.Manufacturer).MaximumLength(200);
        RuleFor(x => x.PackDescription).MaximumLength(200);
        RuleFor(x => x.EdaRegNo).MaximumLength(64);
        RuleFor(x => x.OfficialPrice).GreaterThanOrEqualTo(0);
        RuleFor(x => x.ProductType).Must(ProductTypes.IsValid).WithMessage("نوع الصنف غير صحيح");
        RuleFor(x => x.Units).Custom((units, ctx) =>
        {
            if (UnitTemplateHelper.Validate(units) is { } err)
            {
                ctx.AddFailure(err);
            }
        });
    }
}

public sealed class ListMasterDrugsHandler(PlatformDbContext db)
{
    public async Task<PagedResult<MasterDrugDto>> Handle(
        string? search,
        string? productType,
        bool? activeOnly,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.MasterDrugs.AsNoTracking().Include(m => m.Barcodes).AsQueryable();

        if (!string.IsNullOrWhiteSpace(productType) && ProductTypes.IsValid(productType))
        {
            string type = ProductTypes.Normalize(productType);
            query = query.Where(m => m.ProductType == type);
        }

        if (activeOnly == true)
        {
            query = query.Where(m => m.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string trimmed = search.Trim();
            string norm = ArabicText.Normalize(trimmed);
            query = query.Where(m =>
                m.SearchText.Contains(norm) || m.Barcodes.Any(b => b.Barcode == trimmed));
        }

        int total = await query.CountAsync(ct);
        var items = await query
            .OrderBy(m => m.TradeNameAr)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<MasterDrugDto>(items.Select(MasterDrugDto.From).ToList(), total, page, pageSize);
    }
}

public sealed class GetMasterDrugHandler(PlatformDbContext db)
{
    public async Task<Result<MasterDrugDto>> Handle(Guid id, CancellationToken ct)
    {
        var drug = await db.MasterDrugs.AsNoTracking()
            .Include(m => m.Barcodes)
            .FirstOrDefaultAsync(m => m.Id == id, ct);

        return drug is null
            ? Error.NotFound("platform.master_drug_not_found", "الدواء غير موجود في القاعدة المركزية")
            : MasterDrugDto.From(drug);
    }
}

public sealed class CreateMasterDrugHandler(PlatformDbContext db)
{
    public async Task<Result<MasterDrugDto>> Handle(CreateMasterDrugRequest request, CancellationToken ct)
    {
        string code = MasterDrug.NormalizeCode(request.Code);
        if (await db.MasterDrugs.AnyAsync(m => m.Code == code, ct))
        {
            return Error.Conflict("platform.master_drug_code_exists", "كود الدواء مستخدم قبل كده");
        }

        var normalizedBarcodes = NormalizeBarcodes(request.Barcodes, request.Units, out string? barcodeError);
        if (barcodeError is not null)
        {
            return Error.Validation("platform.invalid_barcode", barcodeError);
        }

        if (normalizedBarcodes.Count > 0)
        {
            var codes = normalizedBarcodes.Select(b => b.Barcode).ToList();
            string? existing = await db.MasterDrugBarcodes.AsNoTracking()
                .Where(b => codes.Contains(b.Barcode))
                .Select(b => b.Barcode)
                .FirstOrDefaultAsync(ct);
            if (existing is not null)
            {
                return Error.Conflict("platform.barcode_exists", $"الباركود {existing} مربوط بدواء تاني");
            }
        }

        var drug = new MasterDrug
        {
            Code = code,
            TradeNameAr = request.TradeNameAr.Trim(),
            TradeNameEn = request.TradeNameEn.Trim(),
            GenericName = request.GenericName.Trim(),
            TherapeuticClass = Clean(request.TherapeuticClass),
            Strength = Clean(request.Strength),
            DosageForm = Clean(request.DosageForm),
            Manufacturer = Clean(request.Manufacturer),
            PackDescription = Clean(request.PackDescription),
            UnitsTemplate = UnitTemplateHelper.Serialize(request.Units),
            OfficialPrice = request.OfficialPrice,
            ProductType = ProductTypes.Normalize(request.ProductType),
            RequiresPrescription = request.RequiresPrescription,
            EdaRegNo = Clean(request.EdaRegNo),
            IsActive = request.IsActive,
            Barcodes = normalizedBarcodes.Select(b => new MasterDrugBarcode
            {
                Barcode = b.Barcode,
                UnitFactor = b.UnitFactor,
            }).ToList(),
        };
        drug.RebuildSearchText();

        db.MasterDrugs.Add(drug);
        await db.SaveChangesAsync(ct);
        return MasterDrugDto.From(drug);
    }

    internal static List<MasterDrugBarcodeInfo> NormalizeBarcodes(
        IReadOnlyList<MasterDrugBarcodeInfo>? input,
        IReadOnlyList<UnitTemplateItem> units,
        out string? error)
    {
        error = null;
        if (input is null || input.Count == 0)
        {
            return [];
        }

        var validFactors = units.Select(u => u.Factor).ToHashSet();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<MasterDrugBarcodeInfo>();

        foreach (var raw in input)
        {
            if (string.IsNullOrWhiteSpace(raw.Barcode))
            {
                continue;
            }

            string code = MasterDrugBarcode.NormalizeBarcode(raw.Barcode);
            if (!seen.Add(code))
            {
                error = $"الباركود {code} متكرر";
                return [];
            }

            int factor = raw.UnitFactor < 1 ? units.Max(u => u.Factor) : raw.UnitFactor;
            if (!validFactors.Contains(factor))
            {
                error = $"معامل وحدة الباركود ({factor}) مش موجود ضمن وحدات الدواء";
                return [];
            }

            result.Add(new MasterDrugBarcodeInfo(code, factor));
        }

        return result;
    }

    internal static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class UpdateMasterDrugHandler(PlatformDbContext db)
{
    public async Task<Result<MasterDrugDto>> Handle(Guid id, UpdateMasterDrugRequest request, CancellationToken ct)
    {
        var drug = await db.MasterDrugs.Include(m => m.Barcodes).FirstOrDefaultAsync(m => m.Id == id, ct);
        if (drug is null)
        {
            return Error.NotFound("platform.master_drug_not_found", "الدواء غير موجود في القاعدة المركزية");
        }

        var normalizedBarcodes = CreateMasterDrugHandler.NormalizeBarcodes(request.Barcodes, request.Units, out string? barcodeError);
        if (barcodeError is not null)
        {
            return Error.Validation("platform.invalid_barcode", barcodeError);
        }

        if (normalizedBarcodes.Count > 0)
        {
            var codes = normalizedBarcodes.Select(b => b.Barcode).ToList();
            string? conflict = await db.MasterDrugBarcodes.AsNoTracking()
                .Where(b => b.MasterDrugId != id && codes.Contains(b.Barcode))
                .Select(b => b.Barcode)
                .FirstOrDefaultAsync(ct);
            if (conflict is not null)
            {
                return Error.Conflict("platform.barcode_exists", $"الباركود {conflict} مربوط بدواء تاني");
            }
        }

        drug.TradeNameAr = request.TradeNameAr.Trim();
        drug.TradeNameEn = request.TradeNameEn.Trim();
        drug.GenericName = request.GenericName.Trim();
        drug.TherapeuticClass = CreateMasterDrugHandler.Clean(request.TherapeuticClass);
        drug.Strength = CreateMasterDrugHandler.Clean(request.Strength);
        drug.DosageForm = CreateMasterDrugHandler.Clean(request.DosageForm);
        drug.Manufacturer = CreateMasterDrugHandler.Clean(request.Manufacturer);
        drug.PackDescription = CreateMasterDrugHandler.Clean(request.PackDescription);
        drug.UnitsTemplate = UnitTemplateHelper.Serialize(request.Units);
        drug.OfficialPrice = request.OfficialPrice;
        drug.ProductType = ProductTypes.Normalize(request.ProductType);
        drug.RequiresPrescription = request.RequiresPrescription;
        drug.EdaRegNo = CreateMasterDrugHandler.Clean(request.EdaRegNo);
        drug.IsActive = request.IsActive;
        drug.RebuildSearchText();

        var desiredMap = normalizedBarcodes.ToDictionary(b => b.Barcode, b => b.UnitFactor, StringComparer.Ordinal);
        foreach (var existing in drug.Barcodes.ToList())
        {
            if (desiredMap.TryGetValue(existing.Barcode, out int newFactor))
            {
                existing.UnitFactor = newFactor;
                desiredMap.Remove(existing.Barcode);
            }
            else
            {
                db.MasterDrugBarcodes.Remove(existing);
            }
        }

        foreach (var (code, factor) in desiredMap)
        {
            drug.Barcodes.Add(new MasterDrugBarcode { MasterDrugId = drug.Id, Barcode = code, UnitFactor = factor });
        }

        await db.SaveChangesAsync(ct);
        return MasterDrugDto.From(drug);
    }
}

internal sealed class MasterDrugCatalog(PlatformDbContext db) : IMasterDrugCatalog
{
    public async Task<IReadOnlyList<MasterDrugLookupDto>> SearchAsync(
        string? query,
        string? barcode,
        int limit,
        CancellationToken cancellationToken)
    {
        limit = Math.Clamp(limit, 1, 50);
        var q = db.MasterDrugs.AsNoTracking().Include(m => m.Barcodes).Where(m => m.IsActive);

        if (!string.IsNullOrWhiteSpace(barcode))
        {
            string b = MasterDrugBarcode.NormalizeBarcode(barcode);
            q = q.Where(m => m.Barcodes.Any(x => x.Barcode == b));
        }
        else if (!string.IsNullOrWhiteSpace(query))
        {
            string trimmed = query.Trim();
            string norm = ArabicText.Normalize(trimmed);
            q = q.Where(m => m.SearchText.Contains(norm) || m.Barcodes.Any(x => x.Barcode == trimmed));
        }

        var items = await q.OrderBy(m => m.TradeNameAr).Take(limit).ToListAsync(cancellationToken);
        return items.Select(ToLookup).ToList();
    }

    public async Task<IReadOnlyList<MasterDrugLookupDto>> FindByGenericOrClassAsync(
        IReadOnlyCollection<string> genericTerms,
        string? therapeuticClass,
        Guid? excludeId,
        int limit,
        CancellationToken cancellationToken)
    {
        limit = Math.Clamp(limit, 1, 100);
        var cleanTerms = genericTerms
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        string? cleanClass = string.IsNullOrWhiteSpace(therapeuticClass) ? null : therapeuticClass.Trim();

        if (cleanTerms.Count == 0 && cleanClass is null)
        {
            return [];
        }

        var q = db.MasterDrugs.AsNoTracking().Include(m => m.Barcodes).Where(m => m.IsActive);
        if (excludeId is { } ex && ex != Guid.Empty)
        {
            q = q.Where(m => m.Id != ex);
        }

        // Pull matching candidates by class or any generic term substring (capped to keep Edge fast).
        if (cleanClass is not null && cleanTerms.Count > 0)
        {
            string first = cleanTerms[0];
            string? second = cleanTerms.Count > 1 ? cleanTerms[1] : null;
            q = q.Where(m => m.TherapeuticClass == cleanClass
                             || m.GenericName.Contains(first)
                             || (second != null && m.GenericName.Contains(second)));
        }
        else if (cleanClass is not null)
        {
            q = q.Where(m => m.TherapeuticClass == cleanClass);
        }
        else
        {
            string first = cleanTerms[0];
            string? second = cleanTerms.Count > 1 ? cleanTerms[1] : null;
            q = q.Where(m => m.GenericName.Contains(first) || (second != null && m.GenericName.Contains(second)));
        }

        var items = await q.OrderBy(m => m.TradeNameAr).Take(limit).ToListAsync(cancellationToken);
        return items.Select(ToLookup).ToList();
    }

    public async Task<MasterDrugLookupDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await db.MasterDrugs.AsNoTracking()
            .Include(m => m.Barcodes)
            .FirstOrDefaultAsync(m => m.Id == id && m.IsActive, cancellationToken);
        return item is null ? null : ToLookup(item);
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> GetOfficialPricesAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        return await db.MasterDrugs.AsNoTracking()
            .Where(m => ids.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => m.OfficialPrice, cancellationToken);
    }

    private static MasterDrugLookupDto ToLookup(MasterDrug m) => new(
        m.Id,
        m.Code,
        m.TradeNameAr,
        m.TradeNameEn,
        m.GenericName,
        m.Strength,
        m.DosageForm,
        m.Manufacturer,
        m.PackDescription,
        UnitTemplateHelper.Deserialize(m.UnitsTemplate),
        m.OfficialPrice,
        m.ProductType,
        m.RequiresPrescription,
        m.EdaRegNo,
        m.Barcodes.OrderByDescending(b => b.UnitFactor)
            .Select(b => new MasterDrugBarcodeInfo(b.Barcode, b.UnitFactor))
            .ToList(),
        m.TherapeuticClass);
}
