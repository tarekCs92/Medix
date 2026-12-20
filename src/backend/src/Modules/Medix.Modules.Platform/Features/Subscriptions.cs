using FluentValidation;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Platform.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Platform.Features;

public sealed record SubscriptionDto(
    Guid Id,
    Guid TenantId,
    Guid PlanId,
    string PlanCode,
    string PlanNameAr,
    string Status,
    DateTimeOffset? TrialEndsAt,
    DateTimeOffset CurrentPeriodStart,
    DateTimeOffset CurrentPeriodEnd,
    int BranchesCount,
    DateTimeOffset CreatedAt);

public sealed record UpsertSubscriptionRequest(
    Guid? Id,
    Guid PlanId,
    string Status,
    DateTimeOffset? TrialEndsAt,
    DateTimeOffset CurrentPeriodStart,
    DateTimeOffset CurrentPeriodEnd,
    int BranchesCount);

public sealed class UpsertSubscriptionValidator : AbstractValidator<UpsertSubscriptionRequest>
{
    public UpsertSubscriptionValidator()
    {
        RuleFor(x => x.PlanId).NotEmpty();
        RuleFor(x => x.Status).Must(s => SubscriptionStatus.All.Contains(s))
            .WithMessage("حالة الاشتراك غير صحيحة");
        RuleFor(x => x.BranchesCount).GreaterThanOrEqualTo(1)
            .WithMessage("عدد الفروع لازم يكون 1 على الأقل");
        RuleFor(x => x.CurrentPeriodEnd).GreaterThan(x => x.CurrentPeriodStart)
            .WithMessage("تاريخ نهاية الفترة لازم يكون بعد تاريخ البداية");
    }
}

public sealed class ListTenantSubscriptionsHandler(PlatformDbContext db)
{
    public async Task<Result<IReadOnlyList<SubscriptionDto>>> Handle(Guid tenantId, CancellationToken ct)
    {
        if (!await db.Tenants.AnyAsync(t => t.Id == tenantId, ct))
        {
            return Error.NotFound("platform.tenant_not_found", "الصيدلية غير موجودة");
        }

        var items = await db.Subscriptions.AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .OrderByDescending(s => s.CurrentPeriodEnd)
            .ThenByDescending(s => s.CreatedAt)
            .Select(s => new SubscriptionDto(
                s.Id,
                s.TenantId,
                s.PlanId,
                s.Plan!.Code,
                s.Plan.NameAr,
                s.Status,
                s.TrialEndsAt,
                s.CurrentPeriodStart,
                s.CurrentPeriodEnd,
                s.BranchesCount,
                s.CreatedAt))
            .ToListAsync(ct);

        return items;
    }
}

public sealed class UpsertSubscriptionHandler(PlatformDbContext db)
{
    public async Task<Result<SubscriptionDto>> Handle(Guid tenantId, UpsertSubscriptionRequest request, CancellationToken ct)
    {
        if (!await db.Tenants.AnyAsync(t => t.Id == tenantId, ct))
        {
            return Error.NotFound("platform.tenant_not_found", "الصيدلية غير موجودة");
        }

        var plan = await db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == request.PlanId, ct);
        if (plan is null)
        {
            return Error.NotFound("platform.plan_not_found", "الباقة غير موجودة");
        }

        Subscription? subscription;
        if (request.Id is { } existingId && existingId != Guid.Empty)
        {
            subscription = await db.Subscriptions.FirstOrDefaultAsync(s => s.Id == existingId && s.TenantId == tenantId, ct);
            if (subscription is null)
            {
                return Error.NotFound("platform.subscription_not_found", "الاشتراك غير موجود");
            }

            subscription.PlanId = plan.Id;
            subscription.Status = request.Status;
            subscription.TrialEndsAt = request.TrialEndsAt;
            subscription.CurrentPeriodStart = request.CurrentPeriodStart;
            subscription.CurrentPeriodEnd = request.CurrentPeriodEnd;
            subscription.BranchesCount = request.BranchesCount;
        }
        else
        {
            subscription = new Subscription
            {
                TenantId = tenantId,
                PlanId = plan.Id,
                Status = request.Status,
                TrialEndsAt = request.TrialEndsAt,
                CurrentPeriodStart = request.CurrentPeriodStart,
                CurrentPeriodEnd = request.CurrentPeriodEnd,
                BranchesCount = request.BranchesCount,
            };
            db.Subscriptions.Add(subscription);
        }

        await db.SaveChangesAsync(ct);

        return new SubscriptionDto(
            subscription.Id,
            subscription.TenantId,
            plan.Id,
            plan.Code,
            plan.NameAr,
            subscription.Status,
            subscription.TrialEndsAt,
            subscription.CurrentPeriodStart,
            subscription.CurrentPeriodEnd,
            subscription.BranchesCount,
            subscription.CreatedAt);
    }
}
