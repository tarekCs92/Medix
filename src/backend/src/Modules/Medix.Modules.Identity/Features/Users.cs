using FluentValidation;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Identity.Features;

public sealed record UserDto(
    Guid Id,
    string UserName,
    string FullName,
    string? Phone,
    bool IsOwner,
    bool IsActive,
    Guid? DefaultBranchId,
    IReadOnlyList<Guid> RoleIds,
    IReadOnlyList<string> RoleNames,
    IReadOnlyList<Guid> BranchIds,
    DateTimeOffset CreatedAt,
    bool HasPin = false);

public sealed record CreateUserRequest(
    string UserName,
    string FullName,
    string? Phone,
    string Password,
    bool IsOwner,
    Guid? DefaultBranchId,
    IReadOnlyList<Guid> RoleIds,
    IReadOnlyList<Guid> BranchIds);

public sealed record UpdateUserRequest(
    string FullName,
    string? Phone,
    bool IsOwner,
    bool IsActive,
    Guid? DefaultBranchId,
    IReadOnlyList<Guid> RoleIds,
    IReadOnlyList<Guid> BranchIds);

public sealed record ResetPasswordRequest(string NewPassword);

public sealed class CreateUserValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserValidator()
    {
        RuleFor(x => x.UserName).NotEmpty().MaximumLength(64).Matches("^[a-zA-Z0-9._-]+$")
            .WithMessage("اسم المستخدم لازم يكون حروف إنجليزي وأرقام بس");
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.Password).NotEmpty().MinimumLength(8).MaximumLength(128);
        RuleFor(x => x.RoleIds).NotNull();
        RuleFor(x => x.BranchIds).NotNull();
    }
}

public sealed class UpdateUserValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.RoleIds).NotNull();
        RuleFor(x => x.BranchIds).NotNull();
    }
}

public sealed class ResetPasswordValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordValidator()
    {
        RuleFor(x => x.NewPassword).NotEmpty().MinimumLength(8).MaximumLength(128);
    }
}

public sealed class ListUsersHandler(IdentityDbContext db)
{
    public async Task<IReadOnlyList<UserDto>> Handle(CancellationToken ct)
    {
        var rolesById = await db.Roles.AsNoTracking()
            .ToDictionaryAsync(r => r.Id, r => r.Name, ct);

        var users = await db.Users.AsNoTracking()
            .Include(u => u.UserRoles)
            .Include(u => u.UserBranches)
            .OrderByDescending(u => u.IsOwner)
            .ThenBy(u => u.UserName)
            .ToListAsync(ct);

        return users.Select(u => ToDto(u, rolesById)).ToList();
    }

    internal static UserDto ToDto(User u, IReadOnlyDictionary<Guid, string> rolesById)
    {
        var roleIds = u.UserRoles.Select(ur => ur.RoleId).ToList();
        var roleNames = roleIds
            .Where(rolesById.ContainsKey)
            .Select(id => rolesById[id])
            .OrderBy(n => n)
            .ToList();
        var branchIds = u.UserBranches.Select(ub => ub.BranchId).ToList();

        return new UserDto(
            u.Id, u.UserName, u.FullName, u.Phone, u.IsOwner, u.IsActive,
            u.DefaultBranchId, roleIds, roleNames, branchIds, u.CreatedAt, u.PinHash != null);
    }
}

public sealed class GetUserHandler(IdentityDbContext db)
{
    public async Task<Result<UserDto>> Handle(Guid id, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking()
            .Include(u => u.UserRoles)
            .Include(u => u.UserBranches)
            .FirstOrDefaultAsync(u => u.Id == id, ct);

        if (user is null)
        {
            return Error.NotFound("identity.user_not_found", "المستخدم غير موجود");
        }

        var rolesById = await db.Roles.AsNoTracking()
            .ToDictionaryAsync(r => r.Id, r => r.Name, ct);

        return ListUsersHandler.ToDto(user, rolesById);
    }
}

public sealed class CreateUserHandler(IdentityDbContext db, IPasswordHasher<User> passwordHasher)
{
    public async Task<Result<UserDto>> Handle(CreateUserRequest request, CancellationToken ct)
    {
        string userName = User.NormalizeUserName(request.UserName);
        if (await db.Users.AnyAsync(u => u.UserName == userName, ct))
        {
            return Error.Conflict("identity.username_exists", "اسم المستخدم مستخدم قبل كده");
        }

        var roleIds = request.RoleIds.Distinct().ToList();
        if (roleIds.Count > 0)
        {
            int validRoles = await db.Roles.CountAsync(r => roleIds.Contains(r.Id), ct);
            if (validRoles != roleIds.Count)
            {
                return Error.Validation("identity.invalid_roles", "في دور غير صالح أو مش تبع الصيدلية");
            }
        }

        var branchIds = request.BranchIds.Distinct().ToList();
        if (request.DefaultBranchId is { } defBranch && !branchIds.Contains(defBranch))
        {
            branchIds.Add(defBranch);
        }

        if (branchIds.Count > 0)
        {
            int validBranches = await db.Branches.CountAsync(b => branchIds.Contains(b.Id), ct);
            if (validBranches != branchIds.Count)
            {
                return Error.Validation("identity.invalid_branches", "في فرع غير صالح أو مش تبع الصيدلية");
            }
        }

        var user = new User
        {
            UserName = userName,
            FullName = request.FullName.Trim(),
            Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim(),
            IsOwner = request.IsOwner,
            IsActive = true,
            DefaultBranchId = request.DefaultBranchId ?? (branchIds.Count > 0 ? branchIds[0] : null),
            UserRoles = roleIds.Select(id => new UserRole { RoleId = id }).ToList(),
            UserBranches = branchIds.Select(id => new UserBranch { BranchId = id }).ToList(),
        };
        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);

        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        var rolesById = await db.Roles.AsNoTracking()
            .Where(r => roleIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Name, ct);

