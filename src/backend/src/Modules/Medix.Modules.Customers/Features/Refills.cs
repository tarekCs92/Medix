using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Customers.Infrastructure;
using Medix.Modules.Identity.Contracts;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Customers.Features;

public sealed record RefillItemDto(
    Guid Id,
    Guid CustomerId,
    Guid ProductId,
    string ProductCode,
    string ProductNameAr,
    string ProductNameEn,
    Guid UnitId,
    string UnitName,
    decimal Qty,
    int QtyBase,
    int IntervalDays,
    DateOnly NextDueOn,
    DateTimeOffset? LastDispensedAt,
    DateTimeOffset? LastRemindedAt,
    string? Note);

public sealed record RefillCustomerDto(Guid CustomerId, string Name, string? Phone, IReadOnlyList<RefillItemDto> Items)
{
    public DateOnly? FirstDue => Items.Count == 0 ? null : Items.Min(i => i.NextDueOn);

    /// <summary>Reminded for this round: after the reminder nothing was dispensed.</summary>
    public DateTimeOffset? RemindedAt => Items.Count > 0 && Items.All(i => i.LastRemindedAt is not null) ? Items.Max(i => i.LastRemindedAt) : null;
}

public sealed record SaveRefillLine(Guid ProductId, Guid UnitId, decimal Qty, int IntervalDays, DateOnly? NextDueOn, string? Note);

/// <summary>The customer's whole list as it is on the screen: lines that are gone are removed.</summary>
public sealed record SaveRefillsRequest(IReadOnlyList<SaveRefillLine> Lines);

