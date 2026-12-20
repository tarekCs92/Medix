using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Modules.Identity.Auth;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Platform.Contracts;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Identity.Features;

public sealed record RefreshTokenRequest(string RefreshToken, string? DeviceInfo = null);

public sealed record RevokeTokenRequest(string RefreshToken);

public sealed class RefreshTokenValidator : AbstractValidator<RefreshTokenRequest>
{
    public RefreshTokenValidator()
    {
        RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(256);
        RuleFor(x => x.DeviceInfo).MaximumLength(200);
    }
}

public sealed class RevokeTokenValidator : AbstractValidator<RevokeTokenRequest>
{
    public RevokeTokenValidator()
    {
        RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(256);
    }
}

public sealed class RefreshTokenHandler(
    IdentityDbContext db,
    ITenantDirectory tenants,
    JwtTokenService tokens,
    IOptions<JwtOptions> jwtOptions,
    TimeProvider clock)
{
    private static readonly Error InvalidToken =
        Error.Unauthorized("identity.invalid_refresh_token", "جلسة الدخول غير صالحة أو منتهية، سجل دخول من جديد");

    public async Task<Result<LoginResponse>> Handle(RefreshTokenRequest request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        string tokenHash = RefreshToken.HashToken(request.RefreshToken.Trim());

        var stored = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);
        if (stored is null || stored.IsExpired(now))
        {
            return InvalidToken;
        }

        // Reuse of a rotated token indicates possible theft: revoke every active token for this user.
        if (stored.IsRevoked)
        {
            if (stored.ReplacedByTokenHash is not null)
            {
                await UserPermissionLoader.RevokeAllRefreshTokensAsync(db, stored.UserId, now, ct);
                await db.SaveChangesAsync(ct);
            }

            return InvalidToken;
        }

        var user = await db.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Id == stored.UserId && u.TenantId == stored.TenantId && !u.IsDeleted, ct);
        if (user is null || !user.IsActive || user.IsLockedOut(now))
        {
            stored.RevokedAt = now;
            await db.SaveChangesAsync(ct);
            return InvalidToken;
        }

        var tenant = await tenants.FindByIdAsync(user.TenantId, ct);
        if (tenant is null || !tenant.CanSignIn)
        {
            stored.RevokedAt = now;
            await db.SaveChangesAsync(ct);
            return Error.Forbidden("identity.tenant_inactive", "اشتراك الصيدلية موقوف");
        }

        string newRaw = RefreshToken.GenerateRawToken();
        string newHash = RefreshToken.HashToken(newRaw);
        var refreshExpiresAt = now.AddDays(jwtOptions.Value.RefreshTokenDays);

        stored.RevokedAt = now;
        stored.ReplacedByTokenHash = newHash;

        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TenantId = user.TenantId,
            TokenHash = newHash,
            CreatedAt = now,
            ExpiresAt = refreshExpiresAt,
            DeviceInfo = string.IsNullOrWhiteSpace(request.DeviceInfo) ? stored.DeviceInfo : request.DeviceInfo.Trim(),
        });
        await db.SaveChangesAsync(ct);

        var (permissions, branchIds) = await UserPermissionLoader.LoadAsync(db, user, ct);
        var claims = UserClaims.For(user, tenant, permissions);
        var accessToken = tokens.Create(claims);

        return new LoginResponse(
            accessToken.Token,
            accessToken.ExpiresAt,
            newRaw,
            refreshExpiresAt,
            UserProfile.From(user, tenant, permissions, branchIds));
    }
}

public sealed class RevokeTokenHandler(IdentityDbContext db, TimeProvider clock)
{
    public async Task<Result> Handle(RevokeTokenRequest request, CancellationToken ct)
    {
        string tokenHash = RefreshToken.HashToken(request.RefreshToken.Trim());
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);
        if (stored is not null && !stored.IsRevoked)
        {
            stored.RevokedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }
}

internal sealed class UserStampValidator(IdentityDbContext db) : IUserStampValidator
{
    public Task<bool> IsValidAsync(Guid tenantId, Guid userId, string securityStamp, CancellationToken ct) =>
        db.Users.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(
                u => u.Id == userId
                    && u.TenantId == tenantId
                    && !u.IsDeleted
                    && u.IsActive
                    && u.SecurityStamp == securityStamp,
                ct);
}