        return ListUsersHandler.ToDto(user, rolesById);
    }
}

public sealed class UpdateUserHandler(IdentityDbContext db, TimeProvider clock)
{
    public async Task<Result<UserDto>> Handle(Guid id, UpdateUserRequest request, CancellationToken ct)
    {
        var user = await db.Users
            .Include(u => u.UserRoles)
            .Include(u => u.UserBranches)
            .FirstOrDefaultAsync(u => u.Id == id, ct);

        if (user is null)
        {
            return Error.NotFound("identity.user_not_found", "المستخدم غير موجود");
        }

        bool removingOwnerPower = user.IsOwner && user.IsActive && (!request.IsOwner || !request.IsActive);
        if (removingOwnerPower)
        {
            int otherActiveOwners = await db.Users.CountAsync(u => u.IsOwner && u.IsActive && u.Id != id, ct);
            if (otherActiveOwners == 0)
            {
                return Error.Conflict("identity.last_active_owner", "مينفعش توقف أو تلغي صلاحية آخر مالك شغال في الصيدلية");
            }
        }

        var roleIds = request.RoleIds.Distinct().ToHashSet();
        if (roleIds.Count > 0)
        {
            int validRoles = await db.Roles.CountAsync(r => roleIds.Contains(r.Id), ct);
            if (validRoles != roleIds.Count)
            {
                return Error.Validation("identity.invalid_roles", "في دور غير صالح أو مش تبع الصيدلية");
            }
        }

        var branchIds = request.BranchIds.Distinct().ToHashSet();
        if (request.DefaultBranchId is { } defBranch)
        {
            branchIds.Add(defBranch);
        }

        if (branchIds.Count > 0)
        {
            int validBranches = await db.Branches.CountAsync(b => branchIds.Contains(b.Id), ct);
            if (validBranches != branchIds.Count)
            {
                return Error.Validation("identity.invalid_branches", "في فرع غير صالح أو مش تبع الصيدلية");
            }
        }

        var existingRoles = user.UserRoles.Select(ur => ur.RoleId).ToHashSet();
        var existingBranches = user.UserBranches.Select(ub => ub.BranchId).ToHashSet();

        bool securityChanged = user.IsActive != request.IsActive
            || user.IsOwner != request.IsOwner
            || !existingRoles.SetEquals(roleIds)
            || !existingBranches.SetEquals(branchIds);

        user.FullName = request.FullName.Trim();
        user.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        user.IsOwner = request.IsOwner;
        user.IsActive = request.IsActive;
        user.DefaultBranchId = request.DefaultBranchId
            ?? (branchIds.Count > 0 ? branchIds.First() : null);

        foreach (var r in user.UserRoles.Where(ur => !roleIds.Contains(ur.RoleId)).ToList())
        {
            db.UserRoles.Remove(r);
        }

        foreach (var rId in roleIds.Where(rid => !existingRoles.Contains(rid)))
        {
            user.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = rId });
        }

        foreach (var b in user.UserBranches.Where(ub => !branchIds.Contains(ub.BranchId)).ToList())
        {
            db.UserBranches.Remove(b);
        }

        foreach (var bId in branchIds.Where(bid => !existingBranches.Contains(bid)))
        {
            user.UserBranches.Add(new UserBranch { UserId = user.Id, BranchId = bId });
        }

        if (securityChanged)
        {
            user.RotateSecurityStamp();
            await UserPermissionLoader.RevokeAllRefreshTokensAsync(db, user.Id, clock.GetUtcNow(), ct);
        }

        await db.SaveChangesAsync(ct);

        var rolesById = await db.Roles.AsNoTracking()
            .Where(r => roleIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Name, ct);

        return ListUsersHandler.ToDto(user, rolesById);
    }
}

public sealed class ResetPasswordHandler(
    IdentityDbContext db,
    IPasswordHasher<User> passwordHasher,
    TimeProvider clock)
{
    public async Task<Result> Handle(Guid id, ResetPasswordRequest request, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null)
        {
            return Error.NotFound("identity.user_not_found", "المستخدم غير موجود");
        }

        user.PasswordHash = passwordHasher.HashPassword(user, request.NewPassword);
        user.RegisterSuccessfulLogin();
        user.RotateSecurityStamp();
        await UserPermissionLoader.RevokeAllRefreshTokensAsync(db, user.Id, clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);

        return Result.Success();
    }
}
