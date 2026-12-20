using FluentValidation;
using Medix.Modules.Platform.Contracts;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Platform.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Platform.Features;

public sealed record TenantListItemDto(
    Guid Id,
    string Slug,
    string NameAr,
    string? NameEn,
    string? Phone,
    string Status,
    string? CurrentPlanNameAr,
    string? CurrentSubscriptionStatus,
    DateTimeOffset CreatedAt);

public sealed record TenantDetailDto(
    Guid Id,
    string Slug,
    string NameAr,
    string? NameEn,
    string? LegalName,
    string? TaxRegNo,
    string? CommercialRegNo,
    string? Phone,
    string? Email,
    string? LogoUrl,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<SubscriptionDto> Subscriptions);

public sealed record CreateTenantRequest(
    string Slug,
    string NameAr,
    string? NameEn,
    string? LegalName,
    string? TaxRegNo,
    string? CommercialRegNo,
    string? Phone,
    string? Email,
    string Status = TenantStatus.Trial,
    Guid? PlanId = null,
    int BranchesCount = 1,
    int TrialDays = 14,
    string? OwnerUserName = null,
    string? OwnerFullName = null,
    string? OwnerPassword = null);

public sealed record UpdateTenantRequest(
    string NameAr,
    string? NameEn,
    string? LegalName,
    string? TaxRegNo,
    string? CommercialRegNo,
    string? Phone,
    string? Email,
    string? LogoUrl,
    string Status);

public sealed record PlatformDashboardDto(
    int TotalTenants,
    int ActiveTenants,
    int TrialTenants,
    int SuspendedTenants,
    int TotalPlans);

public sealed class CreateTenantValidator : AbstractValidator<CreateTenantRequest>
{
    public CreateTenantValidator()
    {
        RuleFor(x => x.Slug).NotEmpty().MaximumLength(64).Matches("^[a-zA-Z0-9-]+$")
            .WithMessage("كود الصيدلية لازم يكون حروف إنجليزي وأرقام وشرطة بس");
        RuleFor(x => x.NameAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NameEn).MaximumLength(200);
        RuleFor(x => x.LegalName).MaximumLength(200);
        RuleFor(x => x.TaxRegNo).MaximumLength(50);
        RuleFor(x => x.CommercialRegNo).MaximumLength(50);
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.Email).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Status).Must(s => TenantStatus.All.Contains(s)).WithMessage("حالة الصيدلية غير صحيحة");
        RuleFor(x => x.BranchesCount).GreaterThanOrEqualTo(1);
        RuleFor(x => x.TrialDays).InclusiveBetween(1, 365);

        When(x => !string.IsNullOrWhiteSpace(x.OwnerUserName) || !string.IsNullOrWhiteSpace(x.OwnerPassword), () =>
        {
            RuleFor(x => x.OwnerUserName).NotEmpty().MaximumLength(64);
            RuleFor(x => x.OwnerFullName).NotEmpty().MaximumLength(200);
            RuleFor(x => x.OwnerPassword).NotEmpty().MinimumLength(8).MaximumLength(128);
        });
    }
}

public sealed class UpdateTenantValidator : AbstractValidator<UpdateTenantRequest>
{
    public UpdateTenantValidator()
    {
        RuleFor(x => x.NameAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NameEn).MaximumLength(200);
        RuleFor(x => x.LegalName).MaximumLength(200);
        RuleFor(x => x.TaxRegNo).MaximumLength(50);
        RuleFor(x => x.CommercialRegNo).MaximumLength(50);
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.Email).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.LogoUrl).MaximumLength(500);
        RuleFor(x => x.Status).Must(s => TenantStatus.All.Contains(s)).WithMessage("حالة الصيدلية غير صحيحة");
    }
}

