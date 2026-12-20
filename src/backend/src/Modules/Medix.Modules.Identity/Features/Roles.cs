using FluentValidation;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Identity.Features;

public sealed record RoleDto(
    Guid Id,
    string Name,
    string? Description,
    bool IsSystem,
    IReadOnlyList<string> Permissions);

public sealed record CreateRoleRequest(string Name, string? Description, IReadOnlyList<string> Permissions);

public sealed record UpdateRoleRequest(string Name, string? Description, IReadOnlyList<string> Permissions);

public sealed class CreateRoleValidator : AbstractValidator<CreateRoleRequest>
{
    public CreateRoleValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(300);
        RuleFor(x => x.Permissions).NotNull();
        RuleForEach(x => x.Permissions).Must(Permissions.IsValid)
            .WithMessage("صلاحية غير معروفة");
    }
}

public sealed class UpdateRoleValidator : AbstractValidator<UpdateRoleRequest>
{
    public UpdateRoleValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(300);
        RuleFor(x => x.Permissions).NotNull();
        RuleForEach(x => x.Permissions).Must(Permissions.IsValid)
            .WithMessage("صلاحية غير معروفة");
    }
}

public sealed class ListRolesHandler(IdentityDbContext db)
{
    public async Task<IReadOnlyList<RoleDto>> Handle(CancellationToken ct) =>
        await db.Roles.AsNoTracking()
            .OrderByDescending(r => r.IsSystem)
            .ThenBy(r => r.Name)
            .Select(r => new RoleDto(
                r.Id,
                r.Name,
                r.Description,
                r.IsSystem,
                r.Permissions.Select(p => p.Permission).OrderBy(p => p).ToList()))
            .ToListAsync(ct);
}

public sealed class GetRoleHandler(IdentityDbContext db)
{
    public async Task<Result<RoleDto>> Handle(Guid id, CancellationToken ct)
    {
        var role = await db.Roles.AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new RoleDto(
                r.Id,
                r.Name,
                r.Description,
                r.IsSystem,
                r.Permissions.Select(p => p.Permission).OrderBy(p => p).ToList()))
            .FirstOrDefaultAsync(ct);

        return role is null
            ? Error.NotFound("identity.role_not_found", "الدور غير موجود")
            : role;
    }
}

public sealed class CreateRoleHandler(IdentityDbContext db, ITenantContext context)
{
    public async Task<Result<RoleDto>> Handle(CreateRoleRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("identity.no_tenant", "غير مسموح");
        }

        string name = request.Name.Trim();
        if (await db.Roles.AnyAsync(r => r.TenantId == tenantId && r.Name == name, ct))
        {
            return Error.Conflict("identity.role_name_exists", "اسم الدور مستخدم قبل كده");
        }

        var distinctPermissions = request.Permissions.Distinct(StringComparer.Ordinal).OrderBy(p => p).ToList();
        var role = new Role
        {
            TenantId = tenantId,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            IsSystem = false,
            Permissions = distinctPermissions.Select(p => new RolePermission { Permission = p }).ToList(),
        };

        db.Roles.Add(role);
        await db.SaveChangesAsync(ct);
        return new RoleDto(role.Id, role.Name, role.Description, role.IsSystem, distinctPermissions);
    }
}

public sealed class UpdateRoleHandler(IdentityDbContext db, ITenantContext context, TimeProvider clock)
{
    public async Task<Result<RoleDto>> Handle(Guid id, UpdateRoleRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("identity.no_tenant", "غير مسموح");
        }

        var role = await db.Roles
            .Include(r => r.Permissions)
            .FirstOrDefaultAsync(r => r.Id == id && r.TenantId == tenantId, ct);

        if (role is null)
        {
            bool isSystem = await db.Roles.AnyAsync(r => r.Id == id && r.IsSystem, ct);
            return isSystem
                ? Error.Forbidden("identity.system_role_readonly", "الأدوار الأساسية للنظام غير قابلة للتعديل")
                : Error.NotFound("identity.role_not_found", "الدور غير موجود");
        }

        if (role.IsSystem)
        {
            return Error.Forbidden("identity.system_role_readonly", "الأدوار الأساسية للنظام غير قابلة للتعديل");
        }

        string name = request.Name.Trim();
        if (await db.Roles.AnyAsync(r => r.TenantId == tenantId && r.Id != id && r.Name == name, ct))
        {
            return Error.Conflict("identity.role_name_exists", "اسم الدور مستخدم قبل كده");
        }

        role.Name = name;
        role.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();

        var desired = request.Permissions.Distinct(StringComparer.Ordinal).OrderBy(p => p).ToHashSet(StringComparer.Ordinal);
        var existing = role.Permissions.Select(p => p.Permission).ToHashSet(StringComparer.Ordinal);
        bool permissionsChanged = !desired.SetEquals(existing);

        if (permissionsChanged)
        {
            foreach (var remove in role.Permissions.Where(p => !desired.Contains(p.Permission)).ToList())
            {
                db.RolePermissions.Remove(remove);
            }

            foreach (var add in desired.Where(p => !existing.Contains(p)))
            {
                role.Permissions.Add(new RolePermission { RoleId = role.Id, Permission = add });
            }

            // Invalidate active tokens/cookies for every user assigned to this role.
            var affectedUserIds = await db.UserRoles
                .Where(ur => ur.RoleId == role.Id)
                .Select(ur => ur.UserId)
                .ToListAsync(ct);

            if (affectedUserIds.Count > 0)
            {
                var now = clock.GetUtcNow();
                var affectedUsers = await db.Users.Where(u => affectedUserIds.Contains(u.Id)).ToListAsync(ct);
                foreach (var user in affectedUsers)
                {
                    user.RotateSecurityStamp();
                    await UserPermissionLoader.RevokeAllRefreshTokensAsync(db, user.Id, now, ct);
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return new RoleDto(role.Id, role.Name, role.Description, role.IsSystem, [.. desired.OrderBy(p => p)]);
    }
}

public sealed class DeleteRoleHandler(IdentityDbContext db, ITenantContext context)
{
    public async Task<Result> Handle(Guid id, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("identity.no_tenant", "غير مسموح");
        }

        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == id && r.TenantId == tenantId, ct);
        if (role is null)
        {
            bool isSystem = await db.Roles.AnyAsync(r => r.Id == id && r.IsSystem, ct);
            return isSystem
                ? Error.Forbidden("identity.system_role_readonly", "الأدوار الأساسية للنظام غير قابلة للحذف")
                : Error.NotFound("identity.role_not_found", "الدور غير موجود");
        }

        if (role.IsSystem)
        {
            return Error.Forbidden("identity.system_role_readonly", "الأدوار الأساسية للنظام غير قابلة للحذف");
        }

        bool hasUsers = await db.UserRoles.Join(
            db.Users,
            ur => ur.UserId,
            u => u.Id,
            (ur, _) => ur.RoleId).AnyAsync(roleId => roleId == role.Id, ct);

        if (hasUsers)
        {
            return Error.Conflict("identity.role_in_use", "مينفعش تحذف دور مرتبط بمستخدمين حاليين");
        }

        db.Roles.Remove(role);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
