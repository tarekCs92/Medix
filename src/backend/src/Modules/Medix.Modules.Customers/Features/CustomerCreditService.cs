using Medix.Infrastructure.Persistence;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Customers.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Customers.Features;

internal sealed class CustomerCreditService(
    CustomersDbContext db,
    ISharedSqlSession sqlSession,
    ITenantContext tenantContext) : ICustomerCreditService
{
    public async Task<Result<CustomerCreditSummary>> ChargeSaleCreditAsync(
        ChargeCustomerCreditCommand command,
        CancellationToken cancellationToken)
    {
        Guid tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Cannot charge customer credit without a tenant in context.");

        await sqlSession.EnlistAsync(db, cancellationToken);

        var customer = await db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == command.CustomerId, cancellationToken);

        if (customer is null)
        {
            return Error.NotFound("customers.not_found", "العميل غير موجود");
        }

        decimal currentBalance = await db.CustomerLedger.AsNoTracking()
            .Where(e => e.CustomerId == customer.Id)
            .SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;

        decimal charge = decimal.Round(command.Amount, 2, MidpointRounding.AwayFromZero);
        var check = CustomerCreditRules.CanChargeCredit(
            customer.IsActive,
            customer.AllowCredit,
            customer.CreditLimit,
            currentBalance,
            charge);

        if (!check.IsSuccess)
        {
            return check.Error!;
        }

        db.CustomerLedger.Add(new CustomerLedgerEntry
        {
            TenantId = tenantId,
            BranchId = command.BranchId,
            CustomerId = customer.Id,
            EntryType = CustomerLedgerEntryTypes.Sale,
            Amount = charge,
            DocType = command.DocType,
            DocId = command.DocId,
            OccurredAt = command.OccurredAt,
            Note = command.Note,
        });

        await db.SaveChangesAsync(cancellationToken);

        return new CustomerCreditSummary(
            customer.Id,
            customer.Code,
            customer.Name,
            customer.Phone,
            customer.AllowCredit,
            customer.CreditLimit,
            currentBalance + charge,
            customer.IsActive,
            customer.Address);
    }

    public async Task<Result> CreditSaleReturnAsync(
        CreditCustomerReturnCommand command,
        CancellationToken cancellationToken)
    {
        Guid tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Cannot credit customer return without a tenant in context.");

        await sqlSession.EnlistAsync(db, cancellationToken);

        bool exists = await db.Customers.AsNoTracking()
            .AnyAsync(c => c.Id == command.CustomerId, cancellationToken);

        if (!exists)
        {
            return Error.NotFound("customers.not_found", "العميل غير موجود");
        }

        decimal amount = decimal.Round(Math.Abs(command.Amount), 2, MidpointRounding.AwayFromZero);
        if (amount <= 0m)
        {
            return Result.Success();
        }

        db.CustomerLedger.Add(new CustomerLedgerEntry
        {
            TenantId = tenantId,
            BranchId = command.BranchId,
            CustomerId = command.CustomerId,
            EntryType = CustomerLedgerEntryTypes.Return,
            Amount = -amount,
            DocType = command.DocType,
            DocId = command.DocId,
            OccurredAt = command.OccurredAt,
            Note = command.Note,
        });

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<IReadOnlyList<CustomerCreditSummary>> QuickSearchAsync(
        string? query,
        int limit,
        CancellationToken cancellationToken)
    {
        limit = Math.Clamp(limit, 1, 50);
        var q = db.Customers.AsNoTracking().Where(c => c.IsActive);

        if (!string.IsNullOrWhiteSpace(query))
        {
            string term = query.Trim();
            q = q.Where(c => c.Name.Contains(term) || c.Code.Contains(term) || (c.Phone != null && c.Phone.Contains(term)));
        }

        var rows = await q
            .OrderBy(c => c.Name)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return await ToSummariesAsync(rows, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, CustomerCreditSummary>> GetByIdsAsync(
        IReadOnlyCollection<Guid> customerIds,
        CancellationToken cancellationToken)
    {
        if (customerIds.Count == 0)
        {
            return new Dictionary<Guid, CustomerCreditSummary>();
        }

        await sqlSession.EnlistAsync(db, cancellationToken);
        var rows = await db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .ToListAsync(cancellationToken);
        return (await ToSummariesAsync(rows, cancellationToken)).ToDictionary(c => c.Id);
    }

    private async Task<IReadOnlyList<CustomerCreditSummary>> ToSummariesAsync(
        IReadOnlyList<Customer> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(r => r.Id).ToList();
        var balances = await db.CustomerLedger.AsNoTracking()
            .Where(e => ids.Contains(e.CustomerId))
            .GroupBy(e => e.CustomerId)
            .Select(g => new { CustomerId = g.Key, Balance = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Balance, cancellationToken);

        return rows.Select(c => new CustomerCreditSummary(
            c.Id,
            c.Code,
            c.Name,
            c.Phone,
            c.AllowCredit,
            c.CreditLimit,
            balances.GetValueOrDefault(c.Id, 0m),
            c.IsActive,
            c.Address)).ToList();
    }
}
