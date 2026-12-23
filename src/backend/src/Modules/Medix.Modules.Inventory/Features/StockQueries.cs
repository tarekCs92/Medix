using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace Medix.Modules.Inventory.Features;

public sealed record StockBatchItemDto(
    Guid BatchId,
    Guid BranchId,
    Guid ProductId,
    string ProductCode,
    string ProductNameAr,
    string ProductNameEn,
    string? CategoryNameAr,
    string BatchNo,
    DateOnly? ExpiryDate,
    string ExpiryStatus,
    int? DaysToExpiry,
    decimal SellPrice,
    int PriceUnitFactor,
    decimal UnitCostBase,
    int QtyBase,
    bool IsBlocked,
    string? Shelf = null,
    string QtyText = "");

public sealed record RebuildBalancesResultDto(
    int CheckedBatches,
    int FixedBatches,
    int TotalDiscrepancyBase);

public sealed record ExpiryAlertsDto(
    int NearExpiryDays,
    DateOnly Today,
    IReadOnlyList<StockBatchItemDto> Expired,
    IReadOnlyList<StockBatchItemDto> NearExpiry);

public sealed record ReorderItemDto(
    Guid ProductId,
    string ProductCode,
    string ProductNameAr,
    string ProductNameEn,
    string? CategoryNameAr,
    int CurrentAvailableQtyBase,
    int ReorderLevelBase,
    int ShortageBase,
    string AvailableText = "",
    string ReorderLevelText = "",
    int SoldLast30Base = 0,
    string SoldLast30Text = "",
    int? DaysOfCover = null,
    int SuggestedQtyBase = 0,
    decimal SuggestedPacks = 0m,
    string SuggestedUnitName = "",
    string Reason = "",
    int RequestedCount = 0,
    Guid? PurchaseUnitId = null,
    int PackFactor = 1);

