using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Inventory.Features;

/// <summary>A batch in stock with its current price beside the official one. Prices and cost are per price unit.</summary>
public sealed record PriceReviewItemDto(
    Guid BatchId,
    Guid ProductId,
    string ProductCode,
    string ProductNameAr,
    string ProductNameEn,
    string? CategoryNameAr,
    string BatchNo,
    DateOnly? ExpiryDate,
    int QtyBase,
    string QtyText,
    string PriceUnitName,
    decimal UnitCost,
    decimal SellPrice,
    decimal? OfficialPrice);

/// <summary><c>OldPrice</c> is the price the user saw; the change is refused when it is no longer current.</summary>
public sealed record PriceChangeLineInput(Guid BatchId, decimal OldPrice, decimal NewPrice);

public sealed record ChangePricesRequest(string? Reason, IReadOnlyList<PriceChangeLineInput> Lines);

public sealed record PriceChangeListItemDto(Guid Id, string Number, DateTimeOffset ChangedAt, Guid? ChangedBy, string? Reason, int LinesCount);

public sealed record PriceChangeLineDto(
    string ProductCode, string ProductNameAr, string ProductNameEn, string BatchNo, DateOnly? ExpiryDate, decimal OldPrice, decimal NewPrice, string QtyText);

public sealed record PriceChangeDetailDto(
    Guid Id, string Number, DateTimeOffset ChangedAt, Guid? ChangedBy, string? Reason, IReadOnlyList<PriceChangeLineDto> Lines);

internal sealed class ChangePricesValidator : AbstractValidator<ChangePricesRequest>
{
    public ChangePricesValidator()
    {
        RuleFor(x => x.Reason).MaximumLength(300).WithMessage("السبب أطول من المسموح");
        RuleFor(x => x.Lines).NotEmpty().WithMessage("مفيش أسعار اتغيرت");
        RuleFor(x => x.Lines).Must(l => l is null || l.Count <= 2000).WithMessage("لحد 2000 سعر في المرة");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.BatchId).NotEmpty();
            line.RuleFor(l => l.NewPrice).InclusiveBetween(0.01m, 1_000_000m).WithMessage("السعر الجديد لازم يكون أكبر من صفر");
        });
    }
}

public sealed class ListPriceReviewHandler(
    InventoryDbContext db,
    ICatalogLookup catalog,
    IBranchDirectory branches)
{
    /// <summary><paramref name="onlyDifferent"/>: only batches whose price is not the official one.</summary>
    public async Task<PagedResult<PriceReviewItemDto>> Handle(
        string? search, Guid? categoryId, bool onlyDifferent, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 500);
        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null)
        {
            return new PagedResult<PriceReviewItemDto>([], 0, page, pageSize);
        }

        var rows = await (
            from b in db.Batches.AsNoTracking()
            join sb in db.StockBalances.AsNoTracking()
                on new { b.BranchId, BatchId = b.Id } equals new { sb.BranchId, sb.BatchId }
            where b.BranchId == branch.Id && sb.QtyBase > 0
            select new { Batch = b, sb.QtyBase })
            .ToListAsync(ct);

        var products = (await catalog.ListActiveForAlternativesAsync(ct)).ToDictionary(p => p.Id);
        string term = ArabicText.Normalize(search);
        var items = rows
            .Where(r => products.ContainsKey(r.Batch.ProductId))
            .Select(r => (r.Batch, r.QtyBase, Product: products[r.Batch.ProductId]))
            .Where(r => categoryId is null || r.Product.CategoryId == categoryId)
            .Where(r => term.Length == 0
                || ArabicText.BuildSearchText(r.Product.Code, r.Product.NameAr, r.Product.NameEn, r.Batch.BatchNo).Contains(term, StringComparison.Ordinal))
            .Where(r => !onlyDifferent || (r.Product.OfficialPrice is { } official && official != r.Batch.SellPrice))
            .OrderBy(r => r.Product.NameAr, StringComparer.Ordinal).ThenBy(r => r.Batch.ExpiryDate)
            .ToList();

        return new PagedResult<PriceReviewItemDto>(
            items.Skip((page - 1) * pageSize).Take(pageSize).Select(r => new PriceReviewItemDto(
                r.Batch.Id, r.Product.Id, r.Product.Code, r.Product.NameAr, r.Product.NameEn, r.Product.CategoryNameAr,
                r.Batch.BatchNo, r.Batch.ExpiryDate, r.QtyBase,
                PackQuantity.Format(r.QtyBase, r.Product.Units.Select(u => (u.Name, u.Factor))),
                r.Product.Units.FirstOrDefault(u => u.Factor == r.Batch.PriceUnitFactor)?.Name ?? "",
                decimal.Round(r.Batch.UnitCostBase * r.Batch.PriceUnitFactor, 2, MidpointRounding.AwayFromZero),
                r.Batch.SellPrice,
                r.Product.OfficialPrice)).ToList(),
            items.Count, page, pageSize);
    }
}

