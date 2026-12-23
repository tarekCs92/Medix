using FluentValidation;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Sales.Features;

public sealed record HeldCartDto(
    Guid Id,
    Guid BranchId,
    string Label,
    string Payload,
    DateTimeOffset CreatedAt);

public sealed record SaveHeldCartRequest(
    Guid? BranchId,
    string? Label,
    string Payload,
    Guid? ReplacesId = null);

internal sealed class SaveHeldCartValidator : AbstractValidator<SaveHeldCartRequest>
{
    public SaveHeldCartValidator()
    {
        RuleFor(x => x.Label).MaximumLength(120);
        RuleFor(x => x.Payload).NotEmpty().WithMessage("السلة فارغة");
    }
}

public sealed class ListHeldCartsHandler(
    SalesDbContext db,
    IBranchDirectory branches,
    ITenantContext context)
{
    public async Task<IReadOnlyList<HeldCartDto>> Handle(Guid? branchId, CancellationToken ct)
    {
        if (context.UserId is not { } userId)
        {
            return [];
        }

        var branch = await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return [];
        }

        return await db.HeldCarts.AsNoTracking()
            .Where(h => h.BranchId == branch.Id && h.UserId == userId)
            .OrderByDescending(h => h.CreatedAt)
            .Select(h => new HeldCartDto(h.Id, h.BranchId, h.Label, h.Payload, h.CreatedAt))
            .ToListAsync(ct);
    }
}

public sealed class SaveHeldCartHandler(
    SalesDbContext db,
    IBranchDirectory branches,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<HeldCartDto>> Handle(SaveHeldCartRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId || context.UserId is not { } userId)
        {
            return Error.Unauthorized("sales.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
        if (branch is null || !branch.IsActive)
        {
            return Error.NotFound("sales.branch_not_found", "الفرع غير موجود أو غير نشط");
        }

        string label = string.IsNullOrWhiteSpace(request.Label)
            ? $"فاتورة معلقة {CairoTime.ToCairo(clock.GetUtcNow()):HH:mm}"
            : request.Label.Trim();

        var cart = new HeldCart
        {
            TenantId = tenantId,
            BranchId = branch.Id,
            UserId = userId,
            Label = label,
            Payload = request.Payload,
        };

        // Holding a resumed cart again moves it instead of leaving two copies in the list.
        if (request.ReplacesId is { } oldId
            && await db.HeldCarts.FirstOrDefaultAsync(h => h.Id == oldId && h.UserId == userId, ct) is { } old)
        {
            db.HeldCarts.Remove(old);
        }

        db.HeldCarts.Add(cart);
        await db.SaveChangesAsync(ct);

        return new HeldCartDto(cart.Id, cart.BranchId, cart.Label, cart.Payload, cart.CreatedAt);
    }
}

public sealed class DeleteHeldCartHandler(SalesDbContext db, ITenantContext context, IActivityLog activity)
{
    public async Task<Result> Handle(Guid id, CancellationToken ct)
    {
        var cart = await db.HeldCarts.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (cart is null)
        {
            return Error.NotFound("sales.held_cart_not_found", "الفاتورة المعلقة غير موجودة");
        }

        if (cart.UserId != context.UserId && !context.IsOwner)
        {
            return Error.Forbidden("sales.held_cart_forbidden", "لا تملك صلاحية حذف هذه الفاتورة المعلقة");
        }

        db.HeldCarts.Remove(cart);
        await db.SaveChangesAsync(ct);
        await activity.RecordAsync([new ActivityInput(cart.BranchId, ActivityActions.HeldCartDeleted, Details: cart.Label)], ct);
        return Result.Success();
    }
}
