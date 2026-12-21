using System.Security.Claims;
using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Modules.Identity.Auth;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Platform.Contracts;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Identity.Features;

/// <param name="TenantCode">Pharmacy code (tenant slug). Required in Cloud mode, ignored on Edge.</param>
public sealed record LoginRequest(string? TenantCode, string UserName, string Password, string? DeviceInfo = null);

public sealed record LoginResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    UserProfile User);

public sealed class LoginValidator : AbstractValidator<LoginRequest>
{
    public LoginValidator()
    {
        RuleFor(x => x.UserName).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(128);
        RuleFor(x => x.TenantCode).MaximumLength(64);
        RuleFor(x => x.DeviceInfo).MaximumLength(200);
    }
}

/// <summary>A user whose credentials were checked: profile for display, claims for the cookie or token.</summary>
public sealed record AuthenticatedUser(UserProfile Profile, IReadOnlyList<Claim> Claims);

/// <summary>API login: checks credentials and returns a JWT access token + refresh token.</summary>
public sealed class LoginHandler(
    SignInHandler signIn,
    IdentityDbContext db,
    JwtTokenService tokens,
    IOptions<JwtOptions> jwtOptions,
    TimeProvider clock)
{
    public async Task<Result<LoginResponse>> Handle(LoginRequest request, CancellationToken ct)
    {
        var result = await signIn.AuthenticateAsync(request, ct);
        if (!result.IsSuccess)
        {
            return result.Error!;
        }

        var user = result.Value!.Profile;
        var accessToken = tokens.Create(result.Value.Claims);
        var now = clock.GetUtcNow();
        string rawRefresh = RefreshToken.GenerateRawToken();
        var refreshExpiresAt = now.AddDays(jwtOptions.Value.RefreshTokenDays);

        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TenantId = user.TenantId,
            TokenHash = RefreshToken.HashToken(rawRefresh),
            CreatedAt = now,
            ExpiresAt = refreshExpiresAt,
            DeviceInfo = string.IsNullOrWhiteSpace(request.DeviceInfo) ? null : request.DeviceInfo.Trim(),
        });
        await db.SaveChangesAsync(ct);

        return new LoginResponse(accessToken.Token, accessToken.ExpiresAt, rawRefresh, refreshExpiresAt, user);
    }
}

/// <summary>
/// Checks pharmacy code, user name and password (lockout, inactive tenant, rehash).
/// Used by the API login (token) and the web UI login (cookie).
/// </summary>
public sealed class SignInHandler(
    IdentityDbContext db,
    ITenantDirectory tenants,
    IPasswordHasher<User> passwordHasher,
    IOptions<MedixOptions> options,
    IEdgeRuntimeState edgeState,
    TimeProvider clock)
{
    private static readonly Error InvalidCredentials =
        Error.Unauthorized("identity.invalid_credentials", "بيانات الدخول غير صحيحة");

    public async Task<Result<AuthenticatedUser>> AuthenticateAsync(LoginRequest request, CancellationToken ct)
    {
        TenantSummary? tenant = await ResolveTenantAsync(request, ct);
        if (tenant is null)
        {
            return InvalidCredentials;
        }

        if (!tenant.CanSignIn)
        {
            return Error.Forbidden("identity.tenant_inactive", "اشتراك الصيدلية موقوف");
        }

        string userName = User.NormalizeUserName(request.UserName);

        // No tenant in context yet (anonymous request), so bypass the global filter and scope by hand.
        var user = await db.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.TenantId == tenant.Id && u.UserName == userName && !u.IsDeleted, ct);

        if (user is null || !user.IsActive)
        {
            return InvalidCredentials;
        }

        var now = clock.GetUtcNow();
        if (user.IsLockedOut(now))
        {
            return Error.Forbidden("identity.locked_out", "الحساب مقفول مؤقتًا بسبب محاولات دخول كتير، حاول بعد شوية");
        }

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            user.RegisterFailedLogin(now);
            await db.SaveChangesAsync(ct);
            return InvalidCredentials;
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
        }

        user.RegisterSuccessfulLogin();
        await db.SaveChangesAsync(ct);

        var (permissions, branchIds) = await UserPermissionLoader.LoadAsync(db, user, ct);
        return new AuthenticatedUser(
            UserProfile.From(user, tenant, permissions, branchIds),
            UserClaims.For(user, tenant, permissions));
    }

    private Task<TenantSummary?> ResolveTenantAsync(LoginRequest request, CancellationToken ct)
    {
        if (options.Value.Mode == AppMode.Edge)
        {
            if (edgeState.TenantId is { } activatedTenant)
            {
                return tenants.FindByIdAsync(activatedTenant, ct);
            }

            if (options.Value.EdgeTenantId is { } edgeTenant)
            {
                return tenants.FindByIdAsync(edgeTenant, ct);
            }

            return !string.IsNullOrWhiteSpace(options.Value.DefaultTenantCode)
                ? tenants.FindBySlugAsync(options.Value.DefaultTenantCode.Trim(), ct)
                : Task.FromResult<TenantSummary?>(null);
        }

        string? slug = string.IsNullOrWhiteSpace(request.TenantCode)
            ? options.Value.DefaultTenantCode
            : request.TenantCode;

        return string.IsNullOrWhiteSpace(slug)
            ? Task.FromResult<TenantSummary?>(null)
            : tenants.FindBySlugAsync(slug.Trim(), ct);
    }
}
