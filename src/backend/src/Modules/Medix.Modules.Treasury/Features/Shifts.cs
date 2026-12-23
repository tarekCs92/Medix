using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Treasury.Domain;
using Medix.Modules.Treasury.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Treasury.Features;

public sealed record ShiftSummaryDto(
    Guid Id,
    Guid BranchId,
    string Number,
    Guid UserId,
    string? TerminalName,
    DateTimeOffset OpenedAt,
    decimal OpeningCash,
    DateTimeOffset? ClosedAt,
    Guid? ClosedBy,
    decimal? ExpectedCash,
    decimal? CountedCash,
    decimal? Difference,
    string Status,
    string? Notes,
    decimal CashNet,
    decimal CardNet,
    decimal WalletNet);

public sealed record CashMovementDto(
    Guid Id,
    string Type,
    string Method,
    decimal Amount,
    string DocType,
    Guid DocId,
    DateTimeOffset OccurredAt,
    string? Note);

public sealed record ShiftDetailDto(
    ShiftSummaryDto Shift,
    IReadOnlyList<CashMovementDto> Movements,
    IReadOnlyList<ShiftMovementBreakdownDto>? BreakdownByType = null,
    string? CashierName = null);

public sealed record OpenShiftRequest(
    Guid? BranchId,
    decimal OpeningCash,
    string? TerminalName,
    string? Notes);

public sealed record CloseShiftRequest(
    decimal CountedCash,
    string? Notes);

