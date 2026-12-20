using Medix.Infrastructure.Tenancy;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Platform.Contracts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Identity.Features;

internal sealed class TenantProvisioner(IdentityDbContext db, IPasswordHasher<User> passwordHasher) : ITenantProvisioner
{
    public async Task ProvisionNewTenantAsync(Guid tenantId, TenantOwnerSeed? owner, CancellationToken cancellationToken)
    {
        using var scope = TenantScope.Begin(tenantId);

        var mainBranch = await db.Branches.FirstOrDefaultAsync(b => b.IsMain, cancellationToken);
        if (mainBranch is null)
        {
            mainBranch = new Branch
            {
                Code = "B01",
                Name = "الفرع الرئيسي",
                IsMain = true,
                IsActive = true,
            };
            db.Branches.Add(mainBranch);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (owner is null)
        {
            return;
        }

        string normalized = User.NormalizeUserName(owner.UserName);
        if (await db.Users.AnyAsync(u => u.UserName == normalized, cancellationToken))
        {
            return;
        }

        var user = new User
        {
            UserName = normalized,
            FullName = owner.FullName.Trim(),
            IsOwner = true,
            IsActive = true,
            DefaultBranchId = mainBranch.Id,
            UserBranches = [new UserBranch { BranchId = mainBranch.Id }],
        };
        user.PasswordHash = passwordHasher.HashPassword(user, owner.Password);
        db.Users.Add(user);
        await db.SaveChangesAsync(cancellationToken);
    }
}
