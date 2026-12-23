using Medix.Infrastructure.Excel;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace Medix.Modules.Inventory.Features;

public static class OpeningStockTemplateGenerator
{
    public static byte[] BuildXlsx()
    {
        var rows = new[]
        {
            new
            {
                product_code = "MED-001",
                batch_no = "OP-2026-A",
                expiry_date = "2028-06-30",
                qty_packs = 5,
                qty_base = "",
                sell_price = 45.00m,
                unit_cost_pack = 36.00m,
                unit_cost_base = "",
            },
        };

        using var ms = new MemoryStream();
        ms.SaveAs(rows, excelType: ExcelType.XLSX);
        return ms.ToArray();
    }
}

public sealed class ImportOpeningStockHandler(
    InventoryDbContext db,
    ISharedSqlSession sqlSession,
    IBranchDirectory branches,
    ICatalogLookup catalog,
    IDocumentNumberGenerator numbers,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<ImportResultDto>> Handle(
        Guid? branchId,
        Stream stream,
        string fileName,
        CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("inventory.no_tenant", "غير مسموح");
        }

        var branch = await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return Error.Validation("inventory.no_branch", "الفرع غير موجود");
        }

        if (!ExcelRowReader.TryResolveExcelType(fileName, out var excelType))
        {
            return Error.Validation("inventory.invalid_file_type", "صيغة الملف لازم تكون .xlsx أو .csv");
        }

        IReadOnlyList<Dictionary<string, string?>> rows;
        try
        {
            rows = ExcelRowReader.ReadRows(stream, excelType);
        }
        catch (Exception)
        {
            return Error.Validation("inventory.invalid_excel", "الملف غير صالح أو مش قابل للقراءة");
        }

        if (rows.Count == 0)
        {
            return Error.Validation("inventory.empty_import", "الملف فاضي ومفيهوش صفوف");
        }

        var codes = rows
            .Select(r => ExcelRowReader.GetString(r, "product_code", "code", "sku"))
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var productsByCode = await catalog.GetProductsByCodesAsync(codes, ct);

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);
        await sqlSession.AcquireLockAsync(SqlLockNames.Stock(branch.Id), exclusive: true, ct);

        var productIds = productsByCode.Values.Select(p => p.Id).Distinct().ToList();
        var existingBatches = productIds.Count == 0
            ? []
            : await db.Batches
                .Where(b => b.BranchId == branch.Id && productIds.Contains(b.ProductId))
                .ToListAsync(ct);

        var batchIds = existingBatches.Select(b => b.Id).ToList();
        var balances = batchIds.Count == 0
            ? new Dictionary<Guid, StockBalance>()
            : await db.StockBalances
                .Where(sb => sb.BranchId == branch.Id && batchIds.Contains(sb.BatchId))
                .ToDictionaryAsync(sb => sb.BatchId, ct);

        var now = clock.GetUtcNow();
        var adjustment = new StockAdjustment
        {
            BranchId = branch.Id,
            Number = "TEMP",
            Reason = StockAdjustmentReason.Opening,
            Status = StockDocumentStatus.Posted,
            PostedAt = now,
            PostedBy = context.UserId,
            Notes = $"رصيد أول المدة من ملف ({fileName})",
        };

        int created = 0, skipped = 0;
        var errors = new List<ImportRowError>();
        int lineNo = 1;

        for (int i = 0; i < rows.Count; i++)
        {
            int rowNumber = i + 2;
            var row = rows[i];

            string? rawCode = ExcelRowReader.GetString(row, "product_code", "code", "sku");
            if (string.IsNullOrWhiteSpace(rawCode) || !productsByCode.TryGetValue(rawCode.Trim().ToUpperInvariant(), out var prod))
            {
                skipped++;
                errors.Add(new ImportRowError(rowNumber, rawCode, "كود الصنف غير موجود في دليل الصيدلية"));
                continue;
            }

            string batchNo = Batch.NormalizeBatchNo(ExcelRowReader.GetString(row, "batch_no", "lot"));
            string? rawExpiry = ExcelRowReader.GetString(row, "expiry_date", "expiry");
            DateOnly? expiry = null;
            if (!string.IsNullOrWhiteSpace(rawExpiry))
            {
                if (DateOnly.TryParse(rawExpiry, System.Globalization.CultureInfo.InvariantCulture, out var parsedDate))
                {
                    expiry = parsedDate;
                }
                else if (DateTime.TryParse(rawExpiry, System.Globalization.CultureInfo.InvariantCulture, out var parsedDt))
                {
                    expiry = DateOnly.FromDateTime(parsedDt);
                }
                else
                {
                    skipped++;
                    errors.Add(new ImportRowError(rowNumber, prod.Code, $"تاريخ الصلاحية غير صحيح: {rawExpiry}"));
                    continue;
                }
            }

            if (prod.TrackExpiry && expiry is null)
            {
                skipped++;
                errors.Add(new ImportRowError(rowNumber, prod.Code, "تاريخ الصلاحية مطلوب لهذا الصنف"));
                continue;
            }

            int? qtyBaseRaw = ExcelRowReader.GetInt(row, "qty_base");
            int? qtyPacksRaw = ExcelRowReader.GetInt(row, "qty_packs", "qty");
            int qtyBase = qtyBaseRaw ?? ((qtyPacksRaw ?? 0) * Math.Max(1, prod.PriceUnitFactor));
            if (qtyBase <= 0)
            {
                skipped++;
                errors.Add(new ImportRowError(rowNumber, prod.Code, "الكمية لازم تكون أكبر من صفر"));
                continue;
            }

            decimal sellPrice = decimal.Round(ExcelRowReader.GetDecimal(row, "sell_price", "price") ?? 0m, 2, MidpointRounding.AwayFromZero);
            if (sellPrice < 0)
            {
                skipped++;
                errors.Add(new ImportRowError(rowNumber, prod.Code, "سعر البيع غير صحيح"));
                continue;
            }

            decimal? costBaseRaw = ExcelRowReader.GetDecimal(row, "unit_cost_base");
            decimal? costPackRaw = ExcelRowReader.GetDecimal(row, "unit_cost_pack", "unit_cost");
            decimal unitCostBase = costBaseRaw
                ?? ((costPackRaw ?? 0m) / Math.Max(1, prod.PriceUnitFactor));
            unitCostBase = decimal.Round(Math.Max(0m, unitCostBase), 4, MidpointRounding.AwayFromZero);

            var batch = existingBatches.FirstOrDefault(b =>
                b.ProductId == prod.Id
                && b.BatchNo == batchNo
                && b.ExpiryDate == expiry
                && b.SellPrice == sellPrice);

            if (batch is null)
            {
                batch = new Batch
                {
                    TenantId = tenantId,
                    BranchId = branch.Id,
                    ProductId = prod.Id,
                    BatchNo = batchNo,
                    ExpiryDate = expiry,
                    SellPrice = sellPrice,
                    PriceUnitFactor = Math.Max(1, prod.PriceUnitFactor),
                    UnitCostBase = unitCostBase,
                    Source = BatchSources.Opening,
                    FirstReceivedAt = now,
                    IsBlocked = false,
                };
                db.Batches.Add(batch);
                existingBatches.Add(batch);
            }
            else
            {
                balances.TryGetValue(batch.Id, out var curBal);
                int oldQty = Math.Max(0, curBal?.QtyBase ?? 0);
                int newTotal = oldQty + qtyBase;
                if (newTotal > 0)
                {
                    batch.UnitCostBase = decimal.Round(
                        ((oldQty * batch.UnitCostBase) + (qtyBase * unitCostBase)) / newTotal,
                        4, MidpointRounding.AwayFromZero);
                }
            }

            var line = new StockAdjustmentLine
            {
                BranchId = branch.Id,
                AdjustmentId = adjustment.Id,
                LineNo = lineNo++,
                ProductId = prod.Id,
                BatchId = batch.Id,
                QtyBase = qtyBase,
                UnitCostBase = unitCostBase,
            };
            adjustment.Lines.Add(line);

            db.StockMovements.Add(new StockMovement
            {
                TenantId = tenantId,
                BranchId = branch.Id,
                ProductId = prod.Id,
                BatchId = batch.Id,
                QtyBase = qtyBase,
                MovementType = StockMovementTypes.Opening,
                DocType = "adjustment",
                DocId = adjustment.Id,
                DocLineId = line.Id,
                UnitCostBase = unitCostBase,
                OccurredAt = now,
                Note = "رصيد أول المدة",
            });

            if (balances.TryGetValue(batch.Id, out var balance))
            {
                balance.QtyBase += qtyBase;
                balance.LastMovementAt = now;
            }
            else
            {
                balance = new StockBalance
                {
                    BranchId = branch.Id,
                    BatchId = batch.Id,
                    TenantId = tenantId,
                    ProductId = prod.Id,
                    QtyBase = qtyBase,
                    LastMovementAt = now,
                };
                db.StockBalances.Add(balance);
                balances[batch.Id] = balance;
            }

            created++;
        }

        if (created > 0)
        {
            string number = await numbers.NextNumberAsync(branch.Id, DocumentTypes.Adjustment, now, ct);
            adjustment.Number = number;
            db.Adjustments.Add(adjustment);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return new ImportResultDto(rows.Count, created, 0, skipped, errors);
    }
}
