using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Inventory.Features;

public sealed record StartStockCountRequest(
    Guid? BranchId,
    string Scope,
    Guid? CategoryId,
    IReadOnlyList<Guid>? BatchIds,
    string? Notes,
    string? Shelf = null);

public sealed record CountLineUpdateInput(Guid LineId, int CountedQtyBase);

public sealed record UpdateStockCountLinesRequest(IReadOnlyList<CountLineUpdateInput> Lines);

public sealed record StockCountListItemDto(
    Guid Id,
    string Number,
    string Scope,
    string Status,
    int LinesCount,
    DateTimeOffset StartedAt,
    DateTimeOffset? PostedAt);

public sealed record StockCountLineDto(
    Guid Id,
    int LineNo,
    Guid ProductId,
    string ProductCode,
    string ProductNameAr,
    Guid BatchId,
    string BatchNo,
    DateOnly? ExpiryDate,
    int SystemQtyBase,
    int CountedQtyBase,
    int DiffQtyBase,
    string? Shelf = null);

public sealed record StockCountDetailDto(
    Guid Id,
    string Number,
    Guid BranchId,
    string Scope,
    Guid? CategoryId,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? PostedAt,
    string? Notes,
    IReadOnlyList<StockCountLineDto> Lines,
    string? Shelf = null);

public sealed class StartStockCountValidator : AbstractValidator<StartStockCountRequest>
{
    public StartStockCountValidator()
    {
        RuleFor(x => x.Scope).Must(s => StockCountScope.All.Contains(s))
            .WithMessage("نطاق الجرد غير صحيح");
        RuleFor(x => x.CategoryId).NotEmpty().When(x => x.Scope == StockCountScope.Category)
            .WithMessage("اختار التصنيف للجرد بالتصنيف");
        RuleFor(x => x.Shelf).NotEmpty().When(x => x.Scope == StockCountScope.Shelf)
            .WithMessage("اختار الرف");
        RuleFor(x => x.BatchIds).NotEmpty().When(x => x.Scope == StockCountScope.Partial)
            .WithMessage("اختار تشغيلة واحدة على الأقل للجرد الجزئي");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class UpdateStockCountLinesValidator : AbstractValidator<UpdateStockCountLinesRequest>
{
    public UpdateStockCountLinesValidator()
    {
        RuleFor(x => x.Lines).NotNull();
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.LineId).NotEmpty();
            l.RuleFor(x => x.CountedQtyBase).GreaterThanOrEqualTo(0).WithMessage("الكمية المعدودة مينفعش تكون بالسالب");
        });
    }
}

public sealed class ListStockCountsHandler(InventoryDbContext db)
{
    public async Task<PagedResult<StockCountListItemDto>> Handle(string? status, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.StockCounts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status) && StockDocumentStatus.All.Contains(status))
        {
            query = query.Where(c => c.Status == status);
        }

        int total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(c => c.StartedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new StockCountListItemDto(
                c.Id, c.Number, c.Scope, c.Status, c.Lines.Count, c.StartedAt, c.PostedAt))
            .ToListAsync(ct);

        return new PagedResult<StockCountListItemDto>(items, total, page, pageSize);
    }
}

public sealed class GetStockCountHandler(InventoryDbContext db, ICatalogLookup catalog)
{
    public async Task<Result<StockCountDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        var count = await db.StockCounts.AsNoTracking()
            .Include(c => c.Lines)
            .FirstOrDefaultAsync(c => c.Id == id, ct);

        return count is null
            ? Error.NotFound("inventory.count_not_found", "مستند الجرد غير موجود")
            : await StockCountMapper.ToDetailAsync(db, catalog, count, ct);
    }
}

internal static class StockCountMapper
{
    public static async Task<StockCountDetailDto> ToDetailAsync(
        InventoryDbContext db,
        ICatalogLookup catalog,
        StockCount count,
        CancellationToken ct)
    {
        var batchIds = count.Lines.Select(l => l.BatchId).Distinct().ToList();
        var batches = await db.Batches.AsNoTracking()
            .Where(b => batchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, ct);

        var productIds = count.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);

        var shelves = await db.ProductLocations.AsNoTracking()
            .Where(l => l.BranchId == count.BranchId && productIds.Contains(l.ProductId))
            .ToDictionaryAsync(l => l.ProductId, l => l.Shelf, ct);

