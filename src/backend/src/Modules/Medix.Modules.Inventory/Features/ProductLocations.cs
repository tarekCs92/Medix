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

/// <summary>An empty shelf removes the location.</summary>
public sealed record SetShelfRequest(IReadOnlyList<Guid> ProductIds, string? Shelf);

public sealed record ShelfDto(string Shelf, int Products);

internal sealed class SetShelfValidator : AbstractValidator<SetShelfRequest>
{
    public SetShelfValidator()
    {
        RuleFor(x => x.ProductIds).NotEmpty().WithMessage("اختار صنف واحد على الأقل");
        RuleFor(x => x.ProductIds).Must(p => p is null || p.Count <= 1000).WithMessage("لحد 1000 صنف في المرة");
        RuleFor(x => x.Shelf).MaximumLength(ProductLocation.MaxShelfLength).WithMessage("اسم الرف أطول من المسموح");
    }
}

internal sealed class ProductLocations(InventoryDbContext db, ISharedSqlSession sqlSession) : IProductLocations
{
    public async Task<IReadOnlyDictionary<Guid, string>> GetShelvesAsync(
        Guid branchId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        if (productIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        await sqlSession.EnlistAsync(db, cancellationToken);
        return await db.ProductLocations.AsNoTracking()
            .Where(l => l.BranchId == branchId && productIds.Contains(l.ProductId))
            .ToDictionaryAsync(l => l.ProductId, l => l.Shelf, cancellationToken);
    }
}

public sealed class ListShelvesHandler(InventoryDbContext db, IBranchDirectory branches)
{
    public async Task<IReadOnlyList<ShelfDto>> Handle(Guid? branchId, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(branchId, ct);
        return branch is null
            ? []
            : await db.ProductLocations.AsNoTracking()
                .Where(l => l.BranchId == branch.Id)
                .GroupBy(l => l.Shelf)
                .OrderBy(g => g.Key)
                .Select(g => new ShelfDto(g.Key, g.Count()))
                .ToListAsync(ct);
    }
}

public sealed class SetShelfHandler(
    InventoryDbContext db,
    ICatalogLookup catalog,
    IBranchDirectory branches,
    IBranchWriterGuard writerGuard)
{
    /// <summary>Puts the products on one shelf. Returns the shelf name as stored, empty when it was removed.</summary>
    public async Task<Result<string>> Handle(SetShelfRequest request, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null)
        {
            return Error.Validation("inventory.no_branch", "الفرع غير موجود");
        }

        await writerGuard.EnsureWriterAsync(branch.Id, ct);
        string shelf = ProductLocation.NormalizeShelf(request.Shelf);
        var ids = request.ProductIds.Distinct().ToList();
        var known = await catalog.GetProductsByIdsAsync(ids, ct);
        if (known.Count != ids.Count)
        {
            return Error.NotFound("inventory.product_not_found", "الصنف غير موجود");
        }

        var existing = await db.ProductLocations
            .Where(l => l.BranchId == branch.Id && ids.Contains(l.ProductId))
            .ToDictionaryAsync(l => l.ProductId, ct);
        foreach (Guid id in ids)
        {
            existing.TryGetValue(id, out var location);
            if (shelf.Length == 0)
            {
                if (location is not null)
                {
                    db.ProductLocations.Remove(location);
                }
            }
            else if (location is null)
            {
                db.ProductLocations.Add(new ProductLocation { BranchId = branch.Id, ProductId = id, Shelf = shelf });
            }
            else
            {
                location.Shelf = shelf;
            }
        }

        await db.SaveChangesAsync(ct);
        return shelf;
    }
}
