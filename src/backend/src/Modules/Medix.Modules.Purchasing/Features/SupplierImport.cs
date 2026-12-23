using Medix.Infrastructure.Excel;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace Medix.Modules.Purchasing.Features;

public static class SupplierTemplateGenerator
{
    public static byte[] BuildXlsx()
    {
        var rows = new[]
        {
            new
            {
                name = "ابن سينا فارما",
                phone = "16017",
                address = "القاهرة",
                contact_person = "محمد حسن",
                tax_reg_no = "123-456-789",
                payment_terms_days = 30,
                opening_balance = 5000.00m,
                notes = "موزع رئيسي",
                is_active = "true",
            },
        };

        using var ms = new MemoryStream();
        ms.SaveAs(rows, excelType: ExcelType.XLSX);
        return ms.ToArray();
    }
}

public sealed class ImportSuppliersHandler(
    PurchasingDbContext db,
    ISharedSqlSession sqlSession,
    IBranchDirectory branches,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<ImportResultDto>> Handle(Stream stream, string fileName, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("purchasing.no_tenant", "غير مسموح");
        }

        if (!ExcelRowReader.TryResolveExcelType(fileName, out var excelType))
        {
            return Error.Validation("purchasing.invalid_file_type", "صيغة الملف لازم تكون .xlsx أو .csv");
        }

        IReadOnlyList<Dictionary<string, string?>> rows;
        try
        {
            rows = ExcelRowReader.ReadRows(stream, excelType);
        }
        catch (Exception)
        {
            return Error.Validation("purchasing.invalid_excel", "الملف غير صالح أو مش قابل للقراءة");
        }

        if (rows.Count == 0)
        {
            return Error.Validation("purchasing.empty_file", "الملف فارغ — لا توجد بيانات للاستيراد");
        }

        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null)
        {
            return Error.Validation("purchasing.no_branch", "لا يوجد فرع نشط لترحيل الأرصدة الافتتاحية");
        }

        var existingByName = await db.Suppliers
            .ToDictionaryAsync(s => s.Name, StringComparer.OrdinalIgnoreCase, ct);

        int created = 0;
        int updated = 0;
        int skipped = 0;
        var errors = new List<ImportRowError>();
        var now = clock.GetUtcNow();

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        for (int i = 0; i < rows.Count; i++)
        {
            int rowNo = i + 2;
            var r = rows[i];

            string? name = ExcelRowReader.GetString(r, "name", "الاسم", "اسم_الموزع", "supplier_name");
            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new(rowNo, null, "اسم الموزع مطلوب"));
                skipped++;
                continue;
            }

            if (name.Length > 200) name = name[..200];

            string? phone = ExcelRowReader.GetString(r, "phone", "الهاتف", "التليفون");
            string? address = ExcelRowReader.GetString(r, "address", "العنوان");
            string? contactPerson = ExcelRowReader.GetString(r, "contact_person", "المندوب", "مسؤول_التواصل");
            string? taxRegNo = ExcelRowReader.GetString(r, "tax_reg_no", "الرقم_الضريبي");
            int? paymentTermsDays = ExcelRowReader.GetInt(r, "payment_terms_days", "مدة_السداد", "فترة_الائتمان");
            decimal openingBalance = ExcelRowReader.GetDecimal(r, "opening_balance", "الرصيد_الافتتاحي", "رصيد_افتتاحي") ?? 0m;
            string? notes = ExcelRowReader.GetString(r, "notes", "ملاحظات");
            bool isActive = ExcelRowReader.GetBool(r, "is_active", "نشط", "فعال") ?? true;

            if (paymentTermsDays is < 0 or > 365)
            {
                errors.Add(new(rowNo, name, "مدة السداد لازم تكون بين 0 و 365 يوم"));
                skipped++;
                continue;
            }

            if (existingByName.TryGetValue(name, out var existing))
            {
                existing.Phone = phone;
                existing.Address = address;
                existing.ContactPerson = contactPerson;
                existing.TaxRegNo = taxRegNo;
                existing.PaymentTermsDays = paymentTermsDays;
                existing.Notes = notes;
                existing.IsActive = isActive;
                updated++;
            }
            else
            {
                var supplier = new Supplier
                {
                    TenantId = tenantId,
                    Name = name,
                    Phone = phone,
                    Address = address,
                    ContactPerson = contactPerson,
                    TaxRegNo = taxRegNo,
                    PaymentTermsDays = paymentTermsDays,
                    Notes = notes,
                    IsActive = isActive,
                };
                db.Suppliers.Add(supplier);
                existingByName[name] = supplier;

                if (openingBalance != 0m)
                {
                    db.SupplierLedger.Add(new SupplierLedgerEntry
                    {
                        TenantId = tenantId,
                        BranchId = branch.Id,
                        SupplierId = supplier.Id,
                        EntryType = SupplierLedgerEntryType.Opening,
                        Amount = decimal.Round(openingBalance, 2, MidpointRounding.AwayFromZero),
                        DocType = "opening",
                        DocId = supplier.Id,
                        OccurredAt = now,
                        Note = "رصيد افتتاحي من استيراد Excel",
                    });
                }

                created++;
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new ImportResultDto(rows.Count, created, updated, skipped, errors);
    }
}