        var lines = count.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            products.TryGetValue(l.ProductId, out var p);
            batches.TryGetValue(l.BatchId, out var b);
            return new StockCountLineDto(
                l.Id, l.LineNo, l.ProductId, p?.Code ?? "", p?.NameAr ?? p?.NameEn ?? "",
                l.BatchId, b?.BatchNo ?? "-", b?.ExpiryDate,
                l.SystemQtyBase, l.CountedQtyBase, l.DiffQtyBase, shelves.GetValueOrDefault(l.ProductId));
        }).ToList();

        return new StockCountDetailDto(
            count.Id, count.Number, count.BranchId, count.Scope, count.CategoryId,
            count.Status, count.StartedAt, count.PostedAt, count.Notes, lines, count.Shelf);
    }
}

public sealed class StartStockCountHandler(
    InventoryDbContext db,
    IBranchDirectory branches,
    ICatalogLookup catalog,
    TimeProvider clock)
{
    public async Task<Result<StockCountDetailDto>> Handle(StartStockCountRequest request, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
        if (branch is null)
        {
            return Error.Validation("inventory.no_branch", "الفرع غير موجود");
        }

        var query =
            from b in db.Batches.AsNoTracking()
            join sb in db.StockBalances.AsNoTracking()
                on new { b.BranchId, BatchId = b.Id } equals new { sb.BranchId, sb.BatchId } into balGroup
            from bal in balGroup.DefaultIfEmpty()
            where b.BranchId == branch.Id
            select new { b, Qty = bal != null ? bal.QtyBase : 0 };

        if (request.Scope == StockCountScope.Partial)
        {
            var ids = (request.BatchIds ?? []).Distinct().ToList();
            query = query.Where(x => ids.Contains(x.b.Id));
        }
        else if (request.Scope == StockCountScope.Category)
        {
            var catProducts = await catalog.ListActiveProductsAsync(request.CategoryId, ct);
            var prodIds = catProducts.Select(p => p.Id).ToList();
            query = query.Where(x => prodIds.Contains(x.b.ProductId) && x.Qty > 0);
        }
        else if (request.Scope == StockCountScope.Shelf)
        {
            string shelf = ProductLocation.NormalizeShelf(request.Shelf);
            query = query.Where(x => x.Qty > 0
                && db.ProductLocations.Any(l => l.BranchId == branch.Id && l.ProductId == x.b.ProductId && l.Shelf == shelf));
        }
        else
        {
            query = query.Where(x => x.Qty > 0);
        }

        // Shelf by shelf, the lots of one product together: the order a person walks and counts in.
        var rows = await (
            from x in query
            join l in db.ProductLocations.AsNoTracking().Where(l => l.BranchId == branch.Id) on x.b.ProductId equals l.ProductId into shelfGroup
            from l in shelfGroup.DefaultIfEmpty()
            orderby l == null ? 1 : 0, l.Shelf, x.b.ProductId, x.b.ExpiryDate, x.b.BatchNo
            select x).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return Error.Validation("inventory.no_batches_to_count", "مفيش تشغيلات مطابقة لنطاق الجرد");
        }

        var count = new StockCount
        {
            BranchId = branch.Id,
            Number = $"CNT-DRAFT-{NewId.Next().ToString("N")[..8].ToUpperInvariant()}",
            Scope = request.Scope,
            CategoryId = request.Scope == StockCountScope.Category ? request.CategoryId : null,
            Shelf = request.Scope == StockCountScope.Shelf ? ProductLocation.NormalizeShelf(request.Shelf) : null,
            Status = StockDocumentStatus.Draft,
            StartedAt = clock.GetUtcNow(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
        };

        for (int i = 0; i < rows.Count; i++)
        {
            count.Lines.Add(new StockCountLine
            {
                BranchId = branch.Id,
                CountId = count.Id,
                LineNo = i + 1,
                ProductId = rows[i].b.ProductId,
                BatchId = rows[i].b.Id,
                SystemQtyBase = rows[i].Qty,
                CountedQtyBase = rows[i].Qty,
                DiffQtyBase = 0,
            });
        }

        db.StockCounts.Add(count);
        await db.SaveChangesAsync(ct);

        return await StockCountMapper.ToDetailAsync(db, catalog, count, ct);
    }
}

public sealed class UpdateStockCountLinesHandler(InventoryDbContext db, ICatalogLookup catalog)
{
    public async Task<Result<StockCountDetailDto>> Handle(Guid id, UpdateStockCountLinesRequest request, CancellationToken ct)
    {
        var count = await db.StockCounts
            .Include(c => c.Lines)
            .FirstOrDefaultAsync(c => c.Id == id, ct);

        if (count is null)
        {
            return Error.NotFound("inventory.count_not_found", "مستند الجرد غير موجود");
        }

        if (count.Status != StockDocumentStatus.Draft)
        {
            return Error.Conflict("inventory.count_immutable", "مستند الجرد المرحّل أو الملغى غير قابل للتعديل");
        }

        var updates = request.Lines.ToDictionary(l => l.LineId, l => l.CountedQtyBase);
        foreach (var line in count.Lines)
        {
            if (updates.TryGetValue(line.Id, out int counted))
            {
                line.CountedQtyBase = counted;
                line.DiffQtyBase = counted - line.SystemQtyBase;
            }
        }

        await db.SaveChangesAsync(ct);
        return await StockCountMapper.ToDetailAsync(db, catalog, count, ct);
    }
}

