using FluentValidation;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Treasury.Domain;
using Medix.Modules.Treasury.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Treasury.Features;

public sealed record RecordManualCashMovementRequest(
    string Type,
    decimal Amount,
    string? Note);

internal sealed class RecordManualCashMovementValidator : AbstractValidator<RecordManualCashMovementRequest>
{
    public RecordManualCashMovementValidator()
    {
        RuleFor(x => x.Type)
            .Must(t => CashMovementTypes.ManualTypes.Contains(t))
            .WithMessage("نوع حركة الخزنة غير صالح");
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("المبلغ لازم يكون أكبر من صفر");
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

public sealed record ShiftMovementBreakdownDto(
    string Type,
    decimal CashTotal,
    decimal CardTotal,
    decimal WalletTotal,
    int Count);

public sealed record ShiftReportRowDto(
    Guid Id,
    Guid BranchId,
    string Number,
    Guid UserId,
    string CashierName,
    string? TerminalName,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt,
    string Status,
    decimal OpeningCash,
    decimal CashIn,
    decimal CashOut,
    decimal CashNet,
    decimal CardNet,
    decimal WalletNet,
    decimal ExpectedCash,
    decimal? CountedCash,
    decimal? Difference,
    int MovementCount);

public sealed record ShiftsReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    int TotalShifts,
    int OpenShifts,
    int ClosedShifts,
    decimal TotalOpeningCash,
    decimal TotalCashIn,
    decimal TotalCashOut,
    decimal TotalCashNet,
    decimal TotalCardNet,
    decimal TotalWalletNet,
    decimal TotalExpectedCash,
    decimal TotalCountedCash,
    decimal TotalDifference,
    IReadOnlyList<ShiftMovementBreakdownDto> BreakdownByType,
    IReadOnlyList<ShiftReportRowDto> Shifts);

public sealed class RecordManualCashMovementHandler(
    TreasuryDbContext db,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<CashMovementDto>> Handle(
        Guid shiftId,
        RecordManualCashMovementRequest request,
        CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId || context.UserId is not { } userId)
        {
            return Error.Unauthorized("treasury.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        var shift = await db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shiftId, ct);
        if (shift is null)
        {
            return Error.NotFound("treasury.shift_not_found", "الوردية غير موجودة");
        }

        if (shift.UserId != userId && !context.IsOwner && !context.HasPermission(Permissions.TreasuryViewAllShifts))
        {
            return Error.Forbidden("treasury.shift_forbidden", "لا تملك صلاحية تسجيل حركة على وردية مستخدم آخر");
        }

        if (shift.Status != ShiftStatuses.Open)
        {
            return Error.Conflict("treasury.shift_not_open", "لا يمكن تسجيل حركة نقدية على وردية مغلقة");
        }

        decimal signedAmount = CashMovementTypes.ToSignedManualAmount(request.Type, request.Amount);
        var now = clock.GetUtcNow();

        var movement = new CashMovement
        {
            TenantId = tenantId,
            BranchId = shift.BranchId,
            ShiftId = shift.Id,
            Type = request.Type,
            Method = PaymentMethods.Cash,
            Amount = signedAmount,
            DocType = request.Type,
            DocId = NewId.Next(),
            OccurredAt = now,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
        };

        db.CashMovements.Add(movement);
        await db.SaveChangesAsync(ct);

        return new CashMovementDto(
            movement.Id, movement.Type, movement.Method, movement.Amount,
            movement.DocType, movement.DocId, movement.OccurredAt, movement.Note);
    }
}

public sealed class GetShiftsReportHandler(
    TreasuryDbContext db,
    IBranchDirectory branches,
    IUserDirectory users,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<ShiftsReportDto> Handle(
        Guid? branchId,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct)
    {
        var today = CairoTime.Today(clock.GetUtcNow());
        var from = fromDate ?? today;
        var to = toDate ?? today;
        if (from > to)
        {
            (from, to) = (to, from);
        }

        var (startUtc, endUtc) = CairoTime.ToUtcRange(from, to);

        var branch = await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return new ShiftsReportDto(from, to, 0, 0, 0, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, [], []);
        }

        var query = db.Shifts.AsNoTracking()
            .Where(s => s.BranchId == branch.Id && s.OpenedAt >= startUtc && s.OpenedAt < endUtc);

        if (!context.IsOwner && !context.HasPermission(Permissions.TreasuryViewAllShifts) && context.UserId is { } userId)
        {
            query = query.Where(s => s.UserId == userId);
        }

        var shifts = await query
            .OrderByDescending(s => s.OpenedAt)
            .ToListAsync(ct);

        if (shifts.Count == 0)
        {
            return new ShiftsReportDto(from, to, 0, 0, 0, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, [], []);
        }

        var shiftIds = shifts.Select(s => s.Id).ToList();
        var movements = await db.CashMovements.AsNoTracking()
            .Where(m => shiftIds.Contains(m.ShiftId))
            .Select(m => new { m.ShiftId, m.Type, m.Method, m.Amount })
            .ToListAsync(ct);

        var userNames = await users.GetUserFullNamesAsync(shifts.Select(s => s.UserId).Distinct().ToList(), ct);
        var movByShift = movements.GroupBy(m => m.ShiftId).ToDictionary(g => g.Key, g => g.ToList());

        var rows = new List<ShiftReportRowDto>(shifts.Count);
        foreach (var s in shifts)
        {
            var list = movByShift.TryGetValue(s.Id, out var ml) ? ml : [];
            decimal cashIn = list.Where(m => m.Method == PaymentMethods.Cash && m.Amount > 0m).Sum(m => m.Amount);
            decimal cashOut = list.Where(m => m.Method == PaymentMethods.Cash && m.Amount < 0m).Sum(m => Math.Abs(m.Amount));
            decimal cashNet = list.Where(m => m.Method == PaymentMethods.Cash).Sum(m => m.Amount);
            decimal cardNet = list.Where(m => m.Method == PaymentMethods.Card).Sum(m => m.Amount);
            decimal walletNet = list.Where(m => m.Method == PaymentMethods.Wallet).Sum(m => m.Amount);
            decimal expected = s.ExpectedCash ?? decimal.Round(s.OpeningCash + cashNet, 2, MidpointRounding.AwayFromZero);

            rows.Add(new ShiftReportRowDto(
                s.Id,
                s.BranchId,
                s.Number,
                s.UserId,
                userNames.TryGetValue(s.UserId, out string? name) ? name : "-",
                s.TerminalName,
                s.OpenedAt,
                s.ClosedAt,
                s.Status,
                s.OpeningCash,
                cashIn,
                cashOut,
                cashNet,
                cardNet,
                walletNet,
                expected,
                s.CountedCash,
                s.Difference,
                list.Count));
        }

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

        return new ShiftsReportDto(
            from,
            to,
            rows.Count,
            rows.Count(r => r.Status == ShiftStatuses.Open),
            rows.Count(r => r.Status == ShiftStatuses.Closed),
            rows.Sum(r => r.OpeningCash),
            rows.Sum(r => r.CashIn),
            rows.Sum(r => r.CashOut),
            rows.Sum(r => r.CashNet),
            rows.Sum(r => r.CardNet),
            rows.Sum(r => r.WalletNet),
            rows.Sum(r => r.ExpectedCash),
            rows.Where(r => r.CountedCash.HasValue).Sum(r => r.CountedCash!.Value),
            rows.Where(r => r.Difference.HasValue).Sum(r => r.Difference!.Value),
            breakdown,
            rows);
    }
}