public sealed class ChangePricesHandler(
    InventoryDbContext db,
    IActivityLog activity,
    ISharedSqlSession sqlSession,
    IBranchDirectory branches,
    IDocumentNumberGenerator numbers,
    ILicenceGuard licenceGuard,
    TimeProvider clock)
{
    /// <summary>All or nothing. Returns the number of the price change document.</summary>
    public async Task<Result<string>> Handle(ChangePricesRequest request, CancellationToken ct)
    {
        var licence = licenceGuard.EnsureWriteAllowed();
        if (!licence.IsSuccess)
        {
            return licence.Error!;
        }

        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null)
        {
            return Error.Validation("inventory.no_branch", "الفرع غير موجود");
        }

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        // Sales read prices under this lock, so no invoice mixes the old and the new price.
        await sqlSession.AcquireLockAsync(SqlLockNames.Stock(branch.Id), exclusive: true, ct);

        var wanted = request.Lines.GroupBy(l => l.BatchId).ToDictionary(g => g.Key, g => g.Last());
        var batches = await db.Batches
            .Where(b => b.BranchId == branch.Id && wanted.Keys.Contains(b.Id))
            .ToListAsync(ct);
        if (batches.Count != wanted.Count)
        {
            return Error.NotFound("inventory.batch_not_found", "التشغيلة غير موجودة في هذا الفرع");
        }

        if (batches.FirstOrDefault(b => b.SellPrice != wanted[b.Id].OldPrice) is { } stale)
        {
            return Error.Conflict("inventory.price_stale", $"سعر التشغيلة {stale.BatchNo} اتغير بعد ما فتحت الشاشة. حدّث الصفحة وراجع الأسعار");
        }

        var balances = await db.StockBalances.AsNoTracking()
            .Where(b => b.BranchId == branch.Id && wanted.Keys.Contains(b.BatchId))
            .ToDictionaryAsync(b => b.BatchId, b => b.QtyBase, ct);

        var now = clock.GetUtcNow();
        var change = new PriceChange
        {
            BranchId = branch.Id,
            Number = "",
            ChangedAt = now,
            Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
        };
        foreach (var batch in batches.OrderBy(b => b.ProductId))
        {
            decimal newPrice = decimal.Round(wanted[batch.Id].NewPrice, 2, MidpointRounding.AwayFromZero);
            if (newPrice == batch.SellPrice)
            {
                continue;
            }

            change.Lines.Add(new PriceChangeLine
            {
                BranchId = branch.Id,
                PriceChangeId = change.Id,
                LineNo = change.Lines.Count + 1,
                ProductId = batch.ProductId,
                BatchId = batch.Id,
                OldPrice = batch.SellPrice,
                NewPrice = newPrice,
                PriceUnitFactor = batch.PriceUnitFactor,
                QtyBase = balances.GetValueOrDefault(batch.Id),
            });
            batch.SellPrice = newPrice;
        }

        if (change.Lines.Count == 0)
        {
            return Error.Validation("inventory.price_unchanged", "مفيش أسعار اتغيرت");
        }

        change.Number = await numbers.NextNumberAsync(branch.Id, DocumentTypes.PriceChange, now, ct);
        db.PriceChanges.Add(change);
        await db.SaveChangesAsync(ct);
        await activity.RecordAsync(
            [
                new ActivityInput(
                    branch.Id, ActivityActions.PriceChanged,
                    change.Lines.Sum(l => (l.NewPrice - l.OldPrice) * l.QtyBase / l.PriceUnitFactor),
                    "price_change", change.Id, change.Number, $"{change.Lines.Count} تشغيلة، فرق قيمة المخزون"),
            ],
            ct);
        await tx.CommitAsync(ct);
        return change.Number;
    }
}

public sealed class ListPriceChangesHandler(InventoryDbContext db, IBranchDirectory branches, ICatalogLookup catalog)
{
    public async Task<PagedResult<PriceChangeListItemDto>> Handle(int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null)
        {
            return new PagedResult<PriceChangeListItemDto>([], 0, page, pageSize);
        }

        var query = db.PriceChanges.AsNoTracking().Where(c => c.BranchId == branch.Id);
        int total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(c => c.ChangedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(c => new PriceChangeListItemDto(c.Id, c.Number, c.ChangedAt, c.CreatedBy, c.Reason, c.Lines.Count))
            .ToListAsync(ct);
        return new PagedResult<PriceChangeListItemDto>(items, total, page, pageSize);
    }

    public async Task<Result<PriceChangeDetailDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var change = await db.PriceChanges.AsNoTracking().Include(c => c.Lines).FirstOrDefaultAsync(c => c.Id == id, ct);
        if (change is null)
        {
            return Error.NotFound("inventory.price_change_not_found", "تعديل الأسعار غير موجود");
        }

        var products = await catalog.GetProductsByIdsAsync(change.Lines.Select(l => l.ProductId).Distinct().ToList(), ct);
        var batchIds = change.Lines.Select(l => l.BatchId).ToList();
        var batches = await db.Batches.AsNoTracking().Where(b => batchIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        return new PriceChangeDetailDto(
            change.Id, change.Number, change.ChangedAt, change.CreatedBy, change.Reason,
            change.Lines.OrderBy(l => l.LineNo).Select(l =>
            {
                var p = products.GetValueOrDefault(l.ProductId);
                var b = batches.GetValueOrDefault(l.BatchId);
                return new PriceChangeLineDto(
                    p?.Code ?? "", p?.NameAr ?? "", p?.NameEn ?? "", b?.BatchNo ?? "-", b?.ExpiryDate, l.OldPrice, l.NewPrice,
                    PackQuantity.Format(l.QtyBase, (p?.Units ?? []).Select(u => (u.Name, u.Factor))));
            }).ToList());
    }
}
