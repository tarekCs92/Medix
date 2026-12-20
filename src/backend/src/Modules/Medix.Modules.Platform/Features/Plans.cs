using System.Text.Json;
using FluentValidation;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Platform.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Platform.Features;

public sealed record PlanDto(
    Guid Id,
    string Code,
    string NameAr,
    string? NameEn,
    int? MaxBranches,
    string Features,
    decimal MonthlyPricePerBranch,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static PlanDto From(Plan p) => new(
        p.Id, p.Code, p.NameAr, p.NameEn, p.MaxBranches, p.Features,
        p.MonthlyPricePerBranch, p.IsActive, p.CreatedAt, p.UpdatedAt);
}

public sealed record CreatePlanRequest(
    string Code,
    string NameAr,
    string? NameEn,
    int? MaxBranches,
    string? Features,
    decimal MonthlyPricePerBranch,
    bool IsActive = true);

public sealed record UpdatePlanRequest(
    string NameAr,
    string? NameEn,
    int? MaxBranches,
    string? Features,
    decimal MonthlyPricePerBranch,
    bool IsActive);

internal static class JsonValidation
{
    public static bool IsValidJsonObject(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        try
        {
            using var doc = JsonDocument.Parse(value);
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

public sealed class CreatePlanValidator : AbstractValidator<CreatePlanRequest>
{
    public CreatePlanValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(32).Matches("^[a-zA-Z0-9_-]+$")
            .WithMessage("كود الباقة لازم يكون حروف إنجليزي وأرقام وشرطة بس");
        RuleFor(x => x.NameAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NameEn).MaximumLength(200);
        RuleFor(x => x.MaxBranches).GreaterThan(0).When(x => x.MaxBranches.HasValue)
            .WithMessage("عدد الفروع لازم يكون أكبر من صفر أو فاضي لغير محدود");
        RuleFor(x => x.MonthlyPricePerBranch).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Features).Must(JsonValidation.IsValidJsonObject)
            .WithMessage("صيغة المميزات (JSON) غير صحيحة");
    }
}

public sealed class UpdatePlanValidator : AbstractValidator<UpdatePlanRequest>
{
    public UpdatePlanValidator()
    {
        RuleFor(x => x.NameAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NameEn).MaximumLength(200);
        RuleFor(x => x.MaxBranches).GreaterThan(0).When(x => x.MaxBranches.HasValue)
            .WithMessage("عدد الفروع لازم يكون أكبر من صفر أو فاضي لغير محدود");
        RuleFor(x => x.MonthlyPricePerBranch).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Features).Must(JsonValidation.IsValidJsonObject)
            .WithMessage("صيغة المميزات (JSON) غير صحيحة");
    }
}

public sealed class ListPlansHandler(PlatformDbContext db)
{
    public async Task<IReadOnlyList<PlanDto>> Handle(CancellationToken ct) =>
        await db.Plans.AsNoTracking()
            .OrderBy(p => p.MonthlyPricePerBranch)
            .ThenBy(p => p.Code)
            .Select(p => PlanDto.From(p))
            .ToListAsync(ct);
}

public sealed class GetPlanHandler(PlatformDbContext db)
{
    public async Task<Result<PlanDto>> Handle(Guid id, CancellationToken ct)
    {
        var plan = await db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        return plan is null
            ? Error.NotFound("platform.plan_not_found", "الباقة غير موجودة")
            : PlanDto.From(plan);
    }
}

public sealed class CreatePlanHandler(PlatformDbContext db)
{
    public async Task<Result<PlanDto>> Handle(CreatePlanRequest request, CancellationToken ct)
    {
        string code = Plan.NormalizeCode(request.Code);
        if (await db.Plans.AnyAsync(p => p.Code == code, ct))
        {
            return Error.Conflict("platform.plan_code_exists", "كود الباقة مستخدم قبل كده");
        }

        var plan = new Plan
        {
            Code = code,
            NameAr = request.NameAr.Trim(),
            NameEn = string.IsNullOrWhiteSpace(request.NameEn) ? null : request.NameEn.Trim(),
            MaxBranches = request.MaxBranches,
            Features = string.IsNullOrWhiteSpace(request.Features) ? "{}" : request.Features.Trim(),
            MonthlyPricePerBranch = request.MonthlyPricePerBranch,
            IsActive = request.IsActive,
        };

        db.Plans.Add(plan);
        await db.SaveChangesAsync(ct);
        return PlanDto.From(plan);
    }
}

public sealed class UpdatePlanHandler(PlatformDbContext db)
{
    public async Task<Result<PlanDto>> Handle(Guid id, UpdatePlanRequest request, CancellationToken ct)
    {
        var plan = await db.Plans.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (plan is null)
        {
            return Error.NotFound("platform.plan_not_found", "الباقة غير موجودة");
        }

        plan.NameAr = request.NameAr.Trim();
        plan.NameEn = string.IsNullOrWhiteSpace(request.NameEn) ? null : request.NameEn.Trim();
        plan.MaxBranches = request.MaxBranches;
        plan.Features = string.IsNullOrWhiteSpace(request.Features) ? "{}" : request.Features.Trim();
        plan.MonthlyPricePerBranch = request.MonthlyPricePerBranch;
        plan.IsActive = request.IsActive;

        await db.SaveChangesAsync(ct);
        return PlanDto.From(plan);
    }
}