public sealed class PlatformDashboardHandler(PlatformDbContext db)
{
    public async Task<PlatformDashboardDto> Handle(CancellationToken ct)
    {
        var counts = await db.Tenants.AsNoTracking()
            .GroupBy(t => t.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int plans = await db.Plans.AsNoTracking().CountAsync(ct);
        int CountOf(string status) => counts.FirstOrDefault(c => c.Status == status)?.Count ?? 0;

        return new PlatformDashboardDto(
            counts.Sum(c => c.Count),
            CountOf(TenantStatus.Active),
            CountOf(TenantStatus.Trial),
            CountOf(TenantStatus.Suspended),
            plans);
    }
}

public sealed class ListTenantsHandler(PlatformDbContext db)
{
    public async Task<IReadOnlyList<TenantListItemDto>> Handle(string? search, string? status, CancellationToken ct)
    {
        var query = db.Tenants.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status) && TenantStatus.All.Contains(status))
        {
            query = query.Where(t => t.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            query = query.Where(t => t.Slug.Contains(term) || t.NameAr.Contains(term) || (t.NameEn != null && t.NameEn.Contains(term)));
        }

        return await query
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new TenantListItemDto(
                t.Id,
                t.Slug,
                t.NameAr,
                t.NameEn,
                t.Phone,
                t.Status,
                db.Subscriptions
                    .Where(s => s.TenantId == t.Id)
                    .OrderByDescending(s => s.CurrentPeriodEnd)
                    .Select(s => s.Plan!.NameAr)
                    .FirstOrDefault(),
                db.Subscriptions
                    .Where(s => s.TenantId == t.Id)
                    .OrderByDescending(s => s.CurrentPeriodEnd)
                    .Select(s => s.Status)
                    .FirstOrDefault(),
                t.CreatedAt))
            .ToListAsync(ct);
    }
}

public sealed class GetTenantHandler(PlatformDbContext db)
{
    public async Task<Result<TenantDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct);
        if (tenant is null)
        {
            return Error.NotFound("platform.tenant_not_found", "الصيدلية غير موجودة");
        }

        var subscriptions = await db.Subscriptions.AsNoTracking()
            .Where(s => s.TenantId == id)
            .OrderByDescending(s => s.CurrentPeriodEnd)
            .ThenByDescending(s => s.CreatedAt)
            .Select(s => new SubscriptionDto(
                s.Id, s.TenantId, s.PlanId, s.Plan!.Code, s.Plan.NameAr,
                s.Status, s.TrialEndsAt, s.CurrentPeriodStart, s.CurrentPeriodEnd,
                s.BranchesCount, s.CreatedAt))
            .ToListAsync(ct);

        return new TenantDetailDto(
            tenant.Id, tenant.Slug, tenant.NameAr, tenant.NameEn, tenant.LegalName,
            tenant.TaxRegNo, tenant.CommercialRegNo, tenant.Phone, tenant.Email,
            tenant.LogoUrl, tenant.Status, tenant.CreatedAt, tenant.UpdatedAt, subscriptions);
    }
}