public sealed class ListStockByBatchHandler(
    InventoryDbContext db,
    ICatalogLookup catalog,
    IBranchDirectory branches,
    TimeProvider clock)
{
    public async Task<PagedResult<StockBatchItemDto>> Handle(
        Guid? branchId,
        string? search,
        bool onlyInStock,
        string? expiryStatus,
        bool includeBlocked,
        int page,
        int pageSize,
        CancellationToken ct,
        string? shelf = null,
        IReadOnlyCollection<Guid>? batchIds = null)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var branch = await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return new PagedResult<StockBatchItemDto>([], 0, page, pageSize);
        }

        int nearDays = branch.Settings.NearExpiryDays;
        var today = CairoTime.Today(clock.GetUtcNow());

        var query =
            from b in db.Batches.AsNoTracking()
            join sb in db.StockBalances.AsNoTracking()
                on new { b.BranchId, BatchId = b.Id } equals new { sb.BranchId, sb.BatchId } into balGroup
            from bal in balGroup.DefaultIfEmpty()
            where b.BranchId == branch.Id
            select new { b, Qty = bal != null ? bal.QtyBase : 0 };

        if (onlyInStock)
        {
            query = query.Where(x => x.Qty > 0);
        }

        if (!includeBlocked)
        {
            query = query.Where(x => !x.b.IsBlocked);
        }

        if (batchIds is not null)
        {
            query = query.Where(x => batchIds.Contains(x.b.Id));
        }

        if (!string.IsNullOrWhiteSpace(shelf))
        {
            string wantedShelf = ProductLocation.NormalizeShelf(shelf);
            query = query.Where(x => db.ProductLocations.Any(l =>
                l.BranchId == branch.Id && l.ProductId == x.b.ProductId && l.Shelf == wantedShelf));
        }

        var rows = await query
            .OrderBy(x => x.b.ExpiryDate)
            .ThenBy(x => x.b.BatchNo)
            .ToListAsync(ct);

        var productIds = rows.Select(r => r.b.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);

        string normSearch = string.IsNullOrWhiteSpace(search) ? string.Empty : ArabicText.Normalize(search);
        string rawSearch = search?.Trim() ?? string.Empty;

        var items = new List<StockBatchItemDto>(rows.Count);
        foreach (var r in rows)
        {
            products.TryGetValue(r.b.ProductId, out var prod);
            var (status, days) = InventoryRules.ClassifyExpiry(r.b.ExpiryDate, today, nearDays);

            if (!string.IsNullOrWhiteSpace(expiryStatus)
                && ExpiryStatus.All.Contains(expiryStatus)
                && !string.Equals(status, expiryStatus, StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(rawSearch))
            {
                string haystack = ArabicText.BuildSearchText(
                    prod?.Code, prod?.NameAr, prod?.NameEn, r.b.BatchNo);
                if (!haystack.Contains(normSearch, StringComparison.Ordinal)
                    && !r.b.BatchNo.Contains(rawSearch, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            items.Add(new StockBatchItemDto(
                r.b.Id, r.b.BranchId, r.b.ProductId,
                prod?.Code ?? "", prod?.NameAr ?? "", prod?.NameEn ?? "", prod?.CategoryNameAr,
                r.b.BatchNo, r.b.ExpiryDate, status, days,
                r.b.SellPrice, r.b.PriceUnitFactor, r.b.UnitCostBase, r.Qty, r.b.IsBlocked));
        }

        int total = items.Count;
        var pageItems = items.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        var pageProducts = pageItems.Select(i => i.ProductId).Distinct().ToList();
        var shelves = await db.ProductLocations.AsNoTracking()
            .Where(l => l.BranchId == branch.Id && pageProducts.Contains(l.ProductId))
            .ToDictionaryAsync(l => l.ProductId, l => l.Shelf, ct);
        pageItems = pageItems.Select(i => i with
        {
            Shelf = shelves.GetValueOrDefault(i.ProductId),
            QtyText = PackQuantity.Format(i.QtyBase, (products.GetValueOrDefault(i.ProductId)?.Units ?? []).Select(u => (u.Name, u.Factor))),
        }).ToList();
        return new PagedResult<StockBatchItemDto>(pageItems, total, page, pageSize);
    }
}

public sealed class ToggleBatchBlockHandler(InventoryDbContext db)
{
    public async Task<Result<bool>> Handle(Guid batchId, CancellationToken ct)
    {
        var batch = await db.Batches.FirstOrDefaultAsync(b => b.Id == batchId, ct);
        if (batch is null)
        {
            return Error.NotFound("inventory.batch_not_found", "التشغيلة غير موجودة");
        }

        batch.IsBlocked = !batch.IsBlocked;
        await db.SaveChangesAsync(ct);
        return batch.IsBlocked;
    }
}

public sealed class RebuildStockBalancesHandler(
    InventoryDbContext db,
    ISharedSqlSession sqlSession,
    IBranchDirectory branches,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<RebuildBalancesResultDto>> Handle(Guid? branchId, CancellationToken ct)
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

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);
        await sqlSession.AcquireLockAsync(SqlLockNames.Stock(branch.Id), exclusive: true, ct);

        var sums = await db.StockMovements.AsNoTracking()
            .Where(m => m.BranchId == branch.Id)
            .GroupBy(m => new { m.BatchId, m.ProductId })
            .Select(g => new
            {
                g.Key.BatchId,
                g.Key.ProductId,
                QtyBase = g.Sum(x => x.QtyBase),
                LastAt = g.Max(x => x.OccurredAt),
            })
            .ToListAsync(ct);

        var existingBalances = await db.StockBalances
            .Where(sb => sb.BranchId == branch.Id)
            .ToDictionaryAsync(sb => sb.BatchId, ct);

        var seen = new HashSet<Guid>();
        int fixedCount = 0;
        int totalDiff = 0;
        var now = clock.GetUtcNow();

        foreach (var s in sums)
        {
            seen.Add(s.BatchId);
            if (existingBalances.TryGetValue(s.BatchId, out var existing))
            {
                if (existing.QtyBase != s.QtyBase)
                {
                    totalDiff += Math.Abs(s.QtyBase - existing.QtyBase);
                    existing.QtyBase = s.QtyBase;
                    existing.LastMovementAt = s.LastAt;
                    fixedCount++;
                }
            }
            else
            {
                db.StockBalances.Add(new StockBalance
                {
                    BranchId = branch.Id,
                    BatchId = s.BatchId,
                    TenantId = tenantId,
                    ProductId = s.ProductId,
                    QtyBase = s.QtyBase,
                    LastMovementAt = s.LastAt,
                });
                totalDiff += Math.Abs(s.QtyBase);
                fixedCount++;
            }
        }

        foreach (var (batchId, stale) in existingBalances)
        {
            if (!seen.Contains(batchId) && stale.QtyBase != 0)
            {
                totalDiff += Math.Abs(stale.QtyBase);
                stale.QtyBase = 0;
                stale.LastMovementAt = now;
                fixedCount++;
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new RebuildBalancesResultDto(Math.Max(sums.Count, existingBalances.Count), fixedCount, totalDiff);
    }
}

public sealed class GetExpiryAlertsHandler(
    ListStockByBatchHandler listStock,
    IBranchDirectory branches,
    TimeProvider clock)
{
    public async Task<ExpiryAlertsDto> Handle(Guid? branchId, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(branchId, ct);
        int nearDays = branch?.Settings.NearExpiryDays ?? 60;
        var today = CairoTime.Today(clock.GetUtcNow());

        if (branch is null)
        {
            return new ExpiryAlertsDto(nearDays, today, [], []);
        }

        var expired = await listStock.Handle(branch.Id, null, true, ExpiryStatus.Expired, true, 1, 200, ct);
        var near = await listStock.Handle(branch.Id, null, true, ExpiryStatus.NearExpiry, true, 1, 200, ct);

        return new ExpiryAlertsDto(nearDays, today, expired.Items, near.Items);
    }
}

public sealed class GetReorderReportHandler(
    InventoryDbContext db,
    ICatalogLookup catalog,
    IBranchDirectory branches,
    TimeProvider clock)
{
    public const int DefaultCoverDays = 15;

    /// <summary>
    /// Items to buy: at or below their reorder level, out of stock, or about to run out at their recent selling rate,
    /// each with a suggested quantity in purchase packs that covers <paramref name="coverDays"/> days.
    /// </summary>
    public async Task<IReadOnlyList<ReorderItemDto>> Handle(
        Guid? branchId,
        bool includeAllZeroStock,
        CancellationToken ct,
        int coverDays = DefaultCoverDays)
    {
        var branch = await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return [];
        }

        coverDays = Math.Clamp(coverDays, 1, 90);
        var now = clock.GetUtcNow();
        var products = await catalog.ListActiveProductsAsync(null, ct);
        var stockByProduct = await StockAvailability.LoadAsync(db, branch.Id, CairoTime.Today(now), null, ct);

        var salesFrom = now.AddDays(-ReorderPlanner.SalesWindowDays);
        var soldByProduct = await db.StockMovements.AsNoTracking()
            .Where(m => m.BranchId == branch.Id
                && m.OccurredAt >= salesFrom
                && (m.MovementType == StockMovementTypes.Sale || m.MovementType == StockMovementTypes.SaleReturn))
            .GroupBy(m => m.ProductId)
            .Select(g => new { ProductId = g.Key, Qty = -g.Sum(x => x.QtyBase) })
            .ToDictionaryAsync(x => x.ProductId, x => x.Qty, ct);

        var firstReceived = await db.Batches.AsNoTracking()
            .Where(b => b.BranchId == branch.Id)
            .GroupBy(b => b.ProductId)
            .Select(g => new { ProductId = g.Key, At = g.Min(x => x.FirstReceivedAt) })
            .ToDictionaryAsync(x => x.ProductId, x => x.At, ct);

        var requested = await db.ShortageNotes.AsNoTracking()
            .Where(n => n.BranchId == branch.Id && n.Status == ShortageNoteStatus.Open && n.ProductId != null)
            .GroupBy(n => n.ProductId!.Value)
            .Select(g => new { ProductId = g.Key, Count = g.Sum(x => x.RequestCount) })
            .ToDictionaryAsync(x => x.ProductId, x => x.Count, ct);

        var items = new List<ReorderItemDto>();
        foreach (var p in products)
        {
            int qty = stockByProduct.GetValueOrDefault(p.Id);
            int sold = Math.Max(0, soldByProduct.GetValueOrDefault(p.Id));
            var purchaseUnit = p.Units.Where(u => u.IsPurchasable).OrderByDescending(u => u.Factor).FirstOrDefault()
                ?? p.Units.OrderByDescending(u => u.Factor).FirstOrDefault();
            int packFactor = Math.Max(1, purchaseUnit?.Factor ?? 1);
            int historyDays = firstReceived.TryGetValue(p.Id, out var since)
                ? (int)Math.Ceiling((now - since).TotalDays)
                : ReorderPlanner.SalesWindowDays;

            var plan = ReorderPlanner.Plan(qty, p.ReorderLevelBase, sold, historyDays, coverDays, packFactor);
            if (plan.Reason is null && !(includeAllZeroStock && qty == 0))
            {
                continue;
            }

            var units = p.Units.Select(u => (u.Name, u.Factor)).ToList();
            items.Add(new ReorderItemDto(
                p.Id, p.Code, p.NameAr, p.NameEn, p.CategoryNameAr,
                qty, p.ReorderLevelBase, Math.Max(0, p.ReorderLevelBase - qty),
                PackQuantity.Format(qty, units),
                PackQuantity.Format(p.ReorderLevelBase, units),
                sold,
                PackQuantity.Format(sold, units),
                plan.DaysOfCover,
                plan.SuggestedQtyBase,
                (decimal)plan.SuggestedQtyBase / packFactor,
                purchaseUnit?.Name ?? "-",
                plan.Reason ?? ReorderReasons.OutOfStock,
                requested.GetValueOrDefault(p.Id),
                purchaseUnit?.Id,
                packFactor));
        }

        return items
            .OrderBy(i => i.CurrentAvailableQtyBase > 0)
            .ThenByDescending(i => i.SoldLast30Base > 0)
            .ThenBy(i => i.DaysOfCover ?? int.MaxValue)
            .ThenByDescending(i => i.ShortageBase)
            .ToList();
    }
}

/// <summary>The reorder list as an Excel sheet ready to send to a supplier.</summary>
public static class ReorderSheetGenerator
{
    public static byte[] BuildXlsx(IReadOnlyList<ReorderItemDto> items)
    {
        var rows = items.Select(i => new Dictionary<string, object>
        {
            ["الكود"] = i.ProductCode,
            ["الصنف"] = i.ProductNameAr,
            ["الاسم الإنجليزي"] = i.ProductNameEn,
            ["المتاح"] = i.AvailableText,
            ["المباع آخر 30 يوم"] = i.SoldLast30Text,
            ["الكمية المقترحة"] = i.SuggestedPacks,
            ["الوحدة"] = i.SuggestedUnitName,
        }).ToList();

        using var ms = new MemoryStream();
        ms.SaveAs(rows, excelType: ExcelType.XLSX);
        return ms.ToArray();
    }
}
