using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Identity.Features;

internal sealed class ManagerApproval(
    IdentityDbContext db,
    IPasswordHasher<User> passwordHasher,
    IActivityLog activity,
    ITenantContext context,
    TimeProvider clock) : IManagerApproval
{
    private static readonly string[] ApprovingPermissions =
        [Permissions.SalesDiscount, Permissions.SalesPriceOverride, Permissions.SalesReturnNoInvoice];

    public async Task<IReadOnlyList<ApproverInfo>> ListApproversAsync(Guid branchId, CancellationToken cancellationToken)
    {
        var approverRoles = await db.RolePermissions.AsNoTracking()
            .Where(p => ApprovingPermissions.Contains(p.Permission))
            .Select(p => p.RoleId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.PinHash != null && u.Id != context.UserId)
            .Where(u => u.IsOwner
                || (u.UserBranches.Any(b => b.BranchId == branchId) && u.UserRoles.Any(r => approverRoles.Contains(r.RoleId))))
            .OrderBy(u => u.FullName)
            .Select(u => new ApproverInfo(u.Id, u.FullName))
            .ToListAsync(cancellationToken);
    }

    public async Task<Result<VerifiedApprover?>> VerifyAsync(
        Guid branchId,
        ManagerApprovalInput? input,
        CancellationToken cancellationToken)
    {
        if (input is null)
        {
            return Result<VerifiedApprover?>.Success(null);
        }

        var approver = await db.Users
            .FirstOrDefaultAsync(u => u.Id == input.ApproverId && u.IsActive, cancellationToken);
        if (approver?.PinHash is null)
        {
            return Error.Forbidden("approval.no_pin", "المدير ده مالوش رقم PIN. يتعمل من شاشة المستخدمين");
        }

        var now = clock.GetUtcNow();
        if (approver.IsPinLocked(now))
        {
            return Error.Forbidden("approval.locked", "رقم الـ PIN مقفول مؤقتًا بسبب محاولات غلط كتير، حاول بعد شوية");
        }

        if (string.IsNullOrEmpty(input.Pin)
            || passwordHasher.VerifyHashedPassword(approver, approver.PinHash, input.Pin) == PasswordVerificationResult.Failed)
        {
            approver.RegisterFailedPin(now);
            await db.SaveChangesAsync(cancellationToken);
            await activity.RecordAsync(
                [new ActivityInput(branchId, ActivityActions.PinFailed, Details: $"محاولة برقم PIN غلط باسم {approver.FullName}")],
                cancellationToken);
            return Error.Forbidden("approval.invalid_pin", "رقم الـ PIN غلط");
        }

        var (permissions, branchIds) = await UserPermissionLoader.LoadAsync(db, approver, cancellationToken);
        if (!approver.IsOwner && !branchIds.Contains(branchId))
        {
            return Error.Forbidden("approval.other_branch", "المدير ده مالوش صلاحية على الفرع");
        }

        if (approver.PinFailures > 0 || approver.PinLockoutEnd is not null)
        {
            approver.RegisterSuccessfulPin();
            await db.SaveChangesAsync(cancellationToken);
        }

        return new VerifiedApprover(approver.Id, approver.FullName, approver.IsOwner, permissions);
    }
}

public sealed record SetPinRequest(string? Pin);

/// <summary>Sets or clears (empty) a user's PIN. Needs users.manage, except for the user's own PIN.</summary>
public sealed class SetPinHandler(IdentityDbContext db, IPasswordHasher<User> passwordHasher, ITenantContext context)
{
    public async Task<Result> Handle(Guid userId, SetPinRequest request, CancellationToken ct)
    {
        if (userId != context.UserId && !context.HasPermission(Permissions.UsersManage))
        {
            return Error.Forbidden("identity.pin_forbidden", "لا تملك صلاحية تغيير رقم الـ PIN لمستخدم تاني");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return Error.NotFound("identity.user_not_found", "المستخدم غير موجود");
        }

        // Someone who manages staff must not take over the owner's approval.
        if (user.IsOwner && !context.IsOwner)
        {
            return Error.Forbidden("identity.owner_pin_forbidden", "رقم الـ PIN بتاع المالك يغيّره المالك بس");
        }

        string pin = request.Pin?.Trim() ?? "";
        if (pin.Length == 0)
        {
            user.PinHash = null;
        }
        else
        {
            if (!ManagerPin.IsWellFormed(pin))
            {
                return Error.Validation("identity.pin_format", "رقم الـ PIN لازم يكون من 4 لـ 6 أرقام");
            }

            if (ManagerPin.IsTooEasy(pin))
            {
                return Error.Validation("identity.pin_easy", "الرقم ده سهل يتخمن، اختار رقم تاني");
            }

            user.PinHash = passwordHasher.HashPassword(user, pin);
        }

        user.RegisterSuccessfulPin();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
