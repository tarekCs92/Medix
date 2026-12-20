using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Platform.Contracts;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Identity.Features;

public sealed record UserProfile(
    Guid Id,
    string UserName,
    string FullName,
    bool IsOwner,
    Guid TenantId,
    string TenantCode,
    string TenantName,
    Guid? DefaultBranchId = null,
    IReadOnlyList<string>? Permissions = null,
    IReadOnlyList<Guid>? BranchIds = null)
{
    public static UserProfile From(
        User user,
        TenantSummary tenant,
        IReadOnlyList<string>? permissions = null,
        IReadOnlyList<Guid>? branchIds = null) =>
        new(
            user.Id,
            user.UserName,
            user.FullName,
            user.IsOwner,
            tenant.Id,
            tenant.Slug,
            tenant.NameAr,
            user.DefaultBranchId,
            permissions ?? [],
            branchIds ?? []);
}

internal static class UserPermissionLoader
{
    public static async Task<(IReadOnlyList<string> Permissions, IReadOnlyList<Guid> BranchIds)> LoadAsync(
        IdentityDbContext db,
        User user,
        CancellationToken ct)
    {
        var branchIds = await db.UserBranches.AsNoTracking()
            .Where(ub => ub.UserId == user.Id)
            .Select(ub => ub.BranchId)
            .ToListAsync(ct);

        if (user.IsOwner)
        {
            return ([.. Permissions.AllCodes.Order()], branchIds);
        }

        var roleIds = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == user.Id)
            .Select(ur => ur.RoleId)
            .ToListAsync(ct);

        if (roleIds.Count == 0)
        {
            return ([], branchIds);
        }

        var permissions = await db.Roles.IgnoreQueryFilters().AsNoTracking()
            .Where(r => !r.IsDeleted && (r.TenantId == user.TenantId || r.TenantId == null) && roleIds.Contains(r.Id))
            .SelectMany(r => r.Permissions.Select(p => p.Permission))
            .Distinct()
            .OrderBy(p => p)
            .ToListAsync(ct);

        return (permissions, branchIds);
    }

    public static async Task RevokeAllRefreshTokensAsync(
        IdentityDbContext db,
        Guid userId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var active = await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now)
            .ToListAsync(ct);

        foreach (var token in active)
        {
            token.RevokedAt = now;
        }
    }
}

/// <summary>The signed-in user's profile. Goes through the tenant query filter.</summary>
public sealed class MeHandler(IdentityDbContext db, ITenantDirectory tenants, ITenantContext context)
{
    public async Task<Result<UserProfile>> Handle(CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == context.UserId, ct);
        var tenant = user is null ? null : await tenants.FindByIdAsync(user.TenantId, ct);

        if (user is null || tenant is null || !user.IsActive)
        {
            return Error.Unauthorized("identity.user_not_found", "المستخدم غير موجود");
        }

        var (permissions, branchIds) = await UserPermissionLoader.LoadAsync(db, user, ct);
        return UserProfile.From(user, tenant, permissions, branchIds);
    }
}
