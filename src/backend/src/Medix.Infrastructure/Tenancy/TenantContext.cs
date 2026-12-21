using System.Security.Claims;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Medix.Infrastructure.Tenancy;

public static class MedixClaims
{
    public const string UserId = "sub";
    public const string TenantId = "tenant_id";
    public const string TenantCode = "tenant_code";
    public const string TenantName = "tenant_name";
    public const string BranchId = "branch_id";
    public const string UserName = "name";
    public const string FullName = "full_name";
    public const string IsOwner = "is_owner";
    public const string SecurityStamp = "stamp";
    public const string Permission = "perm";
    public const string PlatformAdmin = "platform_admin";
    public const string NodeId = "node_id";
    public const string NodeToken = "sync_node";
}

/// <summary>
/// Explicit tenant for code that runs outside a request (seeders, background jobs, tests).
/// <code>using (TenantScope.Begin(tenantId)) { ... }</code>
/// </summary>
public static class TenantScope
{
    private static readonly AsyncLocal<Guid?> Current = new();

    public static Guid? CurrentTenantId => Current.Value;

    public static IDisposable Begin(Guid tenantId)
    {
        var previous = Current.Value;
        Current.Value = tenantId;
        return new Restore(previous);
    }

    private sealed class Restore(Guid? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}

/// <summary>
/// Resolves tenant/user/branch: TenantScope override first, then the pinned Edge tenant,
/// then the authenticated user's claims.
/// </summary>
public sealed class HttpTenantContext(
    IHttpContextAccessor accessor,
    IOptions<MedixOptions> options,
    IEdgeRuntimeState edgeState) : ITenantContext
{
    public Guid? TenantId =>
        TenantScope.CurrentTenantId
        ?? (options.Value.Mode == AppMode.Edge ? (edgeState.TenantId ?? options.Value.EdgeTenantId) : ClaimGuid(MedixClaims.TenantId));

    public Guid? UserId => ClaimGuid(MedixClaims.UserId);

    public Guid? BranchId =>
        options.Value.Mode == AppMode.Edge ? (edgeState.BranchId ?? options.Value.EdgeBranchId) : ClaimGuid(MedixClaims.BranchId);

    public bool IsOwner =>
        string.Equals(accessor.HttpContext?.User?.FindFirst(MedixClaims.IsOwner)?.Value, "true", StringComparison.OrdinalIgnoreCase);

    public string? FullName =>
        accessor.HttpContext?.User?.FindFirst(MedixClaims.FullName)?.Value
        ?? accessor.HttpContext?.User?.FindFirst(MedixClaims.UserName)?.Value;

    public bool HasPermission(string permission)
    {
        if (IsOwner)
        {
            return true;
        }

        ClaimsPrincipal? user = accessor.HttpContext?.User;
        return user is not null && user.HasClaim(MedixClaims.Permission, permission);
    }

    private Guid? ClaimGuid(string type)
    {
        ClaimsPrincipal? user = accessor.HttpContext?.User;
        string? value = user?.FindFirst(type)?.Value;
        return Guid.TryParse(value, out var id) ? id : null;
    }
}
