using Medix.Infrastructure.Persistence;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Customers.Infrastructure;
using Medix.Modules.Identity.Contracts;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Customers.Features;

internal sealed class LoyaltyService(CustomersDbContext db, ISharedSqlSession sqlSession) : ILoyaltyService
{
    public async Task<IReadOnlyDictionary<Guid, int>> GetBalancesAsync(
        Guid branchId, IReadOnlyCollection<Guid> customerIds, CancellationToken cancellationToken)
    {
        if (customerIds.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        await sqlSession.EnlistAsync(db, cancellationToken);
        return await db.LoyaltyLedger.AsNoTracking()
            .Where(e => e.BranchId == branchId && customerIds.Contains(e.CustomerId))
            .GroupBy(e => e.CustomerId)
            .Select(g => new { CustomerId = g.Key, Points = g.Sum(x => x.Points) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Points, cancellationToken);
    }

    public async Task<Result> RecordSaleAsync(LoyaltySaleCommand command, CancellationToken cancellationToken)
    {
        if (command.EarnedPoints <= 0 && command.RedeemedPoints <= 0)
        {
            return Result.Success();
        }

        await sqlSession.EnlistAsync(db, cancellationToken);
        if (!await db.Customers.AsNoTracking().AnyAsync(c => c.Id == command.CustomerId && c.IsActive, cancellationToken))
        {
            return command.RedeemedPoints > 0
                ? Error.NotFound("customers.not_found", "العميل غير موجود أو موقوف")
                : Result.Success();
        }

        if (command.RedeemedPoints > 0)
        {
            await sqlSession.AcquireLockAsync(SqlLockNames.Loyalty(command.CustomerId), exclusive: true, cancellationToken);
            int balance = (await GetBalancesAsync(command.BranchId, [command.CustomerId], cancellationToken))
                .GetValueOrDefault(command.CustomerId);
            if (command.RedeemedPoints > balance)
            {
                return Error.Conflict("customers.loyalty_insufficient", $"رصيد النقاط {balance} بس، ومطلوب استبدال {command.RedeemedPoints}");
            }

            Add(LoyaltyEntryTypes.Redeem, -command.RedeemedPoints, command.RedeemedValue);
        }

        if (command.EarnedPoints > 0)
        {
            Add(LoyaltyEntryTypes.Earn, command.EarnedPoints, command.EarnedOn);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();

        void Add(string type, int points, decimal amount) => db.LoyaltyLedger.Add(new LoyaltyEntry
        {
            BranchId = command.BranchId,
            CustomerId = command.CustomerId,
            EntryType = type,
            Points = points,
            Amount = amount,
            DocType = "sale",
            DocId = command.InvoiceId,
            OccurredAt = command.OccurredAt,
            Note = command.InvoiceNumber,
        });
    }

    public async Task RecordReturnAsync(LoyaltyReturnCommand command, CancellationToken cancellationToken)
    {
        if (command.EarnedPointsBack <= 0 && command.RedeemedPointsBack <= 0)
        {
            return;
        }

        await sqlSession.EnlistAsync(db, cancellationToken);
        foreach (var (type, points) in new[]
                 {
                     (LoyaltyEntryTypes.ReturnReverse, -command.EarnedPointsBack),
                     (LoyaltyEntryTypes.RedeemRefund, command.RedeemedPointsBack),
                 })
        {
            if (points == 0)
            {
                continue;
            }

            db.LoyaltyLedger.Add(new LoyaltyEntry
            {
                BranchId = command.BranchId,
                CustomerId = command.CustomerId,
                EntryType = type,
                Points = points,
                Amount = command.RefundTotal,
                DocType = "sale_return",
                DocId = command.ReturnId,
                OccurredAt = command.OccurredAt,
                Note = command.ReturnNumber,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed record LoyaltyRowDto(
    DateTimeOffset OccurredAt, string EntryType, int Points, int RunningBalance, decimal Amount, string DocType, Guid DocId, string? Note);

public sealed record LoyaltyStatementDto(
    Guid CustomerId, string CustomerName, string? Phone, int Balance, decimal BalanceValue, IReadOnlyList<LoyaltyRowDto> Entries);

public sealed record AdjustLoyaltyRequest(int Points, string? Note);

public sealed class LoyaltyStatementHandler(CustomersDbContext db, IBranchDirectory branches)
{
    public async Task<Result<LoyaltyStatementDto>> Handle(Guid customerId, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, ct);
        var branch = await branches.ResolveBranchAsync(null, ct);
        if (customer is null || branch is null)
        {
            return Error.NotFound("customers.not_found", "العميل غير موجود");
        }

        var entries = await db.LoyaltyLedger.AsNoTracking()
            .Where(e => e.BranchId == branch.Id && e.CustomerId == customerId)
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.Id)
            .ToListAsync(ct);

        int running = 0;
        var rows = entries
            .Select(e => new LoyaltyRowDto(e.OccurredAt, e.EntryType, e.Points, running += e.Points, e.Amount, e.DocType, e.DocId, e.Note))
            .Reverse().ToList();
        return new LoyaltyStatementDto(
            customer.Id, customer.Name, customer.Phone, running,
            LoyaltyRules.ValueOf(Math.Max(0, running), branch.Settings.LoyaltyPointValue), rows);
    }
}

/// <summary>Manual correction or gift of points, with a written reason; it shows in the owner's activity log.</summary>
public sealed class AdjustLoyaltyHandler(
    CustomersDbContext db,
    ISharedSqlSession sqlSession,
    IBranchDirectory branches,
    IBranchWriterGuard writerGuard,
    ILoyaltyService loyalty,
    IActivityLog activity,
    TimeProvider clock)
{
    private const int MaxPoints = 1_000_000;

    public async Task<Result> Handle(Guid customerId, AdjustLoyaltyRequest request, CancellationToken ct)
    {
        string note = request.Note?.Trim() ?? "";
        if (request.Points == 0 || Math.Abs((long)request.Points) > MaxPoints)
        {
            return Error.Validation("customers.loyalty_points", "اكتب عدد النقاط، بالسالب لو هتخصم");
        }

        if (note.Length is 0 or > 200)
        {
            return Error.Validation("customers.loyalty_note", "اكتب سبب التعديل (لحد 200 حرف)");
        }

        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, ct);
        var branch = await branches.ResolveBranchAsync(null, ct);
        if (customer is null || branch is null)
        {
            return Error.NotFound("customers.not_found", "العميل غير موجود");
        }

        await writerGuard.EnsureWriterAsync(branch.Id, ct);
        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);
        await sqlSession.AcquireLockAsync(SqlLockNames.Loyalty(customerId), exclusive: true, ct);
        int balance = (await loyalty.GetBalancesAsync(branch.Id, [customerId], ct)).GetValueOrDefault(customerId);
        if (request.Points < 0 && balance + request.Points < 0)
        {
            return Error.Conflict("customers.loyalty_insufficient", $"رصيد النقاط {balance} بس");
        }

        var entry = new LoyaltyEntry
        {
            BranchId = branch.Id,
            CustomerId = customerId,
            EntryType = LoyaltyEntryTypes.Adjust,
            Points = request.Points,
            DocType = "loyalty_adjust",
            DocId = customerId,
            OccurredAt = clock.GetUtcNow(),
            Note = note,
        };
        db.LoyaltyLedger.Add(entry);
        await db.SaveChangesAsync(ct);
        await activity.RecordAsync(
            [
                new ActivityInput(
                    branch.Id, ActivityActions.LoyaltyAdjusted,
                    LoyaltyRules.ValueOf(Math.Abs(request.Points), branch.Settings.LoyaltyPointValue),
                    Details: $"{customer.Name}: {request.Points:+#;-#} نقطة، {note}"),
            ],
            ct);
        await tx.CommitAsync(ct);
        return Result.Success();
    }
}
