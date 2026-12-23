using Medix.Infrastructure.Persistence;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Identity.Features;

internal sealed class ActivityLog(
    IdentityDbContext db,
    ISharedSqlSession sqlSession,
    ITenantContext context,
    TimeProvider clock) : IActivityLog
{
    private const int MaxDetails = 500;

    public async Task RecordAsync(IReadOnlyList<ActivityInput> entries, CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
        {
            return;
        }

        await sqlSession.EnlistAsync(db, cancellationToken);
        var now = clock.GetUtcNow();
        foreach (var e in entries)
        {
            db.ActivityLog.Add(new ActivityEntry
            {
                BranchId = e.BranchId,
                Action = e.Action,
                OccurredAt = now,
                UserId = context.UserId,
                ApprovedBy = e.ApprovedBy,
                Amount = e.Amount is { } amount ? decimal.Round(amount, 2, MidpointRounding.AwayFromZero) : null,
                DocType = e.DocType,
                DocId = e.DocId,
                DocNumber = e.DocNumber,
                Details = e.Details is { Length: > MaxDetails } text ? text[..MaxDetails] : e.Details,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed record ActivityEntryDto(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Action,
    Guid? UserId,
    string? UserName,
    string? ApproverName,
    decimal? Amount,
    string? DocType,
    Guid? DocId,
    string? DocNumber,
    string? Details);

public sealed record ActivityUserTotalDto(Guid? UserId, string UserName, string Action, int Count, decimal Amount);

public sealed record ActivityPageDto(PagedResult<ActivityEntryDto> Entries, IReadOnlyList<ActivityUserTotalDto> Totals);

/// <summary>The owner's screen: every sensitive action in a period, plus totals per user to spot who stands out.</summary>
public sealed class ListActivityHandler(IdentityDbContext db)
{
    public async Task<ActivityPageDto> Handle(
        DateOnly from, DateOnly to, Guid? branchId, Guid? userId, string? action, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var (startUtc, endUtc) = CairoTime.ToUtcRange(from, to);

        var query = db.ActivityLog.AsNoTracking().Where(e => e.OccurredAt >= startUtc && e.OccurredAt < endUtc);
        if (branchId is { } b && b != Guid.Empty)
        {
            query = query.Where(e => e.BranchId == b);
        }

        if (userId is { } u && u != Guid.Empty)
        {
            query = query.Where(e => e.UserId == u);
        }

        // Totals ignore the action filter, so choosing one action does not hide the rest of the picture.
        var totals = await query
            .GroupBy(e => new { e.UserId, e.Action })
            .Select(g => new { g.Key.UserId, g.Key.Action, Count = g.Count(), Amount = g.Sum(e => e.Amount) ?? 0m })
            .ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(action))
        {
            query = query.Where(e => e.Action == action);
        }

        int total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        var userIds = rows.Select(r => r.UserId).Concat(rows.Select(r => r.ApprovedBy)).Concat(totals.Select(t => t.UserId))
            .OfType<Guid>().Distinct().ToList();
        var names = await db.Users.AsNoTracking()
            .Where(x => userIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        string? NameOf(Guid? id) => id is { } key ? names.GetValueOrDefault(key) : null;

        return new ActivityPageDto(
            new PagedResult<ActivityEntryDto>(
                rows.Select(r => new ActivityEntryDto(
                    r.Id, r.OccurredAt, r.Action, r.UserId, NameOf(r.UserId), NameOf(r.ApprovedBy),
                    r.Amount, r.DocType, r.DocId, r.DocNumber, r.Details)).ToList(),
                total, page, pageSize),
            totals.Select(t => new ActivityUserTotalDto(t.UserId, NameOf(t.UserId) ?? "-", t.Action, t.Count, t.Amount))
                .OrderBy(t => t.UserName).ThenByDescending(t => t.Amount).ToList());
    }
}