public sealed class CreateTenantHandler(
    PlatformDbContext db,
    TimeProvider clock,
    ITenantProvisioner? provisioner = null)
{
    public async Task<Result<TenantDetailDto>> Handle(CreateTenantRequest request, CancellationToken ct)
    {
        string slug = request.Slug.Trim().ToLowerInvariant();
        if (await db.Tenants.AnyAsync(t => t.Slug == slug, ct))
        {
            return Error.Conflict("platform.tenant_slug_exists", "كود الصيدلية مستخدم قبل كده");
        }

        Plan? plan = null;
        if (request.PlanId is { } planId && planId != Guid.Empty)
        {
            plan = await db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId, ct);
            if (plan is null)
            {
                return Error.NotFound("platform.plan_not_found", "الباقة غير موجودة");
            }
        }

        var tenant = new Tenant
        {
            Slug = slug,
            NameAr = request.NameAr.Trim(),
            NameEn = Clean(request.NameEn),
            LegalName = Clean(request.LegalName),
            TaxRegNo = Clean(request.TaxRegNo),
            CommercialRegNo = Clean(request.CommercialRegNo),
            Phone = Clean(request.Phone),
            Email = Clean(request.Email),
            Status = request.Status,
        };
        db.Tenants.Add(tenant);

        var subscriptions = new List<SubscriptionDto>();
        if (plan is not null)
        {
            var now = clock.GetUtcNow();
            bool isTrial = request.Status == TenantStatus.Trial;
            var sub = new Subscription
            {
                TenantId = tenant.Id,
                PlanId = plan.Id,
                Status = isTrial ? SubscriptionStatus.Trial : SubscriptionStatus.Active,
                TrialEndsAt = isTrial ? now.AddDays(request.TrialDays) : null,
                CurrentPeriodStart = now,
                CurrentPeriodEnd = isTrial ? now.AddDays(request.TrialDays) : now.AddMonths(1),
                BranchesCount = request.BranchesCount,
            };
            db.Subscriptions.Add(sub);
            await db.SaveChangesAsync(ct);

            subscriptions.Add(new SubscriptionDto(
                sub.Id, sub.TenantId, plan.Id, plan.Code, plan.NameAr,
                sub.Status, sub.TrialEndsAt, sub.CurrentPeriodStart, sub.CurrentPeriodEnd,
                sub.BranchesCount, sub.CreatedAt));
        }
        else
        {
            await db.SaveChangesAsync(ct);
        }

        if (provisioner is not null)
        {
            TenantOwnerSeed? owner = !string.IsNullOrWhiteSpace(request.OwnerUserName)
                && !string.IsNullOrWhiteSpace(request.OwnerFullName)
                && !string.IsNullOrWhiteSpace(request.OwnerPassword)
                ? new TenantOwnerSeed(request.OwnerUserName, request.OwnerFullName, request.OwnerPassword)
                : null;

            await provisioner.ProvisionNewTenantAsync(tenant.Id, owner, ct);
        }

        return new TenantDetailDto(
            tenant.Id, tenant.Slug, tenant.NameAr, tenant.NameEn, tenant.LegalName,
            tenant.TaxRegNo, tenant.CommercialRegNo, tenant.Phone, tenant.Email,
            tenant.LogoUrl, tenant.Status, tenant.CreatedAt, tenant.UpdatedAt, subscriptions);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class UpdateTenantHandler(PlatformDbContext db)
{
    public async Task<Result<TenantDetailDto>> Handle(Guid id, UpdateTenantRequest request, CancellationToken ct)
    {
        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (tenant is null)
        {
            return Error.NotFound("platform.tenant_not_found", "الصيدلية غير موجودة");
        }

        tenant.NameAr = request.NameAr.Trim();
        tenant.NameEn = Clean(request.NameEn);
        tenant.LegalName = Clean(request.LegalName);
        tenant.TaxRegNo = Clean(request.TaxRegNo);
        tenant.CommercialRegNo = Clean(request.CommercialRegNo);
        tenant.Phone = Clean(request.Phone);
        tenant.Email = Clean(request.Email);
        tenant.LogoUrl = Clean(request.LogoUrl);
        tenant.Status = request.Status;

        await db.SaveChangesAsync(ct);

        var subscriptions = await db.Subscriptions.AsNoTracking()
            .Where(s => s.TenantId == id)
            .OrderByDescending(s => s.CurrentPeriodEnd)
            .Select(s => new SubscriptionDto(
                s.Id, s.TenantId, s.PlanId, s.Plan!.Code, s.Plan.NameAr,
                s.Status, s.TrialEndsAt, s.CurrentPeriodStart, s.CurrentPeriodEnd,
                s.BranchesCount, s.CreatedAt))
            .ToListAsync(ct);

        return new TenantDetailDto(
            tenant.Id, tenant.Slug, tenant.NameAr, tenant.NameEn, tenant.LegalName,
            tenant.TaxRegNo, tenant.CommercialRegNo, tenant.Phone, tenant.Email,
            tenant.LogoUrl, tenant.Status, tenant.CreatedAt, tenant.UpdatedAt, subscriptions);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
