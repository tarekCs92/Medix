using System.Security.Claims;
using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Platform.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Platform.Features;

public sealed record PlatformAdminLoginRequest(string UserName, string Password);

public sealed record PlatformAdminProfile(Guid Id, string UserName, string FullName, string? Email);

public sealed record PlatformAdminLoginResponse(string AccessToken, DateTimeOffset ExpiresAt, PlatformAdminProfile Admin);

public sealed record AuthenticatedPlatformAdmin(PlatformAdminProfile Profile, IReadOnlyList<Claim> Claims);

public sealed class PlatformAdminLoginValidator : AbstractValidator<PlatformAdminLoginRequest>
{
    public PlatformAdminLoginValidator()
    {
        RuleFor(x => x.UserName).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(128);
    }
}

public sealed class PlatformAdminSignInHandler(
    PlatformDbContext db,
    IPasswordHasher<PlatformAdmin> passwordHasher,
    TimeProvider clock)
{
    private static readonly Error InvalidCredentials =
        Error.Unauthorized("platform.invalid_credentials", "بيانات الدخول غير صحيحة");

    public async Task<Result<AuthenticatedPlatformAdmin>> AuthenticateAsync(PlatformAdminLoginRequest request, CancellationToken ct)
    {
        string userName = PlatformAdmin.NormalizeUserName(request.UserName);
        var admin = await db.PlatformAdmins.FirstOrDefaultAsync(a => a.UserName == userName, ct);

        if (admin is null || !admin.IsActive)
        {
            return InvalidCredentials;
        }

        var now = clock.GetUtcNow();
        if (admin.IsLockedOut(now))
        {
            return Error.Forbidden("platform.locked_out", "الحساب مقفول مؤقتًا بسبب محاولات دخول كتير، حاول بعد شوية");
        }

        var verification = passwordHasher.VerifyHashedPassword(admin, admin.PasswordHash, request.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            admin.RegisterFailedLogin(now);
            await db.SaveChangesAsync(ct);
            return InvalidCredentials;
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            admin.PasswordHash = passwordHasher.HashPassword(admin, request.Password);
        }

        admin.RegisterSuccessfulLogin();
        await db.SaveChangesAsync(ct);

        var profile = new PlatformAdminProfile(admin.Id, admin.UserName, admin.FullName, admin.Email);
        IReadOnlyList<Claim> claims =
        [
            new(MedixClaims.UserId, admin.Id.ToString()),
            new(MedixClaims.UserName, admin.UserName),
            new(MedixClaims.FullName, admin.FullName),
            new(MedixClaims.SecurityStamp, admin.SecurityStamp),
            new(MedixClaims.PlatformAdmin, "true"),
        ];

        return new AuthenticatedPlatformAdmin(profile, claims);
    }
}

public sealed class PlatformAdminLoginHandler(PlatformAdminSignInHandler signIn, JwtTokenService tokens)
{
    public async Task<Result<PlatformAdminLoginResponse>> Handle(PlatformAdminLoginRequest request, CancellationToken ct)
    {
        var result = await signIn.AuthenticateAsync(request, ct);
        if (!result.IsSuccess)
        {
            return result.Error!;
        }

        var token = tokens.Create(result.Value!.Claims);
        return new PlatformAdminLoginResponse(token.Token, token.ExpiresAt, result.Value.Profile);
    }
}

internal sealed class PlatformAdminStampValidator(PlatformDbContext db) : IPlatformAdminStampValidator
{
    public Task<bool> IsValidAsync(Guid adminId, string securityStamp, CancellationToken ct) =>
        db.PlatformAdmins.AsNoTracking()
            .AnyAsync(a => a.Id == adminId && a.IsActive && a.SecurityStamp == securityStamp, ct);
}