internal sealed class OpenShiftValidator : AbstractValidator<OpenShiftRequest>
{
    public OpenShiftValidator()
    {
        RuleFor(x => x.OpeningCash).GreaterThanOrEqualTo(0m).WithMessage("الرصيد الافتتاحي لا يمكن أن يكون سالبًا");
        RuleFor(x => x.TerminalName).MaximumLength(100);
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

internal sealed class CloseShiftValidator : AbstractValidator<CloseShiftRequest>
{
    public CloseShiftValidator()
    {
        RuleFor(x => x.CountedCash).GreaterThanOrEqualTo(0m).WithMessage("المبلغ الفعلي لا يمكن أن يكون سالبًا");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class OpenShiftHandler(
    TreasuryDbContext db,
    IBranchDirectory branches,
    IDocumentNumberGenerator numbers,
    ISharedSqlSession sqlSession,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<ShiftSummaryDto>> Handle(OpenShiftRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId || context.UserId is not { } userId)
        {
            return Error.Unauthorized("treasury.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
        if (branch is null || !branch.IsActive)
        {
            return Error.NotFound("treasury.branch_not_found", "الفرع غير موجود أو غير نشط");
        }

        bool alreadyOpen = await db.Shifts.AsNoTracking()
            .AnyAsync(s => s.BranchId == branch.Id && s.UserId == userId && s.Status == ShiftStatuses.Open, ct);

        if (alreadyOpen)
        {
            return Error.Conflict("treasury.shift_already_open", "لديك وردية مفتوحة بالفعل في هذا الفرع");
        }

        var now = clock.GetUtcNow();
        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        string number = await numbers.NextNumberAsync(branch.Id, DocumentTypes.Shift, now, ct);

        var shift = new Shift
        {
            TenantId = tenantId,
            BranchId = branch.Id,
            Number = number,
            UserId = userId,
            TerminalName = string.IsNullOrWhiteSpace(request.TerminalName) ? null : request.TerminalName.Trim(),
            OpenedAt = now,
            OpeningCash = decimal.Round(request.OpeningCash, 2, MidpointRounding.AwayFromZero),
            Status = ShiftStatuses.Open,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
        };

        db.Shifts.Add(shift);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return MapSummary(shift, 0m, 0m, 0m);
    }

    internal static ShiftSummaryDto MapSummary(Shift s, decimal cashNet, decimal cardNet, decimal walletNet) =>
        new(
            s.Id, s.BranchId, s.Number, s.UserId, s.TerminalName,
            s.OpenedAt, s.OpeningCash, s.ClosedAt, s.ClosedBy,
            s.ExpectedCash, s.CountedCash, s.Difference,
            s.Status, s.Notes, cashNet, cardNet, walletNet);
}

public sealed class CloseShiftHandler(
    TreasuryDbContext db,
    ISharedSqlSession sqlSession,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<ShiftSummaryDto>> Handle(Guid shiftId, CloseShiftRequest request, CancellationToken ct)
    {
        if (context.UserId is not { } userId)
        {
            return Error.Unauthorized("treasury.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        // Waits for sales still being saved on this shift, so the expected cash includes them.
        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);
        await sqlSession.AcquireLockAsync(SqlLockNames.Shift(shiftId), exclusive: true, ct);

        var shift = await db.Shifts.FirstOrDefaultAsync(s => s.Id == shiftId, ct);
        if (shift is null)
        {
            return Error.NotFound("treasury.shift_not_found", "الوردية غير موجودة");
        }

        if (shift.UserId != userId && !context.HasPermission(Permissions.TreasuryViewAllShifts))
        {
            return Error.Forbidden("treasury.shift_forbidden", "لا تملك صلاحية إغلاق وردية مستخدم آخر");
        }

        if (shift.Status != ShiftStatuses.Open)
        {
            return Error.Conflict("treasury.shift_not_open", "هذه الوردية مغلقة بالفعل");
        }

        var totals = await db.CashMovements.AsNoTracking()
            .Where(m => m.ShiftId == shift.Id)
            .GroupBy(m => m.Method)
            .Select(g => new { Method = g.Key, Total = g.Sum(x => x.Amount) })
            .ToListAsync(ct);

        decimal cashNet = totals.FirstOrDefault(t => t.Method == PaymentMethods.Cash)?.Total ?? 0m;
        decimal cardNet = totals.FirstOrDefault(t => t.Method == PaymentMethods.Card)?.Total ?? 0m;
        decimal walletNet = totals.FirstOrDefault(t => t.Method == PaymentMethods.Wallet)?.Total ?? 0m;

        decimal expected = decimal.Round(shift.OpeningCash + cashNet, 2, MidpointRounding.AwayFromZero);
        decimal counted = decimal.Round(request.CountedCash, 2, MidpointRounding.AwayFromZero);

        shift.ClosedAt = clock.GetUtcNow();
        shift.ClosedBy = userId;
        shift.ExpectedCash = expected;
        shift.CountedCash = counted;
        shift.Difference = decimal.Round(counted - expected, 2, MidpointRounding.AwayFromZero);
        shift.Status = ShiftStatuses.Closed;
        if (!string.IsNullOrWhiteSpace(request.Notes))
        {
            shift.Notes = string.IsNullOrWhiteSpace(shift.Notes)
                ? request.Notes.Trim()
                : $"{shift.Notes} | {request.Notes.Trim()}";
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return OpenShiftHandler.MapSummary(shift, cashNet, cardNet, walletNet);
    }
}

public sealed class GetCurrentShiftHandler(
    TreasuryDbContext db,
    IBranchDirectory branches,
    ITenantContext context)
{
    public async Task<ShiftSummaryDto?> Handle(Guid? branchId, CancellationToken ct)
    {
        if (context.UserId is not { } userId)
        {
            return null;
        }

        var branch = await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return null;
        }

        var shift = await db.Shifts.AsNoTracking()
            .FirstOrDefaultAsync(s => s.BranchId == branch.Id && s.UserId == userId && s.Status == ShiftStatuses.Open, ct);

        if (shift is null)
        {
            return null;
        }

        var totals = await db.CashMovements.AsNoTracking()
            .Where(m => m.ShiftId == shift.Id)
            .GroupBy(m => m.Method)
            .Select(g => new { Method = g.Key, Total = g.Sum(x => x.Amount) })
            .ToListAsync(ct);

        decimal cashNet = totals.FirstOrDefault(t => t.Method == PaymentMethods.Cash)?.Total ?? 0m;
        decimal cardNet = totals.FirstOrDefault(t => t.Method == PaymentMethods.Card)?.Total ?? 0m;
        decimal walletNet = totals.FirstOrDefault(t => t.Method == PaymentMethods.Wallet)?.Total ?? 0m;

        return OpenShiftHandler.MapSummary(shift, cashNet, cardNet, walletNet);
    }
}

public sealed class ListShiftsHandler(TreasuryDbContext db, ITenantContext context)
{
    public async Task<PagedResult<ShiftSummaryDto>> Handle(
        Guid? branchId,
        string? status,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = db.Shifts.AsNoTracking();

        if (!context.HasPermission(Permissions.TreasuryViewAllShifts) && context.UserId is { } userId)
        {
            query = query.Where(s => s.UserId == userId);
        }

        if (branchId is { } bid && bid != Guid.Empty)
        {
            query = query.Where(s => s.BranchId == bid);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(s => s.Status == status);
        }

        int total = await query.CountAsync(ct);
        var shifts = await query
            .OrderByDescending(s => s.OpenedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var shiftIds = shifts.Select(s => s.Id).ToList();
        var sums = shiftIds.Count == 0
            ? []
            : await db.CashMovements.AsNoTracking()
                .Where(m => shiftIds.Contains(m.ShiftId))
                .GroupBy(m => new { m.ShiftId, m.Method })
                .Select(g => new { g.Key.ShiftId, g.Key.Method, Total = g.Sum(x => x.Amount) })
                .ToListAsync(ct);

        var items = shifts.Select(s =>
        {
            decimal cashNet = sums.FirstOrDefault(x => x.ShiftId == s.Id && x.Method == PaymentMethods.Cash)?.Total ?? 0m;
            decimal cardNet = sums.FirstOrDefault(x => x.ShiftId == s.Id && x.Method == PaymentMethods.Card)?.Total ?? 0m;
            decimal walletNet = sums.FirstOrDefault(x => x.ShiftId == s.Id && x.Method == PaymentMethods.Wallet)?.Total ?? 0m;
            return OpenShiftHandler.MapSummary(s, cashNet, cardNet, walletNet);
        }).ToList();

        return new PagedResult<ShiftSummaryDto>(items, total, page, pageSize);
    }
}

public sealed class GetShiftDetailsHandler(
    TreasuryDbContext db,
    IUserDirectory users,
    ITenantContext context)
{
    public async Task<Result<ShiftDetailDto>> Handle(Guid shiftId, CancellationToken ct)
    {
        var shift = await db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shiftId, ct);
        if (shift is null)
        {
            return Error.NotFound("treasury.shift_not_found", "الوردية غير موجودة");
        }

        if (shift.UserId != context.UserId && !context.IsOwner && !context.HasPermission(Permissions.TreasuryViewAllShifts))
        {
            return Error.Forbidden("treasury.shift_forbidden", "لا تملك صلاحية عرض هذه الوردية");
        }

        var movements = await db.CashMovements.AsNoTracking()
            .Where(m => m.ShiftId == shift.Id)
            .OrderByDescending(m => m.OccurredAt)
            .Select(m => new CashMovementDto(m.Id, m.Type, m.Method, m.Amount, m.DocType, m.DocId, m.OccurredAt, m.Note))
            .ToListAsync(ct);

        decimal cashNet = movements.Where(m => m.Method == PaymentMethods.Cash).Sum(m => m.Amount);
        decimal cardNet = movements.Where(m => m.Method == PaymentMethods.Card).Sum(m => m.Amount);
        decimal walletNet = movements.Where(m => m.Method == PaymentMethods.Wallet).Sum(m => m.Amount);

        var breakdown = movements
            .GroupBy(m => m.Type)
            .OrderBy(g => g.Key)
            .Select(g => new ShiftMovementBreakdownDto(
                g.Key,
                g.Where(x => x.Method == PaymentMethods.Cash).Sum(x => x.Amount),
                g.Where(x => x.Method == PaymentMethods.Card).Sum(x => x.Amount),
                g.Where(x => x.Method == PaymentMethods.Wallet).Sum(x => x.Amount),
                g.Count()))
            .ToList();

        var nameMap = await users.GetUserFullNamesAsync([shift.UserId], ct);
        string? cashierName = nameMap.TryGetValue(shift.UserId, out string? n) ? n : null;

        return new ShiftDetailDto(
            OpenShiftHandler.MapSummary(shift, cashNet, cardNet, walletNet),
            movements,
            breakdown,
            cashierName);
    }
}
