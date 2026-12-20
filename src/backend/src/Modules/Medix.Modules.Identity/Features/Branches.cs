using System.Text.Json;
using FluentValidation;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Platform.Contracts;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Identity.Features;

public sealed record BranchDto(
    Guid Id,
    string Code,
    string Name,
    string? Address,
    string? City,
    string? Area,
    string? Phone,
    string OperationMode,
    bool IsMain,
    bool IsActive,
    string Settings,
    DateTimeOffset CreatedAt)
{
    public static BranchDto From(Branch b) => new(
        b.Id, b.Code, b.Name, b.Address, b.City, b.Area, b.Phone,
        b.OperationMode, b.IsMain, b.IsActive, b.Settings, b.CreatedAt);
}

public sealed record CreateBranchRequest(
    string Code,
    string Name,
    string? Address,
    string? City,
    string? Area,
    string? Phone,
    string OperationMode = BranchOperationMode.Edge,
    bool IsMain = false,
    string? Settings = null);

public sealed record UpdateBranchRequest(
    string Name,
    string? Address,
    string? City,
    string? Area,
    string? Phone,
    string OperationMode,
    bool IsMain,
    bool IsActive,
    string? Settings);

internal static class BranchJsonValidation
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

public sealed class CreateBranchValidator : AbstractValidator<CreateBranchRequest>
{
    public CreateBranchValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(16).Matches("^[a-zA-Z0-9-]+$")
            .WithMessage("كود الفرع لازم يكون حروف إنجليزي وأرقام بس (مثال: B01)");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Address).MaximumLength(300);
        RuleFor(x => x.City).MaximumLength(100);
        RuleFor(x => x.Area).MaximumLength(100);
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.OperationMode).Must(m => BranchOperationMode.All.Contains(m))
            .WithMessage("وضع تشغيل الفرع غير صحيح");
        RuleFor(x => x.Settings).Must(BranchJsonValidation.IsValidJsonObject)
            .WithMessage("صيغة الإعدادات (JSON) غير صحيحة");
    }
}

public sealed class UpdateBranchValidator : AbstractValidator<UpdateBranchRequest>
{
    public UpdateBranchValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Address).MaximumLength(300);
        RuleFor(x => x.City).MaximumLength(100);
        RuleFor(x => x.Area).MaximumLength(100);
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.OperationMode).Must(m => BranchOperationMode.All.Contains(m))
            .WithMessage("وضع تشغيل الفرع غير صحيح");
        RuleFor(x => x.Settings).Must(BranchJsonValidation.IsValidJsonObject)
            .WithMessage("صيغة الإعدادات (JSON) غير صحيحة");
    }
}

public sealed class ListBranchesHandler(IdentityDbContext db)
{
    public async Task<IReadOnlyList<BranchDto>> Handle(CancellationToken ct) =>
        await db.Branches.AsNoTracking()
            .OrderByDescending(b => b.IsMain)
            .ThenBy(b => b.Code)
            .Select(b => BranchDto.From(b))
            .ToListAsync(ct);
}

public sealed class GetBranchHandler(IdentityDbContext db)
{
    public async Task<Result<BranchDto>> Handle(Guid id, CancellationToken ct)
    {
        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct);
        return branch is null
            ? Error.NotFound("identity.branch_not_found", "الفرع غير موجود")
            : BranchDto.From(branch);
    }
}

public sealed class CreateBranchHandler(IdentityDbContext db, ITenantDirectory tenants, ITenantContext context)
{
    public async Task<Result<BranchDto>> Handle(CreateBranchRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("identity.no_tenant", "غير مسموح");
        }

        string code = Branch.NormalizeCode(request.Code);
        if (await db.Branches.AnyAsync(b => b.Code == code, ct))
        {
            return Error.Conflict("identity.branch_code_exists", "كود الفرع مستخدم قبل كده");
        }

        int? maxBranches = await tenants.GetMaxBranchesAsync(tenantId, ct);
        if (maxBranches is { } limit)
        {
            int activeCount = await db.Branches.CountAsync(b => b.IsActive, ct);
            if (activeCount >= limit)
            {
                return Error.Conflict(
                    "identity.branch_limit_reached",
                    $"وصلت للحد الأقصى للفروع في باقتك ({limit})");
            }
        }

        bool hasAnyBranch = await db.Branches.AnyAsync(ct);
        bool isMain = request.IsMain || !hasAnyBranch;
        if (isMain && hasAnyBranch)
        {
            await ClearMainAsync(null, ct);
        }

        var branch = new Branch
        {
            Code = code,
            Name = request.Name.Trim(),
            Address = Clean(request.Address),
            City = Clean(request.City),
            Area = Clean(request.Area),
            Phone = Clean(request.Phone),
            OperationMode = request.OperationMode,
            IsMain = isMain,
            IsActive = true,
            Settings = string.IsNullOrWhiteSpace(request.Settings) ? Branch.DefaultSettings : request.Settings.Trim(),
        };

        db.Branches.Add(branch);
        await db.SaveChangesAsync(ct);
        return BranchDto.From(branch);
    }

    private async Task ClearMainAsync(Guid? exceptId, CancellationToken ct)
    {
        var mains = await db.Branches
            .Where(b => b.IsMain && (exceptId == null || b.Id != exceptId))
            .ToListAsync(ct);
        foreach (var b in mains)
        {
            b.IsMain = false;
        }
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class UpdateBranchHandler(IdentityDbContext db, ITenantDirectory tenants, ITenantContext context)
{
    public async Task<Result<BranchDto>> Handle(Guid id, UpdateBranchRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("identity.no_tenant", "غير مسموح");
        }

        var branch = await db.Branches.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (branch is null)
        {
            return Error.NotFound("identity.branch_not_found", "الفرع غير موجود");
        }

        if (!request.IsActive && branch.IsActive)
        {
            int otherActive = await db.Branches.CountAsync(b => b.IsActive && b.Id != id, ct);
            if (otherActive == 0)
            {
                return Error.Conflict("identity.last_active_branch", "مينفعش توقف آخر فرع شغال في الصيدلية");
            }
        }
        else if (request.IsActive && !branch.IsActive)
        {
            int? maxBranches = await tenants.GetMaxBranchesAsync(tenantId, ct);
            if (maxBranches is { } limit)
            {
                int activeCount = await db.Branches.CountAsync(b => b.IsActive, ct);
                if (activeCount >= limit)
                {
                    return Error.Conflict(
                        "identity.branch_limit_reached",
                        $"وصلت للحد الأقصى للفروع في باقتك ({limit})");
                }
            }
        }

        if (request.IsMain && !branch.IsMain)
        {
            var mains = await db.Branches.Where(b => b.IsMain && b.Id != id).ToListAsync(ct);
            foreach (var m in mains)
            {
                m.IsMain = false;
            }
        }

        branch.Name = request.Name.Trim();
        branch.Address = Clean(request.Address);
        branch.City = Clean(request.City);
        branch.Area = Clean(request.Area);
        branch.Phone = Clean(request.Phone);
        branch.OperationMode = request.OperationMode;
        branch.IsMain = request.IsMain;
        branch.IsActive = request.IsActive;
        branch.Settings = string.IsNullOrWhiteSpace(request.Settings) ? Branch.DefaultSettings : request.Settings.Trim();

        await db.SaveChangesAsync(ct);
        return BranchDto.From(branch);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
