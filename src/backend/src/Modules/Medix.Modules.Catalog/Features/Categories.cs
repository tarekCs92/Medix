using FluentValidation;
using Medix.Modules.Catalog.Domain;
using Medix.Modules.Catalog.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Catalog.Features;

public sealed record CategoryDto(
    Guid Id,
    string NameAr,
    string? NameEn,
    Guid? ParentId,
    string? ParentNameAr,
    int Sort,
    int ProductsCount);

public sealed record CreateCategoryRequest(string NameAr, string? NameEn, Guid? ParentId, int Sort = 0);

public sealed record UpdateCategoryRequest(string NameAr, string? NameEn, Guid? ParentId, int Sort = 0);

public sealed class CreateCategoryValidator : AbstractValidator<CreateCategoryRequest>
{
    public CreateCategoryValidator()
    {
        RuleFor(x => x.NameAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NameEn).MaximumLength(200);
        RuleFor(x => x.Sort).GreaterThanOrEqualTo(0);
    }
}

public sealed class UpdateCategoryValidator : AbstractValidator<UpdateCategoryRequest>
{
    public UpdateCategoryValidator()
    {
        RuleFor(x => x.NameAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NameEn).MaximumLength(200);
        RuleFor(x => x.Sort).GreaterThanOrEqualTo(0);
    }
}

public sealed class ListCategoriesHandler(CatalogDbContext db)
{
    public async Task<IReadOnlyList<CategoryDto>> Handle(CancellationToken ct)
    {
        var categories = await db.Categories.AsNoTracking()
            .OrderBy(c => c.Sort)
            .ThenBy(c => c.NameAr)
            .ToListAsync(ct);

        var counts = await db.Products.AsNoTracking()
            .Where(p => p.CategoryId != null)
            .GroupBy(p => p.CategoryId!.Value)
            .Select(g => new { CategoryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CategoryId, x => x.Count, ct);

        var names = categories.ToDictionary(c => c.Id, c => c.NameAr);

        return categories.Select(c => new CategoryDto(
            c.Id,
            c.NameAr,
            c.NameEn,
            c.ParentId,
            c.ParentId is { } pid && names.TryGetValue(pid, out string? pn) ? pn : null,
            c.Sort,
            counts.TryGetValue(c.Id, out int cnt) ? cnt : 0)).ToList();
    }
}

public sealed class GetCategoryHandler(CatalogDbContext db)
{
    public async Task<Result<CategoryDto>> Handle(Guid id, CancellationToken ct)
    {
        var cat = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
        if (cat is null)
        {
            return Error.NotFound("catalog.category_not_found", "التصنيف غير موجود");
        }

        string? parentName = cat.ParentId is { } pid
            ? await db.Categories.AsNoTracking().Where(c => c.Id == pid).Select(c => c.NameAr).FirstOrDefaultAsync(ct)
            : null;
        int productsCount = await db.Products.AsNoTracking().CountAsync(p => p.CategoryId == id, ct);

        return new CategoryDto(cat.Id, cat.NameAr, cat.NameEn, cat.ParentId, parentName, cat.Sort, productsCount);
    }
}

public sealed class CreateCategoryHandler(CatalogDbContext db)
{
    public async Task<Result<CategoryDto>> Handle(CreateCategoryRequest request, CancellationToken ct)
    {
        if (request.ParentId is { } parentId && !await db.Categories.AnyAsync(c => c.Id == parentId, ct))
        {
            return Error.Validation("catalog.invalid_parent", "التصنيف الأب غير موجود");
        }

        var category = new Category
        {
            NameAr = request.NameAr.Trim(),
            NameEn = string.IsNullOrWhiteSpace(request.NameEn) ? null : request.NameEn.Trim(),
            ParentId = request.ParentId,
            Sort = request.Sort,
        };

        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);

        string? parentName = category.ParentId is { } pid
            ? await db.Categories.AsNoTracking().Where(c => c.Id == pid).Select(c => c.NameAr).FirstOrDefaultAsync(ct)
            : null;

        return new CategoryDto(category.Id, category.NameAr, category.NameEn, category.ParentId, parentName, category.Sort, 0);
    }
}

public sealed class UpdateCategoryHandler(CatalogDbContext db)
{
    public async Task<Result<CategoryDto>> Handle(Guid id, UpdateCategoryRequest request, CancellationToken ct)
    {
        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (category is null)
        {
            return Error.NotFound("catalog.category_not_found", "التصنيف غير موجود");
        }

        if (request.ParentId == id)
        {
            return Error.Validation("catalog.invalid_parent", "التصنيف مينفعش يكون أب لنفسه");
        }

        if (request.ParentId is { } parentId)
        {
            var all = await db.Categories.AsNoTracking()
                .Select(c => new { c.Id, c.ParentId })
                .ToDictionaryAsync(c => c.Id, c => c.ParentId, ct);

            if (!all.ContainsKey(parentId))
            {
                return Error.Validation("catalog.invalid_parent", "التصنيف الأب غير موجود");
            }

            // Detect circular parent reference.
            Guid? cursor = parentId;
            while (cursor is { } cid)
            {
                if (cid == id)
                {
                    return Error.Validation("catalog.circular_parent", "مينفعش تعمل علاقة دائرية بين التصنيفات");
                }

                cursor = all.TryGetValue(cid, out var next) ? next : null;
            }
        }

        category.NameAr = request.NameAr.Trim();
        category.NameEn = string.IsNullOrWhiteSpace(request.NameEn) ? null : request.NameEn.Trim();
        category.ParentId = request.ParentId;
        category.Sort = request.Sort;

        await db.SaveChangesAsync(ct);

        string? parentName = category.ParentId is { } pid
            ? await db.Categories.AsNoTracking().Where(c => c.Id == pid).Select(c => c.NameAr).FirstOrDefaultAsync(ct)
            : null;
        int productsCount = await db.Products.AsNoTracking().CountAsync(p => p.CategoryId == id, ct);

        return new CategoryDto(category.Id, category.NameAr, category.NameEn, category.ParentId, parentName, category.Sort, productsCount);
    }
}

public sealed class DeleteCategoryHandler(CatalogDbContext db)
{
    public async Task<Result> Handle(Guid id, CancellationToken ct)
    {
        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (category is null)
        {
            return Error.NotFound("catalog.category_not_found", "التصنيف غير موجود");
        }

        if (await db.Categories.AnyAsync(c => c.ParentId == id, ct))
        {
            return Error.Conflict("catalog.category_has_children", "مينفعش تحذف تصنيف جواه تصنيفات فرعية");
        }

        if (await db.Products.AnyAsync(p => p.CategoryId == id, ct))
        {
            return Error.Conflict("catalog.category_has_products", "مينفعش تحذف تصنيف مربوط بأصناف");
        }

        db.Categories.Remove(category);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
