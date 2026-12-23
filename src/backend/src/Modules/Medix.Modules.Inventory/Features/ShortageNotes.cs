using FluentValidation;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Inventory.Features;

public sealed record ShortageNoteDto(
    Guid Id,
    Guid? ProductId,
    string ItemName,
    int RequestCount,
    string? CustomerName,
    string? CustomerPhone,
    string? Notes,
    string Status,
    DateTimeOffset LastRequestedAt,
    int AvailableBase,
    string AvailableText);

public sealed record AddShortageNoteRequest(
    Guid? ProductId,
    string? ItemName,
    string? CustomerName = null,
    string? CustomerPhone = null,
    string? Notes = null);

internal sealed class AddShortageNoteValidator : AbstractValidator<AddShortageNoteRequest>
{
    public AddShortageNoteValidator()
    {
        RuleFor(x => x.ItemName).NotEmpty().When(x => x.ProductId is null).WithMessage("اكتب اسم الصنف الناقص");
        RuleFor(x => x.ItemName).MaximumLength(200);
        RuleFor(x => x.CustomerName).MaximumLength(120);
        RuleFor(x => x.CustomerPhone).MaximumLength(32);
        RuleFor(x => x.Notes).MaximumLength(300);
    }
}

public sealed class ListShortageNotesHandler(
    InventoryDbContext db,
    ICatalogLookup catalog,
    IBranchDirectory branches,
    TimeProvider clock)
{
    private const int MaxRows = 300;

    /// <summary>Notes that still need work, most requested first; with <paramref name="includeDone"/> the closed ones too.</summary>
    public async Task<IReadOnlyList<ShortageNoteDto>> Handle(Guid? branchId, bool includeDone, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return [];
        }

        var notes = await db.ShortageNotes.AsNoTracking()
            .Where(n => n.BranchId == branch.Id && (includeDone || n.Status != ShortageNoteStatus.Done))
            .OrderBy(n => n.Status == ShortageNoteStatus.Open ? 0 : n.Status == ShortageNoteStatus.Ordered ? 1 : 2)
            .ThenByDescending(n => n.RequestCount)
            .ThenByDescending(n => n.LastRequestedAt)
            .Take(MaxRows)
            .ToListAsync(ct);

        var productIds = notes.Where(n => n.ProductId.HasValue).Select(n => n.ProductId!.Value).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);
        var available = await StockAvailability.LoadAsync(db, branch.Id, CairoTime.Today(clock.GetUtcNow()), productIds, ct);

        return notes.Select(n =>
        {
            var product = n.ProductId is { } pid ? products.GetValueOrDefault(pid) : null;
            int qty = n.ProductId is { } id ? available.GetValueOrDefault(id) : 0;
            return new ShortageNoteDto(
                n.Id, n.ProductId, product?.NameAr ?? n.ItemName, n.RequestCount, n.CustomerName, n.CustomerPhone,
                n.Notes, n.Status, n.LastRequestedAt, qty,
                product is null ? "-" : PackQuantity.Format(qty, product.Units.Select(u => (u.Name, u.Factor))));
        }).ToList();
    }
}

public sealed class AddShortageNoteHandler(
    InventoryDbContext db,
    ICatalogLookup catalog,
    IBranchDirectory branches,
    ITenantContext context,
    TimeProvider clock)
{
    /// <summary>Adds the item to the notebook, or counts one more request when it is already there. Returns the count.</summary>
    public async Task<Result<int>> Handle(AddShortageNoteRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("inventory.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null)
        {
            return Error.NotFound("inventory.branch_not_found", "الفرع غير موجود أو غير نشط");
        }

        Guid? productId = request.ProductId is { } pid && pid != Guid.Empty ? pid : null;
        string name = request.ItemName?.Trim() ?? string.Empty;
        if (productId is { } id)
        {
            var product = (await catalog.GetProductsByIdsAsync([id], ct)).GetValueOrDefault(id);
            if (product is null)
            {
                return Error.NotFound("inventory.product_not_found", "الصنف غير موجود");
            }

            name = product.NameAr;
        }

        if (name.Length == 0)
        {
            return Error.Validation("inventory.shortage_name_required", "اكتب اسم الصنف الناقص");
        }

        string? customerName = Clean(request.CustomerName);
        string? customerPhone = Clean(request.CustomerPhone);

        // A named customer waits for the item, so their request keeps its own line.
        var note = await db.ShortageNotes.FirstOrDefaultAsync(
            n => n.BranchId == branch.Id
                && n.Status != ShortageNoteStatus.Done
                && n.CustomerName == customerName
                && n.CustomerPhone == customerPhone
                && (productId != null ? n.ProductId == productId : n.ProductId == null && n.ItemName == name),
            ct);

        if (note is null)
        {
            note = new ShortageNote
            {
                TenantId = tenantId,
                BranchId = branch.Id,
                ProductId = productId,
                ItemName = name,
                CustomerName = customerName,
                CustomerPhone = customerPhone,
            };
            db.ShortageNotes.Add(note);
        }
        else
        {
            note.RequestCount++;
        }

        note.Notes = Clean(request.Notes) ?? note.Notes;
        note.LastRequestedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return note.RequestCount;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class SetShortageNoteStatusHandler(InventoryDbContext db, IBranchDirectory branches)
{
    public async Task<Result> Handle(Guid id, string status, CancellationToken ct)
    {
        if (!ShortageNoteStatus.All.Contains(status))
        {
            return Error.Validation("inventory.shortage_status_invalid", "حالة غير معروفة");
        }

        var note = await db.ShortageNotes.FirstOrDefaultAsync(n => n.Id == id, ct);
        if (note is null || (await branches.ResolveBranchAsync(note.BranchId, ct)) is null)
        {
            return Error.NotFound("inventory.shortage_not_found", "السطر غير موجود في كشكول النواقص");
        }

        note.Status = status;
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class MarkShortagesOrderedHandler(InventoryDbContext db, IBranchDirectory branches)
{
    /// <summary>Open notebook lines of these products become "ordered" once they are on a purchase order.</summary>
    public async Task Handle(IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null || productIds.Count == 0)
        {
            return;
        }

        var notes = await db.ShortageNotes
            .Where(n => n.BranchId == branch.Id && n.Status == ShortageNoteStatus.Open && n.ProductId != null && productIds.Contains(n.ProductId.Value))
            .ToListAsync(ct);
        notes.ForEach(n => n.Status = ShortageNoteStatus.Ordered);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Sellable quantity per product in a branch: not blocked, not expired, above zero.</summary>
internal static class StockAvailability
{
    public static Task<Dictionary<Guid, int>> LoadAsync(
        InventoryDbContext db,
        Guid branchId,
        DateOnly today,
        IReadOnlyCollection<Guid>? productIds,
        CancellationToken ct) => (
            from sb in db.StockBalances.AsNoTracking()
            join b in db.Batches.AsNoTracking() on sb.BatchId equals b.Id
            where sb.BranchId == branchId
                && sb.QtyBase > 0
                && !b.IsBlocked
                && (b.ExpiryDate == null || b.ExpiryDate >= today)
                && (productIds == null || productIds.Contains(sb.ProductId))
            group sb by sb.ProductId into g
            select new { ProductId = g.Key, Qty = g.Sum(x => x.QtyBase) })
        .ToDictionaryAsync(x => x.ProductId, x => x.Qty, ct);
}
