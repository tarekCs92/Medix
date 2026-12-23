using Medix.Infrastructure.Persistence;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Inventory.Features;

internal sealed class InventoryPoster(
    InventoryDbContext db,
    ISharedSqlSession sqlSession,
    ITenantContext tenantContext,
    TimeProvider clock) : IInventoryPoster
{
    /// <summary>Balances are read then rewritten, so postings of one branch must run one after the other.</summary>
    private async Task LockStockAsync(Guid branchId, CancellationToken cancellationToken)
    {
        await sqlSession.EnlistAsync(db, cancellationToken);
        await sqlSession.AcquireLockAsync(SqlLockNames.Stock(branchId), exclusive: true, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, Guid>> ReceivePurchaseAsync(
        ReceivePurchaseCommand command,
        CancellationToken cancellationToken)
    {
        Guid tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Cannot post stock movements without a tenant in context.");

        await LockStockAsync(command.BranchId, cancellationToken);

        var lineBatchMap = new Dictionary<Guid, Guid>(command.Lines.Count);
        var productIds = command.Lines.Select(l => l.ProductId).Distinct().ToList();

        // Preload existing batches and balances for these products in this branch.
        var existingBatches = await db.Batches
            .Where(b => b.BranchId == command.BranchId && productIds.Contains(b.ProductId))
            .ToListAsync(cancellationToken);

        var batchIds = existingBatches.Select(b => b.Id).ToList();
        var balances = batchIds.Count == 0
            ? new Dictionary<Guid, StockBalance>()
            : await db.StockBalances
                .Where(sb => sb.BranchId == command.BranchId && batchIds.Contains(sb.BatchId))
                .ToDictionaryAsync(sb => sb.BatchId, cancellationToken);

        foreach (var line in command.Lines)
        {
            if (line.QtyBase <= 0)
            {
                throw new InvalidOperationException("Purchase movement quantity must be greater than zero.");
            }

            string batchNo = Batch.NormalizeBatchNo(line.BatchNo);
            var batch = existingBatches.FirstOrDefault(b =>
                b.ProductId == line.ProductId
                && b.BatchNo == batchNo
                && b.ExpiryDate == line.ExpiryDate
                && b.SellPrice == line.SellPrice);

            if (batch is null)
            {
                batch = new Batch
                {
                    TenantId = tenantId,
                    BranchId = command.BranchId,
                    ProductId = line.ProductId,
                    BatchNo = batchNo,
                    ExpiryDate = line.ExpiryDate,
                    SellPrice = line.SellPrice,
                    PriceUnitFactor = Math.Max(1, line.PriceUnitFactor),
                    UnitCostBase = decimal.Round(line.UnitCostBase, 4, MidpointRounding.AwayFromZero),
                    Source = BatchSources.Purchase,
                    FirstReceivedAt = command.OccurredAt,
                    IsBlocked = false,
                };
                db.Batches.Add(batch);
                existingBatches.Add(batch);
            }
            else
            {
                balances.TryGetValue(batch.Id, out var currentBalance);
                int existingQty = Math.Max(0, currentBalance?.QtyBase ?? 0);
                int newTotalQty = existingQty + line.QtyBase;

                if (newTotalQty > 0)
                {
                    decimal totalValue = (existingQty * batch.UnitCostBase) + (line.QtyBase * line.UnitCostBase);
                    batch.UnitCostBase = decimal.Round(totalValue / newTotalQty, 4, MidpointRounding.AwayFromZero);
                }

                batch.PriceUnitFactor = Math.Max(1, line.PriceUnitFactor);
            }

            db.StockMovements.Add(new StockMovement
            {
                TenantId = tenantId,
                BranchId = command.BranchId,
                ProductId = line.ProductId,
                BatchId = batch.Id,
                QtyBase = line.QtyBase,
                MovementType = StockMovementTypes.Purchase,
                DocType = "purchase",
                DocId = command.PurchaseInvoiceId,
                DocLineId = line.LineId,
                UnitCostBase = decimal.Round(line.UnitCostBase, 4, MidpointRounding.AwayFromZero),
                OccurredAt = command.OccurredAt,
                Note = command.InvoiceNumber,
            });

            if (balances.TryGetValue(batch.Id, out var balance))
            {
                balance.QtyBase += line.QtyBase;
                balance.LastMovementAt = command.OccurredAt;
            }
            else
            {
                balance = new StockBalance
                {
                    BranchId = command.BranchId,
                    BatchId = batch.Id,
                    TenantId = tenantId,
                    ProductId = line.ProductId,
                    QtyBase = line.QtyBase,
                    LastMovementAt = command.OccurredAt,
                };
                db.StockBalances.Add(balance);
                balances[batch.Id] = balance;
            }

            lineBatchMap[line.LineId] = batch.Id;
        }

        await db.SaveChangesAsync(cancellationToken);
        return lineBatchMap;
    }

    public async Task<Result<IReadOnlyList<AllocatedSaleBatchLine>>> DeductForSaleAsync(
        DeductSaleCommand command,
        CancellationToken cancellationToken)
    {
        Guid tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Cannot deduct stock without a tenant in context.");

        if (command.Lines.Count == 0)
        {
            return Result<IReadOnlyList<AllocatedSaleBatchLine>>.Failure(
                Error.Validation("inventory.empty_lines", "الفاتورة لا تحتوي على أصناف"));
        }

        await LockStockAsync(command.BranchId, cancellationToken);

        var productIds = command.Lines.Select(l => l.ProductId).Distinct().ToList();
        var batches = await db.Batches
            .Where(b => b.BranchId == command.BranchId && productIds.Contains(b.ProductId))
            .ToListAsync(cancellationToken);

        var batchIds = batches.Select(b => b.Id).ToList();
        var balances = batchIds.Count == 0
            ? new Dictionary<Guid, StockBalance>()
            : await db.StockBalances
                .Where(sb => sb.BranchId == command.BranchId && batchIds.Contains(sb.BatchId))
                .ToDictionaryAsync(sb => sb.BatchId, cancellationToken);

        var batchesByProduct = batches.GroupBy(b => b.ProductId).ToDictionary(g => g.Key, g => g.ToList());
        var remainingByBatch = batches.ToDictionary(
            b => b.Id,
            b => balances.TryGetValue(b.Id, out var bal) ? bal.QtyBase : 0);

        var allocated = new List<AllocatedSaleBatchLine>(command.Lines.Count);

        foreach (var line in command.Lines)
        {
            if (!batchesByProduct.TryGetValue(line.ProductId, out var productBatches) || productBatches.Count == 0)
            {
                return Result<IReadOnlyList<AllocatedSaleBatchLine>>.Failure(
                    Error.Conflict("inventory.no_sellable_batch", "لا توجد تشغيلة صالحة للبيع لأحد الأصناف"));
            }

            var candidates = productBatches.Select(b => new FefoCandidate(
                b.Id,
                b.BatchNo,
                b.ExpiryDate,
                b.SellPrice,
                b.PriceUnitFactor,
                b.UnitCostBase,
                remainingByBatch[b.Id],
                b.IsBlocked));

            var fefo = FefoAllocator.Allocate(
                candidates,
                line.QtyBase,
                command.BusinessDate,
                command.AllowNegativeStock,
                line.PreferredBatchId);

            if (!fefo.Succeeded)
            {
                return Result<IReadOnlyList<AllocatedSaleBatchLine>>.Failure(
                    Error.Conflict(fefo.ErrorCode ?? "inventory.insufficient_stock", fefo.ErrorMessage ?? "الرصيد غير كافٍ"));
            }

            foreach (var pick in fefo.Allocations)
            {
                remainingByBatch[pick.BatchId] -= pick.QtyBase;

                db.StockMovements.Add(new StockMovement
                {
                    TenantId = tenantId,
                    BranchId = command.BranchId,
                    ProductId = line.ProductId,
                    BatchId = pick.BatchId,
                    QtyBase = -pick.QtyBase,
                    MovementType = StockMovementTypes.Sale,
                    DocType = "sale",
                    DocId = command.SalesInvoiceId,
                    DocLineId = line.RequestLineId,
                    UnitCostBase = decimal.Round(pick.UnitCostBase, 4, MidpointRounding.AwayFromZero),
                    OccurredAt = command.OccurredAt,
                    Note = command.InvoiceNumber,
                });

                if (balances.TryGetValue(pick.BatchId, out var balance))
                {
                    balance.QtyBase -= pick.QtyBase;
                    balance.LastMovementAt = command.OccurredAt;
                }
                else
                {
                    balance = new StockBalance
                    {
                        BranchId = command.BranchId,
                        BatchId = pick.BatchId,
                        TenantId = tenantId,
                        ProductId = line.ProductId,
                        QtyBase = -pick.QtyBase,
                        LastMovementAt = command.OccurredAt,
                    };
                    db.StockBalances.Add(balance);
                    balances[pick.BatchId] = balance;
                }

                allocated.Add(new AllocatedSaleBatchLine(
                    line.RequestLineId,
                    line.ProductId,
                    pick.BatchId,
                    pick.BatchNo,
                    pick.ExpiryDate,
                    pick.QtyBase,
                    pick.SellPrice,
                    pick.PriceUnitFactor,
                    pick.UnitCostBase));
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result<IReadOnlyList<AllocatedSaleBatchLine>>.Success(allocated);
    }

    public async Task<IReadOnlyDictionary<Guid, PosProductStockSummary>> GetPosStockAsync(
        Guid branchId,
        IReadOnlyCollection<Guid> productIds,
        int nearExpiryDays,
        CancellationToken cancellationToken)
    {
        if (productIds.Count == 0)
        {
            return new Dictionary<Guid, PosProductStockSummary>();
        }

        await sqlSession.EnlistAsync(db, cancellationToken);
        var today = CairoTime.Today(clock.GetUtcNow());
        var distinctIds = productIds.Distinct().ToList();

        var rows = await (
            from b in db.Batches.AsNoTracking()
            join sb in db.StockBalances.AsNoTracking()
                on new { b.BranchId, BatchId = b.Id } equals new { sb.BranchId, sb.BatchId }
            where b.BranchId == branchId
                  && distinctIds.Contains(b.ProductId)
                  && !b.IsBlocked
                  && sb.QtyBase > 0
                  && (b.ExpiryDate == null || b.ExpiryDate >= today)
            orderby b.ProductId, b.ExpiryDate == null ? 1 : 0, b.ExpiryDate, b.BatchNo, b.Id
            select new
            {
                b.ProductId,
                b.Id,
                b.BatchNo,
                b.ExpiryDate,
                b.SellPrice,
                b.PriceUnitFactor,
                sb.QtyBase,
            })
            .ToListAsync(cancellationToken);

        var result = new Dictionary<Guid, PosProductStockSummary>(distinctIds.Count);
        foreach (var group in rows.GroupBy(r => r.ProductId))
        {
            var batchInfos = new List<PosBatchStockInfo>();
            bool hasNear = false;
            foreach (var r in group)
            {
                var (status, _) = InventoryRules.ClassifyExpiry(r.ExpiryDate, today, nearExpiryDays);
                bool isNear = status == ExpiryStatus.NearExpiry;
                if (isNear)
                {
                    hasNear = true;
                }

                batchInfos.Add(new PosBatchStockInfo(
                    r.Id, r.BatchNo, r.ExpiryDate, r.SellPrice, Math.Max(1, r.PriceUnitFactor), r.QtyBase, isNear));
            }

            var first = batchInfos[0];
            result[group.Key] = new PosProductStockSummary(
                group.Key,
                batchInfos.Sum(x => x.QtyBase),
                first.SellPrice,
                first.PriceUnitFactor,
                first.ExpiryDate,
                hasNear,
                batchInfos);
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<Guid, BatchInfo>> GetBatchInfoAsync(
        IReadOnlyCollection<Guid> batchIds,
        CancellationToken cancellationToken)
    {
        if (batchIds.Count == 0)
        {
            return new Dictionary<Guid, BatchInfo>();
        }

        await sqlSession.EnlistAsync(db, cancellationToken);
        return await db.Batches.AsNoTracking()
            .Where(b => batchIds.Contains(b.Id))
            .Select(b => new BatchInfo(b.Id, b.ProductId, b.BatchNo, b.ExpiryDate, b.SellPrice, b.PriceUnitFactor, b.UnitCostBase))
            .ToDictionaryAsync(b => b.BatchId, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<BatchInfo>>> ListRecentBatchesAsync(
        Guid branchId,
        IReadOnlyCollection<Guid> productIds,
        int perProduct,
        CancellationToken cancellationToken)
    {
        var rows = await db.Batches.AsNoTracking()
            .Where(b => b.BranchId == branchId && productIds.Contains(b.ProductId) && !b.IsBlocked)
            .OrderByDescending(b => b.FirstReceivedAt)
            .Select(b => new BatchInfo(b.Id, b.ProductId, b.BatchNo, b.ExpiryDate, b.SellPrice, b.PriceUnitFactor, b.UnitCostBase))
            .ToListAsync(cancellationToken);
        return rows.GroupBy(b => b.ProductId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<BatchInfo>)g.Take(perProduct).ToList());
    }

    public async Task<Result<IReadOnlyDictionary<Guid, Guid>>> RestockSaleReturnAsync(
        RestockSaleReturnCommand command,
        CancellationToken cancellationToken)
    {
        Guid tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Cannot restock returns without a tenant in context.");

        if (command.Lines.Count == 0)
        {
            return Result<IReadOnlyDictionary<Guid, Guid>>.Failure(
                Error.Validation("inventory.empty_lines", "المرتجع لا يحتوي على أصناف"));
        }

        await LockStockAsync(command.BranchId, cancellationToken);

        var productIds = command.Lines.Select(l => l.ProductId).Distinct().ToList();
        var batches = await db.Batches
            .Where(b => b.BranchId == command.BranchId && productIds.Contains(b.ProductId))
            .ToListAsync(cancellationToken);

        var batchIds = batches.Select(b => b.Id).ToList();
        var balances = batchIds.Count == 0
            ? new Dictionary<Guid, StockBalance>()
            : await db.StockBalances
                .Where(sb => sb.BranchId == command.BranchId && batchIds.Contains(sb.BatchId))
                .ToDictionaryAsync(sb => sb.BatchId, cancellationToken);

        var map = new Dictionary<Guid, Guid>(command.Lines.Count);

        foreach (var line in command.Lines)
        {
            if (line.QtyBase <= 0)
            {
                return Result<IReadOnlyDictionary<Guid, Guid>>.Failure(
                    Error.Validation("inventory.invalid_qty", "كمية المرتجع يجب أن تكون أكبر من صفر"));
            }

            Batch? batch = null;
            if (line.BatchId is { } explicitBatchId && explicitBatchId != Guid.Empty)
            {
                batch = batches.FirstOrDefault(b => b.Id == explicitBatchId && b.ProductId == line.ProductId);
                if (batch is null)
                {
                    return Result<IReadOnlyDictionary<Guid, Guid>>.Failure(
                        Error.NotFound("inventory.batch_not_found", "التشغيلة غير موجودة في هذا الفرع"));
                }
            }

            batch ??= batches
                .Where(b => b.ProductId == line.ProductId && !b.IsBlocked)
                .OrderByDescending(b => b.ExpiryDate ?? DateOnly.MaxValue)
                .ThenByDescending(b => b.FirstReceivedAt)
                .FirstOrDefault();

            if (batch is null)
            {
                batch = batches.FirstOrDefault(b => b.ProductId == line.ProductId && b.BatchNo == "-" && b.ExpiryDate == null && b.SellPrice == line.SellPrice);
                if (batch is null)
                {
                    batch = new Batch
                    {
                        TenantId = tenantId,
                        BranchId = command.BranchId,
                        ProductId = line.ProductId,
                        BatchNo = "-",
                        ExpiryDate = null,
                        SellPrice = decimal.Round(line.SellPrice, 2, MidpointRounding.AwayFromZero),
                        PriceUnitFactor = Math.Max(1, line.PriceUnitFactor),
                        UnitCostBase = decimal.Round(line.UnitCostBase ?? 0m, 4, MidpointRounding.AwayFromZero),
                        Source = BatchSources.Adjustment,
                        FirstReceivedAt = command.OccurredAt,
                        IsBlocked = !line.Restock,
                    };
                    db.Batches.Add(batch);
                    batches.Add(batch);
                }
            }

            if (line.Restock)
            {
                db.StockMovements.Add(new StockMovement
                {
                    TenantId = tenantId,
                    BranchId = command.BranchId,
                    ProductId = line.ProductId,
                    BatchId = batch.Id,
                    QtyBase = line.QtyBase,
                    MovementType = StockMovementTypes.SaleReturn,
                    DocType = "sale_return",
                    DocId = command.SalesReturnId,
                    DocLineId = line.ReturnLineId,
                    UnitCostBase = decimal.Round(line.UnitCostBase ?? batch.UnitCostBase, 4, MidpointRounding.AwayFromZero),
                    OccurredAt = command.OccurredAt,
                    Note = command.ReturnNumber,
                });

                if (balances.TryGetValue(batch.Id, out var balance))
                {
                    balance.QtyBase += line.QtyBase;
                    balance.LastMovementAt = command.OccurredAt;
                }
                else
                {
                    balance = new StockBalance
                    {
                        BranchId = command.BranchId,
                        BatchId = batch.Id,
                        TenantId = tenantId,
                        ProductId = line.ProductId,
                        QtyBase = line.QtyBase,
                        LastMovementAt = command.OccurredAt,
                    };
                    db.StockBalances.Add(balance);
                    balances[batch.Id] = balance;
                }
            }

            map[line.ReturnLineId] = batch.Id;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result<IReadOnlyDictionary<Guid, Guid>>.Success(map);
    }

    public async Task<Result> DeductPurchaseReturnAsync(
        DeductPurchaseReturnCommand command,
        CancellationToken cancellationToken)
    {
        Guid tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Cannot deduct purchase returns without a tenant in context.");

        if (command.Lines.Count == 0)
        {
            return Error.Validation("inventory.empty_lines", "مرتجع الشراء لا يحتوي على أصناف");
        }

        await LockStockAsync(command.BranchId, cancellationToken);

        var requestedBatchIds = command.Lines.Select(l => l.BatchId).Distinct().ToList();
        var batches = await db.Batches
            .Where(b => b.BranchId == command.BranchId && requestedBatchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, cancellationToken);

        var balances = await db.StockBalances
            .Where(sb => sb.BranchId == command.BranchId && requestedBatchIds.Contains(sb.BatchId))
            .ToDictionaryAsync(sb => sb.BatchId, cancellationToken);

        var remaining = requestedBatchIds.ToDictionary(
            id => id,
            id => balances.TryGetValue(id, out var bal) ? bal.QtyBase : 0);

        foreach (var line in command.Lines)
        {
            if (line.QtyBase <= 0)
            {
                return Error.Validation("inventory.invalid_qty", "كمية المرتجع يجب أن تكون أكبر من صفر");
            }

            if (!batches.TryGetValue(line.BatchId, out var batch) || batch.ProductId != line.ProductId)
            {
                return Error.NotFound("inventory.batch_not_found", "التشغيلة غير موجودة في هذا الفرع");
            }

            int available = remaining[line.BatchId];
            if (!command.AllowNegativeStock && available < line.QtyBase)
            {
                return Error.Conflict(
                    "inventory.insufficient_stock",
                    $"الرصيد المتاح في التشغيلة {batch.BatchNo} غير كافٍ ({available} متاح / {line.QtyBase} مطلوب)");
            }

            remaining[line.BatchId] = available - line.QtyBase;

            db.StockMovements.Add(new StockMovement
            {
                TenantId = tenantId,
                BranchId = command.BranchId,
                ProductId = line.ProductId,
                BatchId = batch.Id,
                QtyBase = -line.QtyBase,
                MovementType = StockMovementTypes.PurchaseReturn,
                DocType = "purchase_return",
                DocId = command.PurchaseReturnId,
                DocLineId = line.ReturnLineId,
                UnitCostBase = decimal.Round(line.UnitCostBase, 4, MidpointRounding.AwayFromZero),
                OccurredAt = command.OccurredAt,
                Note = command.ReturnNumber,
            });

            if (balances.TryGetValue(batch.Id, out var balance))
            {
                balance.QtyBase -= line.QtyBase;
                balance.LastMovementAt = command.OccurredAt;
            }
            else
            {
                balance = new StockBalance
                {
                    BranchId = command.BranchId,
                    BatchId = batch.Id,
                    TenantId = tenantId,
                    ProductId = line.ProductId,
                    QtyBase = -line.QtyBase,
                    LastMovementAt = command.OccurredAt,
                };
                db.StockBalances.Add(balance);
                balances[batch.Id] = balance;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record BatchBalanceDto(
    Guid BatchId,
    Guid BranchId,
    Guid ProductId,
    string BatchNo,
    DateOnly? ExpiryDate,
    decimal SellPrice,
    int PriceUnitFactor,
    decimal UnitCostBase,
    int QtyBase,
    bool IsBlocked);

public sealed class ListBatchesHandler(InventoryDbContext db)
{
    public async Task<IReadOnlyList<BatchBalanceDto>> Handle(Guid? branchId, Guid? productId, CancellationToken ct)
    {
        var query =
            from b in db.Batches.AsNoTracking()
            join sb in db.StockBalances.AsNoTracking()
                on new { b.BranchId, BatchId = b.Id } equals new { sb.BranchId, sb.BatchId } into balGroup
            from bal in balGroup.DefaultIfEmpty()
            select new { b, Qty = bal != null ? bal.QtyBase : 0 };

        if (branchId is { } bid && bid != Guid.Empty)
        {
            query = query.Where(x => x.b.BranchId == bid);
        }

        if (productId is { } pid && pid != Guid.Empty)
        {
            query = query.Where(x => x.b.ProductId == pid);
        }

        return await query
            .OrderBy(x => x.b.ExpiryDate)
            .ThenBy(x => x.b.BatchNo)
            .Select(x => new BatchBalanceDto(
                x.b.Id, x.b.BranchId, x.b.ProductId, x.b.BatchNo, x.b.ExpiryDate,
                x.b.SellPrice, x.b.PriceUnitFactor, x.b.UnitCostBase, x.Qty, x.b.IsBlocked))
            .ToListAsync(ct);
    }
}