public sealed class CancelStockCountHandler(InventoryDbContext db)
{
    public async Task<Result> Handle(Guid id, CancellationToken ct)
    {
        var count = await db.StockCounts.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (count is null)
        {
            return Error.NotFound("inventory.count_not_found", "مستند الجرد غير موجود");
        }

        if (count.Status != StockDocumentStatus.Draft)
        {
            return Error.Conflict("inventory.count_immutable", "مستند الجرد المرحّل أو الملغى غير قابل للإلغاء");
        }

        count.Status = StockDocumentStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class PostStockCountHandler(
    InventoryDbContext db,
    IActivityLog activity,
    ISharedSqlSession sqlSession,
    IDocumentNumberGenerator numbers,
    ICatalogLookup catalog,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<StockCountDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        var count = await db.StockCounts
            .Include(c => c.Lines)
            .FirstOrDefaultAsync(c => c.Id == id, ct);

        if (count is null)
        {
            return Error.NotFound("inventory.count_not_found", "مستند الجرد غير موجود");
        }

        if (count.Status != StockDocumentStatus.Draft)
        {
            return Error.Conflict("inventory.count_immutable", "مستند الجرد مرحّل أو ملغى بالفعل");
        }

        await sqlSession.AcquireLockAsync(SqlLockNames.Stock(count.BranchId), exclusive: true, ct);

        var batchIds = count.Lines.Select(l => l.BatchId).Distinct().ToList();
        var batches = await db.Batches.AsNoTracking()
            .Where(b => batchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, ct);

        var balances = await db.StockBalances
            .Where(sb => sb.BranchId == count.BranchId && batchIds.Contains(sb.BatchId))
            .ToDictionaryAsync(sb => sb.BatchId, ct);

        var now = clock.GetUtcNow();
        string officialNumber = await numbers.NextNumberAsync(count.BranchId, DocumentTypes.Count, now, ct);

        foreach (var line in count.Lines.OrderBy(l => l.LineNo))
        {
            balances.TryGetValue(line.BatchId, out var bal);
            int liveSystemQty = bal?.QtyBase ?? 0;
            int diff = line.CountedQtyBase - liveSystemQty;

            line.SystemQtyBase = liveSystemQty;
            line.DiffQtyBase = diff;

            if (diff == 0)
            {
                continue;
            }

            decimal cost = batches.TryGetValue(line.BatchId, out var b) ? b.UnitCostBase : 0m;

            db.StockMovements.Add(new StockMovement
            {
                BranchId = count.BranchId,
                ProductId = line.ProductId,
                BatchId = line.BatchId,
                QtyBase = diff,
                MovementType = StockMovementTypes.Count,
                DocType = "count",
                DocId = count.Id,
                DocLineId = line.Id,
                UnitCostBase = cost,
                OccurredAt = now,
                Note = officialNumber,
            });

            if (bal is not null)
            {
                bal.QtyBase = line.CountedQtyBase;
                bal.LastMovementAt = now;
            }
            else
            {
                bal = new StockBalance
                {
                    BranchId = count.BranchId,
                    BatchId = line.BatchId,
                    TenantId = count.TenantId,
                    ProductId = line.ProductId,
                    QtyBase = line.CountedQtyBase,
                    LastMovementAt = now,
                };
                db.StockBalances.Add(bal);
                balances[line.BatchId] = bal;
            }
        }

        count.Number = officialNumber;
        count.Status = StockDocumentStatus.Posted;
        count.PostedAt = now;
        count.PostedBy = context.UserId;

        await db.SaveChangesAsync(ct);
        await activity.RecordAsync(
            [
                new ActivityInput(
                    count.BranchId, ActivityActions.StockCounted,
                    count.Lines.Sum(l => l.DiffQtyBase * (batches.TryGetValue(l.BatchId, out var counted) ? counted.UnitCostBase : 0m)),
                    "count", count.Id, officialNumber, $"{count.Lines.Count(l => l.DiffQtyBase != 0)} فرق من {count.Lines.Count} تشغيلة"),
            ],
            ct);
        await tx.CommitAsync(ct);

        return await StockCountMapper.ToDetailAsync(db, catalog, count, ct);
    }
}
