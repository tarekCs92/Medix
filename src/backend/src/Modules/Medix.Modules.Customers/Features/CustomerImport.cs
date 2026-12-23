using Medix.Infrastructure.Excel;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Customers.Infrastructure;
using Medix.Modules.Identity.Contracts;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace Medix.Modules.Customers.Features;

public static class CustomerTemplateGenerator
{
    public static byte[] BuildXlsx()
    {
        var rows = new[]
        {
            new
            {
                code = "C-1001",
                name = "أحمد محمد علي",
                phone = "01012345678",
                phone2 = "",
                address = "مدينة نصر - القاهرة",
                allow_credit = "true",
                credit_limit = 2000.00m,
                opening_balance = 150.00m,
                notes = "عميل دائم",
                is_active = "true",
            },
        };

        using var ms = new MemoryStream();
        ms.SaveAs(rows, excelType: ExcelType.XLSX);
        return ms.ToArray();
    }
}

public sealed class ImportCustomersHandler(
    CustomersDbContext db,
    ISharedSqlSession sqlSession,
    IBranchDirectory branches,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<ImportResultDto>> Handle(Stream stream, string fileName, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("customers.no_tenant", "غير مسموح");
        }

        if (!ExcelRowReader.TryResolveExcelType(fileName, out var excelType))
        {
            return Error.Validation("customers.invalid_file_type", "صيغة الملف لازم تكون .xlsx أو .csv");
        }

        IReadOnlyList<Dictionary<string, string?>> rows;
        try
        {
            rows = ExcelRowReader.ReadRows(stream, excelType);
        }
        catch (Exception)
        {
            return Error.Validation("customers.invalid_excel", "الملف غير صالح أو مش قابل للقراءة");
        }

        if (rows.Count == 0)
        {
            return Error.Validation("customers.empty_file", "الملف فارغ — لا توجد بيانات للاستيراد");
        }

        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null)
        {
            return Error.Validation("customers.no_branch", "لا يوجد فرع نشط لترحيل الأرصدة الافتتاحية");
        }

        var existingByCode = await db.Customers
            .ToDictionaryAsync(c => c.Code, StringComparer.OrdinalIgnoreCase, ct);

        int nextAutoCode = existingByCode.Count + 1;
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

            string? name = ExcelRowReader.GetString(r, "name", "الاسم", "اسم_العميل", "customer_name");
            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new(rowNo, null, "اسم العميل مطلوب"));
                skipped++;
                continue;
            }

            if (name.Length > 200) name = name[..200];

            string? rawCode = ExcelRowReader.GetString(r, "code", "الكود", "كود_العميل", "customer_code");
            string code;
            if (!string.IsNullOrWhiteSpace(rawCode))
            {
                code = Customer.NormalizeCode(rawCode);
                if (code.Length > 32)
                {
                    errors.Add(new(rowNo, rawCode, "كود العميل أطول من 32 حرف"));
                    skipped++;
                    continue;
                }
            }
            else
            {
                do
                {
                    code = $"C-{nextAutoCode++:0000}";
                }
                while (existingByCode.ContainsKey(code));
            }

            string? phone = ExcelRowReader.GetString(r, "phone", "الهاتف", "الموبايل", "تليفون");
            string? phone2 = ExcelRowReader.GetString(r, "phone2", "هاتف_2", "موبايل_2");
            string? address = ExcelRowReader.GetString(r, "address", "العنوان");
            string? notes = ExcelRowReader.GetString(r, "notes", "ملاحظات");
            bool allowCredit = ExcelRowReader.GetBool(r, "allow_credit", "يسمح_بالاجل", "آجل", "اجل") ?? false;
            decimal? creditLimit = ExcelRowReader.GetDecimal(r, "credit_limit", "حد_الائتمان", "الحد_الائتماني");
            decimal openingBalance = ExcelRowReader.GetDecimal(r, "opening_balance", "الرصيد_الافتتاحي", "رصيد_افتتاحي") ?? 0m;
            bool isActive = ExcelRowReader.GetBool(r, "is_active", "نشط", "فعال") ?? true;

            if (creditLimit is < 0m)
            {
                errors.Add(new(rowNo, code, "حد الائتمان لا يمكن أن يكون سالبًا"));
                skipped++;
                continue;
            }

            if (existingByCode.TryGetValue(code, out var existing))
            {
                existing.Name = name;
                existing.Phone = phone;
                existing.Phone2 = phone2;
                existing.Address = address;
                existing.AllowCredit = allowCredit;
                existing.CreditLimit = creditLimit;
                existing.Notes = notes;
                existing.IsActive = isActive;
                updated++;
            }
            else
            {
                var customer = new Customer
                {
                    TenantId = tenantId,
                    Code = code,
                    Name = name,
                    Phone = phone,
                    Phone2 = phone2,
                    Address = address,
                    AllowCredit = allowCredit,
                    CreditLimit = creditLimit,
                    Notes = notes,
                    IsActive = isActive,
                };
                db.Customers.Add(customer);
                existingByCode[code] = customer;

                if (openingBalance != 0m)
                {
                    db.CustomerLedger.Add(new CustomerLedgerEntry
                    {
                        TenantId = tenantId,
                        BranchId = branch.Id,
                        CustomerId = customer.Id,
                        EntryType = CustomerLedgerEntryTypes.Opening,
                        Amount = decimal.Round(openingBalance, 2, MidpointRounding.AwayFromZero),
                        DocType = "opening",
                        DocId = customer.Id,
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
