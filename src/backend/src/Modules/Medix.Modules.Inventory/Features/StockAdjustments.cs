using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Inventory.Features;

public sealed record AdjustmentLineInput(Guid BatchId, int QtyBase);

public sealed record CreateAdjustmentRequest(
    Guid? BranchId,
    string Reason,
    string? Notes,
    IReadOnlyList<AdjustmentLineInput> Lines);

public sealed record AdjustmentListItemDto(
    Guid Id,
    string Number,
    string Reason,
    string Status,
    int LinesCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PostedAt);

public sealed record AdjustmentLineDto(
    Guid Id,
    int LineNo,
    Guid ProductId,
    string ProductCode,
    string ProductNameAr,
    Guid BatchId,
    string BatchNo,
    DateOnly? ExpiryDate,
    int QtyBase,
    decimal UnitCostBase);

public sealed record AdjustmentDetailDto(
    Guid Id,
    string Number,
    Guid BranchId,
    string Reason,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PostedAt,
    string? Notes,
    IReadOnlyList<AdjustmentLineDto> Lines);

public sealed class CreateAdjustmentValidator : AbstractValidator<CreateAdjustmentRequest>
{
    public CreateAdjustmentValidator()
    {
        RuleFor(x => x.Reason).Must(r => StockAdjustmentReason.All.Contains(r))
            .WithMessage("سبب التسوية غير صحيح");
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("لازم تضيف تشغيلة واحدة على الأقل");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.BatchId).NotEmpty();
            l.RuleFor(x => x.QtyBase).NotEqual(0).WithMessage("كمية التسوية مينفعش تكون صفر");
        });
    }
}

public sealed class ListAdjustmentsHandler(InventoryDbContext db)
{
    public async Task<PagedResult<AdjustmentListItemDto>> Handle(
        string? reason,
        string? status,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.Adjustments.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(reason) && StockAdjustmentReason.All.Contains(reason))
        {
            query = query.Where(a => a.Reason == reason);
        }

        if (!string.IsNullOrWhiteSpace(status) && StockDocumentStatus.All.Contains(status))
        {
            query = query.Where(a => a.Status == status);
        }

        int total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AdjustmentListItemDto(
                a.Id, a.Number, a.Reason, a.Status, a.Lines.Count, a.CreatedAt, a.PostedAt))
            .ToListAsync(ct);

        return new PagedResult<AdjustmentListItemDto>(items, total, page, pageSize);
    }
}

public sealed class GetAdjustmentHandler(InventoryDbContext db, ICatalogLookup catalog)
{
    public async Task<Result<AdjustmentDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        var adj = await db.Adjustments.AsNoTracking()
            .Include(a => a.Lines)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        return adj is null
            ? Error.NotFound("inventory.adjustment_not_found", "التسوية غير موجودة")
            : await AdjustmentMapper.ToDetailAsync(db, catalog, adj, ct);
    }
}

internal static class AdjustmentMapper
{
    public static async Task<AdjustmentDetailDto> ToDetailAsync(
        InventoryDbContext db,
        ICatalogLookup catalog,
        StockAdjustment adj,
        CancellationToken ct)
    {
        var batchIds = adj.Lines.Select(l => l.BatchId).Distinct().ToList();
        var batches = await db.Batches.AsNoTracking()
            .Where(b => batchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, ct);

        var productIds = adj.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);

        var lines = adj.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            products.TryGetValue(l.ProductId, out var p);
            batches.TryGetValue(l.BatchId, out var b);
            return new AdjustmentLineDto(
                l.Id, l.LineNo, l.ProductId, p?.Code ?? "", p?.NameAr ?? p?.NameEn ?? "",
                l.BatchId, b?.BatchNo ?? "-", b?.ExpiryDate, l.QtyBase, l.UnitCostBase);
        }).ToList();

        return new AdjustmentDetailDto(
            adj.Id, adj.Number, adj.BranchId, adj.Reason, adj.Status, adj.CreatedAt, adj.PostedAt, adj.Notes, lines);
    }
}

public sealed class CreateAdjustmentHandler(
    InventoryDbContext db,
    IBranchDirectory branches,
    ICatalogLookup catalog)
{
    public async Task<Result<AdjustmentDetailDto>> Handle(CreateAdjustmentRequest request, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
        if (branch is null)
        {
            return Error.Validation("inventory.no_branch", "الفرع غير موجود");
        }

        var batchIds = request.Lines.Select(l => l.BatchId).Distinct().ToList();
        var batches = await db.Batches.AsNoTracking()
            .Where(b => b.BranchId == branch.Id && batchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, ct);

        if (batches.Count != batchIds.Count)
        {
            return Error.Validation("inventory.invalid_batch", "في تشغيلة غير موجودة أو مش تبع الفرع");
        }

        var adj = new StockAdjustment
        {
            BranchId = branch.Id,
            Number = $"ADJ-DRAFT-{NewId.Next().ToString("N")[..8].ToUpperInvariant()}",
            Reason = request.Reason,
            Status = StockDocumentStatus.Draft,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
        };

        for (int i = 0; i < request.Lines.Count; i++)
        {
            var input = request.Lines[i];
            var batch = batches[input.BatchId];
            adj.Lines.Add(new StockAdjustmentLine
            {
                BranchId = branch.Id,
                AdjustmentId = adj.Id,
                LineNo = i + 1,
                ProductId = batch.ProductId,
                BatchId = batch.Id,
                QtyBase = input.QtyBase,
                UnitCostBase = batch.UnitCostBase,
            });
        }

        db.Adjustments.Add(adj);
        await db.SaveChangesAsync(ct);

        return await AdjustmentMapper.ToDetailAsync(db, catalog, adj, ct);
    }
}