internal sealed class RefillService(CustomersDbContext db, ISharedSqlSession sqlSession) : IRefillService
{
    public async Task MarkDispensedAsync(
        Guid branchId, Guid customerId, IReadOnlyList<DispensedItem> items, DateTimeOffset occurredAt, CancellationToken cancellationToken)
    {
        await sqlSession.EnlistAsync(db, cancellationToken);
        var sold = items.GroupBy(i => i.ProductId).ToDictionary(g => g.Key, g => g.Sum(x => x.QtyBase));
        var refills = await db.Refills
            .Where(r => r.BranchId == branchId && r.CustomerId == customerId && sold.Keys.Contains(r.ProductId))
            .ToListAsync(cancellationToken);
        if (refills.Count == 0)
        {
            return;
        }

        var today = CairoTime.Today(occurredAt);
        foreach (var refill in refills)
        {
            refill.NextDueOn = RefillSchedule.NextDue(
                today, refill.NextDueOn, refill.LastDispensedAt is not null, refill.IntervalDays, refill.QtyBase, sold[refill.ProductId]);
            refill.LastDispensedAt = occurredAt;
            refill.LastRemindedAt = null;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<int> CountDueCustomersAsync(Guid branchId, DateOnly dueBy, CancellationToken cancellationToken) =>
        db.Refills.AsNoTracking()
            .Where(r => r.BranchId == branchId && r.NextDueOn <= dueBy)
            .Select(r => r.CustomerId)
            .Distinct()
            .CountAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, int>> CountDueAsync(
        Guid branchId, IReadOnlyCollection<Guid> customerIds, DateOnly dueBy, CancellationToken cancellationToken) =>
        await db.Refills.AsNoTracking()
            .Where(r => r.BranchId == branchId && r.NextDueOn <= dueBy && customerIds.Contains(r.CustomerId))
            .GroupBy(r => r.CustomerId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
}

public sealed class ListRefillsHandler(CustomersDbContext db, ICatalogLookup catalog, IBranchDirectory branches)
{
    /// <summary>Customers with something due by the date, the longest waiting first.</summary>
    public async Task<IReadOnlyList<RefillCustomerDto>> DueAsync(DateOnly dueBy, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        return branch is null
            ? []
            : await LoadAsync(db.Refills.Where(r => r.BranchId == branch.Id && r.NextDueOn <= dueBy), ct);
    }

    /// <summary>The customer's whole list; empty list when the customer has none yet.</summary>
    public async Task<Result<RefillCustomerDto>> ForCustomerAsync(Guid customerId, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (branch is null || customer is null)
        {
            return Error.NotFound("customers.not_found", "العميل غير موجود");
        }

        var list = await LoadAsync(db.Refills.Where(r => r.BranchId == branch.Id && r.CustomerId == customerId), ct);
        return list.FirstOrDefault() ?? new RefillCustomerDto(customer.Id, customer.Name, customer.Phone, []);
    }

    private async Task<IReadOnlyList<RefillCustomerDto>> LoadAsync(IQueryable<CustomerRefill> query, CancellationToken ct)
    {
        var rows = await query.AsNoTracking().ToListAsync(ct);
        var customerIds = rows.Select(r => r.CustomerId).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id) && c.IsActive)
            .Select(c => new { c.Id, c.Name, c.Phone })
            .ToListAsync(ct);
        var products = await catalog.GetProductsByIdsAsync(rows.Select(r => r.ProductId).Distinct().ToList(), ct);
        var byCustomer = rows.ToLookup(r => r.CustomerId);

        return customers
            .Select(c => new RefillCustomerDto(c.Id, c.Name, c.Phone, byCustomer[c.Id]
                .OrderBy(r => r.NextDueOn)
                .Select(r =>
                {
                    var p = products.GetValueOrDefault(r.ProductId);
                    return new RefillItemDto(
                        r.Id, r.CustomerId, r.ProductId, p?.Code ?? "", p?.NameAr ?? "-", p?.NameEn ?? "-",
                        r.UnitId, p?.Units.FirstOrDefault(u => u.Id == r.UnitId)?.Name ?? "-", r.Qty, r.QtyBase,
                        r.IntervalDays, r.NextDueOn, r.LastDispensedAt, r.LastRemindedAt, r.Note);
                })
                .ToList()))
            .OrderBy(c => c.FirstDue).ThenBy(c => c.Name, StringComparer.Ordinal)
            .ToList();
    }
}

public sealed class SaveRefillsHandler(
    CustomersDbContext db,
    ICatalogLookup catalog,
    IBranchDirectory branches,
    IBranchWriterGuard writerGuard,
    TimeProvider clock)
{
    public async Task<Result> Handle(Guid customerId, SaveRefillsRequest request, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null || !await db.Customers.AnyAsync(c => c.Id == customerId, ct))
        {
            return Error.NotFound("customers.not_found", "العميل غير موجود");
        }

        if (request.Lines.GroupBy(l => l.ProductId).Any(g => g.Count() > 1))
        {
            return Error.Validation("customers.refill_duplicate", "في صنف متكرر في القايمة");
        }

        await writerGuard.EnsureWriterAsync(branch.Id, ct);
        var products = await catalog.GetProductsByIdsAsync(request.Lines.Select(l => l.ProductId).ToList(), ct);
        var existing = await db.Refills
            .Where(r => r.BranchId == branch.Id && r.CustomerId == customerId)
            .ToDictionaryAsync(r => r.ProductId, ct);
        var today = CairoTime.Today(clock.GetUtcNow());

        foreach (var line in request.Lines)
        {
            if (!products.TryGetValue(line.ProductId, out var product)
                || product.Units.FirstOrDefault(u => u.Id == line.UnitId) is not { } unit)
            {
                return Error.NotFound("customers.refill_product", "الصنف أو الوحدة مش موجودين");
            }

            decimal raw = line.Qty * unit.Factor;
            if (raw <= 0m || raw > 1_000_000m || raw != decimal.Truncate(raw))
            {
                return Error.Validation("customers.refill_qty", $"كمية {product.NameAr} مش صحيحة");
            }

            if (line.IntervalDays is < 1 or > RefillSchedule.MaxIntervalDays)
            {
                return Error.Validation("customers.refill_interval", $"مدة {product.NameAr} لازم تكون من يوم لـ {RefillSchedule.MaxIntervalDays} يوم");
            }

            if (line.Note?.Length > 200)
            {
                return Error.Validation("customers.refill_note", "الملاحظة أطول من 200 حرف");
            }

            if (!existing.Remove(line.ProductId, out var refill))
            {
                refill = new CustomerRefill { BranchId = branch.Id, CustomerId = customerId, ProductId = line.ProductId };
                db.Refills.Add(refill);
            }

            var due = line.NextDueOn ?? today.AddDays(line.IntervalDays);
            if (refill.NextDueOn != due)
            {
                refill.LastRemindedAt = null;
            }

            refill.UnitId = unit.Id;
            refill.UnitFactor = unit.Factor;
            refill.Qty = line.Qty;
            refill.QtyBase = (int)raw;
            refill.IntervalDays = line.IntervalDays;
            refill.NextDueOn = due;
            refill.Note = string.IsNullOrWhiteSpace(line.Note) ? null : line.Note.Trim();
        }

        db.Refills.RemoveRange(existing.Values);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class MarkRemindedHandler(
    CustomersDbContext db, IBranchDirectory branches, IBranchWriterGuard writerGuard, TimeProvider clock)
{
    /// <summary>Marks what is due now as reminded, so the next colleague does not call the customer again.</summary>
    public async Task<Result> Handle(Guid customerId, DateOnly dueBy, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null)
        {
            return Error.Validation("customers.no_branch", "الفرع غير موجود");
        }

        await writerGuard.EnsureWriterAsync(branch.Id, ct);
        var due = await db.Refills
            .Where(r => r.BranchId == branch.Id && r.CustomerId == customerId && r.NextDueOn <= dueBy)
            .ToListAsync(ct);
        foreach (var refill in due)
        {
            refill.LastRemindedAt = clock.GetUtcNow();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
