using System.Security.Claims;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Platform.Contracts;

namespace Medix.Modules.Identity.Auth;

/// <summary>The claims a signed-in user carries, the same for the UI cookie and the API token.</summary>
internal static class UserClaims
{
    public static IReadOnlyList<Claim> For(User user, TenantSummary tenant, IReadOnlyList<string> permissions)
    {
        var claims = new List<Claim>
        {
            new(MedixClaims.UserId, user.Id.ToString()),
            new(MedixClaims.TenantId, user.TenantId.ToString()),
            new(MedixClaims.TenantCode, tenant.Slug),
            new(MedixClaims.TenantName, tenant.NameAr),
            new(MedixClaims.UserName, user.UserName),
            new(MedixClaims.FullName, user.FullName),
            new(MedixClaims.SecurityStamp, user.SecurityStamp),
            new(MedixClaims.IsOwner, user.IsOwner ? "true" : "false"),
        };

        if (user.DefaultBranchId is { } branchId)
        {
            claims.Add(new Claim(MedixClaims.BranchId, branchId.ToString()));
        }

        foreach (string permission in permissions)
        {
            claims.Add(new Claim(MedixClaims.Permission, permission));
        }

        return claims;
    }
}
