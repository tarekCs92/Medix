using Medix.Infrastructure.Excel;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Platform.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace Medix.Modules.Platform.Features;

public static class MasterDrugTemplateGenerator
{
    public static byte[] BuildXlsx()
    {
        var rows = new[]
        {
            new
            {
                code = "EG-0001",
                trade_name_ar = "بانادول إكسترا",
                trade_name_en = "Panadol Extra",
                generic_name = "Paracetamol + Caffeine",
                strength = "500mg/65mg",
                dosage_form = "Tablet",
                manufacturer = "GSK",
                pack_description = "2 strips x 12 tabs",
                official_price = 45.00m,
                product_type = "drug",
                requires_prescription = "false",
                eda_reg_no = "EDA-1001",
                strip_count = 2,
                strip_units = 12,
                units_json = "",
                barcode = "6221000000001",
            },
            new
            {
                code = "EG-0002",
                trade_name_ar = "أنتينال 200 مجم",
                trade_name_en = "Antinal 200mg",
                generic_name = "Nifuroxazide",
                strength = "200mg",
                dosage_form = "Capsule",
                manufacturer = "Amoun",
                pack_description = "2 strips x 12 caps",
                official_price = 52.00m,
                product_type = "drug",
                requires_prescription = "false",
                eda_reg_no = "EDA-1002",
                strip_count = 2,
                strip_units = 12,
                units_json = "",
                barcode = "6221000000002",
            },
        };

        using var ms = new MemoryStream();
        ms.SaveAs(rows, excelType: ExcelType.XLSX);
        return ms.ToArray();
    }
}

public sealed class ImportMasterDrugsHandler(PlatformDbContext db)
{
    public async Task<Result<ImportResultDto>> Handle(Stream stream, string fileName, CancellationToken ct)
    {
        if (!ExcelRowReader.TryResolveExcelType(fileName, out var excelType))
        {
            return Error.Validation("platform.invalid_file_type", "صيغة الملف لازم تكون .xlsx أو .csv");
        }

        IReadOnlyList<Dictionary<string, string?>> rows;
        try
        {
            rows = ExcelRowReader.ReadRows(stream, excelType);
        }
        catch (Exception)
        {
            return Error.Validation("platform.invalid_excel", "الملف غير صالح أو مش قابل للقراءة");
        }

        if (rows.Count == 0)
        {
            return Error.Validation("platform.empty_import", "الملف فاضي ومفيهوش صفوف");
        }

        // Preload existing codes & barcodes in two queries (no N+1 inside loop).
        var existingDrugs = await db.MasterDrugs
            .Include(m => m.Barcodes)
            .ToDictionaryAsync(m => m.Code, StringComparer.Ordinal, ct);

        var barcodeOwner = await db.MasterDrugBarcodes.AsNoTracking()
            .ToDictionaryAsync(b => b.Barcode, b => b.MasterDrugId, StringComparer.Ordinal, ct);

        int created = 0, updated = 0, skipped = 0;
        var errors = new List<ImportRowError>();

        for (int i = 0; i < rows.Count; i++)
        {
            int rowNumber = i + 2; // header is row 1
            var row = rows[i];

            string? rawCode = ExcelRowReader.GetString(row, "code", "drug_code");
            string? nameAr = ExcelRowReader.GetString(row, "trade_name_ar", "name_ar");
            string? nameEn = ExcelRowReader.GetString(row, "trade_name_en", "name_en");
            string? generic = ExcelRowReader.GetString(row, "generic_name", "active_ingredient");

            if (string.IsNullOrWhiteSpace(rawCode) || string.IsNullOrWhiteSpace(nameAr) || string.IsNullOrWhiteSpace(nameEn))
            {
                skipped++;
                errors.Add(new ImportRowError(rowNumber, rawCode, "الأعمدة code وtrade_name_ar وtrade_name_en مطلوبة"));
                continue;
            }

            string code = MasterDrug.NormalizeCode(rawCode);
            decimal officialPrice = ExcelRowReader.GetDecimal(row, "official_price", "price") ?? 0m;
            if (officialPrice < 0)
            {
                skipped++;
                errors.Add(new ImportRowError(rowNumber, code, "السعر الرسمي مينفعش يكون بالسالب"));
                continue;
            }

            string rawType = ExcelRowReader.GetString(row, "product_type", "type") ?? ProductTypes.Drug;
            if (!ProductTypes.IsValid(rawType))
            {
                skipped++;
                errors.Add(new ImportRowError(rowNumber, code, $"نوع الصنف ({rawType}) غير صحيح"));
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

            bool isNew = !existingDrugs.TryGetValue(code, out var drug);
            if (isNew)
            {
                drug = new MasterDrug
                {
                    Code = code,
                    TradeNameAr = nameAr,
                    TradeNameEn = nameEn,
                    GenericName = string.IsNullOrWhiteSpace(generic) ? nameEn : generic,
                };
                db.MasterDrugs.Add(drug);
                existingDrugs[code] = drug;
                created++;
            }
            else
            {
                updated++;
            }

            drug!.TradeNameAr = nameAr;
            drug.TradeNameEn = nameEn;
            drug.GenericName = string.IsNullOrWhiteSpace(generic) ? nameEn : generic;
            drug.TherapeuticClass = ExcelRowReader.GetString(row, "therapeutic_class", "class", "drug_class");
            drug.Strength = ExcelRowReader.GetString(row, "strength");
            drug.DosageForm = ExcelRowReader.GetString(row, "dosage_form");
            drug.Manufacturer = ExcelRowReader.GetString(row, "manufacturer", "company");
            drug.PackDescription = ExcelRowReader.GetString(row, "pack_description");
            drug.UnitsTemplate = UnitTemplateHelper.Serialize(units);
            drug.OfficialPrice = officialPrice;
            drug.ProductType = ProductTypes.Normalize(rawType);
            drug.RequiresPrescription = ExcelRowReader.GetBool(row, "requires_prescription", "rx") ?? false;
            drug.EdaRegNo = ExcelRowReader.GetString(row, "eda_reg_no");
            drug.IsActive = true;
            drug.RebuildSearchText();

            string? rawBarcode = ExcelRowReader.GetString(row, "barcode");
            if (!string.IsNullOrWhiteSpace(rawBarcode))
            {
                string barcode = MasterDrugBarcode.NormalizeBarcode(rawBarcode);
                if (barcodeOwner.TryGetValue(barcode, out var ownerId) && ownerId != drug.Id)
                {
                    errors.Add(new ImportRowError(rowNumber, code, $"الباركود {barcode} مربوط بدواء تاني وتم تخطي الباركود فقط"));
                }
                else if (!drug.Barcodes.Any(b => b.Barcode == barcode))
                {
                    int packFactor = units.Max(u => u.Factor);
                    drug.Barcodes.Add(new MasterDrugBarcode
                    {
                        MasterDrugId = drug.Id,
                        Barcode = barcode,
                        UnitFactor = packFactor,
                    });
                    barcodeOwner[barcode] = drug.Id;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return new ImportResultDto(rows.Count, created, updated, skipped, errors);
    }
}