public sealed class CancelAdjustmentHandler(InventoryDbContext db)
{
    public async Task<Result> Handle(Guid id, CancellationToken ct)
    {
        var adj = await db.Adjustments.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (adj is null)
        {
            return Error.NotFound("inventory.adjustment_not_found", "التسوية غير موجودة");
        }

        if (adj.Status != StockDocumentStatus.Draft)
        {
            return Error.Conflict("inventory.adjustment_immutable", "التسوية المرحّلة أو الملغاة غير قابلة للإلغاء");
        }

        adj.Status = StockDocumentStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class PostAdjustmentHandler(
    InventoryDbContext db,
    IActivityLog activity,
    ISharedSqlSession sqlSession,
    IBranchDirectory branches,
    IDocumentNumberGenerator numbers,
    ICatalogLookup catalog,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<AdjustmentDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        var adj = await db.Adjustments
            .Include(a => a.Lines)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        if (adj is null)
        {
            return Error.NotFound("inventory.adjustment_not_found", "التسوية غير موجودة");
        }

        if (adj.Status != StockDocumentStatus.Draft)
        {
            return Error.Conflict("inventory.adjustment_immutable", "التسوية مرحّلة أو ملغاة بالفعل");
        }

        var branch = await branches.FindByIdAsync(adj.BranchId, ct);
        if (branch is null)
        {
            return Error.Validation("inventory.no_branch", "الفرع غير موجود");
        }

        await sqlSession.AcquireLockAsync(SqlLockNames.Stock(adj.BranchId), exclusive: true, ct);
        var batchIds = adj.Lines.Select(l => l.BatchId).Distinct().ToList();
        var balances = await db.StockBalances
            .Where(sb => sb.BranchId == adj.BranchId && batchIds.Contains(sb.BatchId))
            .ToDictionaryAsync(sb => sb.BatchId, ct);

        var now = clock.GetUtcNow();
        string officialNumber = await numbers.NextNumberAsync(adj.BranchId, DocumentTypes.Adjustment, now, ct);
        string movementType = adj.Reason == StockAdjustmentReason.Opening
            ? StockMovementTypes.Opening
            : StockMovementTypes.Adjustment;

        // Track cumulative changes per batch so multiple lines for the same batch validate accurately.
        foreach (var line in adj.Lines.OrderBy(l => l.LineNo))
        {
            balances.TryGetValue(line.BatchId, out var bal);
            int currentQty = bal?.QtyBase ?? 0;
            int newQty = currentQty + line.QtyBase;

            if (newQty < 0 && !branch.Settings.AllowNegativeStock)
            {
                return Error.Conflict(
                    "inventory.negative_stock",
                    $"التسوية هتخلي رصيد التشغيلة بالسالب ({newQty})");
            }

            db.StockMovements.Add(new StockMovement
            {
                BranchId = adj.BranchId,
                ProductId = line.ProductId,
                BatchId = line.BatchId,
                QtyBase = line.QtyBase,
                MovementType = movementType,
                DocType = "adjustment",
                DocId = adj.Id,
                DocLineId = line.Id,
                UnitCostBase = line.UnitCostBase,
                OccurredAt = now,
                Note = $"{officialNumber} ({adj.Reason})",
            });

            if (bal is not null)
            {
                bal.QtyBase = newQty;
                bal.LastMovementAt = now;
            }
            else
            {
                bal = new StockBalance
                {
                    BranchId = adj.BranchId,
                    BatchId = line.BatchId,
                    TenantId = adj.TenantId,
                    ProductId = line.ProductId,
                    QtyBase = newQty,
                    LastMovementAt = now,
                };
                db.StockBalances.Add(bal);
                balances[line.BatchId] = bal;
            }
        }

        adj.Number = officialNumber;
        adj.Status = StockDocumentStatus.Posted;
        adj.PostedAt = now;
        adj.PostedBy = context.UserId;

        await db.SaveChangesAsync(ct);
        await activity.RecordAsync(
            [
                new ActivityInput(
                    adj.BranchId, ActivityActions.StockAdjusted, adj.Lines.Sum(l => l.QtyBase * l.UnitCostBase),
                    "adjustment", adj.Id, officialNumber, $"{adj.Lines.Count} صنف، السبب: {adj.Reason}"),
            ],
            ct);
        await tx.CommitAsync(ct);

        return await AdjustmentMapper.ToDetailAsync(db, catalog, adj, ct);
    }
}
