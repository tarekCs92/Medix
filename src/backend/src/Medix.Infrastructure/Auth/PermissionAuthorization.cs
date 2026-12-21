using Medix.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Medix.Infrastructure.Auth;

public static class MedixPolicies
{
    public const string PlatformAdmin = "PlatformAdmin";
    public const string SyncNode = "SyncNode";
    public const string PermissionPrefix = "perm:";

    public static string ForPermission(string permission) => $"{PermissionPrefix}{permission}";
}

/// <summary>Requires a pharmacy permission (or tenant owner).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class HasPermissionAttribute(string permission)
    : AuthorizeAttribute(MedixPolicies.ForPermission(permission));

public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return Task.CompletedTask;
        }

        // Tenant owners bypass granular permission checks; platform admins do not.
        if (context.User.HasClaim(MedixClaims.IsOwner, "true")
            || context.User.HasClaim(MedixClaims.Permission, requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options)
    : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(MedixPolicies.PermissionPrefix, StringComparison.Ordinal))
        {
            string permission = policyName[MedixPolicies.PermissionPrefix.Length..];
            return new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(permission))
                .Build();
        }

        return await base.GetPolicyAsync(policyName);
    }
}

public static class AuthorizationExtensions
{
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(MedixPolicies.ForPermission(permission));

    public static IServiceCollection AddMedixAuthorization(this IServiceCollection services)
    {
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(MedixPolicies.PlatformAdmin, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(MedixClaims.PlatformAdmin, "true"))
            .AddPolicy(MedixPolicies.SyncNode, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(MedixClaims.NodeToken, "true"));
        return services;
    }
}
