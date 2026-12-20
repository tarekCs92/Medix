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
    ITenantContext tenantContext) : IInventoryPoster
{
    public async Task<IReadOnlyDictionary<Guid, Guid>> ReceivePurchaseAsync(
        ReceivePurchaseCommand command,
        CancellationToken cancellationToken)
    {
        Guid tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Cannot post stock movements without a tenant in context.");

        await sqlSession.EnlistAsync(db, cancellationToken);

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
