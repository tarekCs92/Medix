using Medix.Infrastructure.Persistence;
using Medix.Modules.Treasury.Contracts;
using Medix.Modules.Treasury.Domain;
using Medix.Modules.Treasury.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Treasury.Features;

internal sealed class TreasuryService(
    TreasuryDbContext db,
    ISharedSqlSession sqlSession,
    ITenantContext tenantContext) : ITreasuryService
{
    public async Task<OpenShiftInfo?> GetOpenShiftAsync(Guid branchId, Guid userId, CancellationToken cancellationToken)
    {
        await sqlSession.EnlistAsync(db, cancellationToken);

        return await db.Shifts.AsNoTracking()
            .Where(s => s.BranchId == branchId && s.UserId == userId && s.Status == ShiftStatuses.Open)
            .Select(s => new OpenShiftInfo(
                s.Id,
                s.BranchId,
                s.UserId,
                s.Number,
                s.TerminalName,
                s.OpenedAt,
                s.OpeningCash))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task RecordCashMovementsAsync(
        IReadOnlyList<RecordCashMovementInput> movements,
        CancellationToken cancellationToken)
    {
        if (movements.Count == 0)
        {
            return;
        }

        Guid tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Cannot record cash movements without a tenant in context.");

        await sqlSession.EnlistAsync(db, cancellationToken);

        foreach (var item in movements)
        {
            if (item.Amount == 0m)
            {
                continue;
            }

            db.CashMovements.Add(new CashMovement
            {
                TenantId = tenantId,
                BranchId = item.BranchId,
                ShiftId = item.ShiftId,
                Type = item.Type,
                Method = item.Method,
                Amount = decimal.Round(item.Amount, 2, MidpointRounding.AwayFromZero),
                DocType = item.DocType,
                DocId = item.DocId,
                OccurredAt = item.OccurredAt,
                Note = item.Note,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
