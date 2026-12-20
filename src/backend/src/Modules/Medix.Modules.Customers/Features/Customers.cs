using FluentValidation;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Customers.Infrastructure;
using Medix.Modules.Identity.Contracts;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Customers.Features;

public sealed record CustomerDto(
    Guid Id,
    string Code,
    string Name,
    string? Phone,
    string? Phone2,
    string? Address,
    bool AllowCredit,
    decimal? CreditLimit,
    string? Notes,
    bool IsActive,
    decimal Balance);

public sealed record CustomerLedgerRowDto(
    Guid Id,
    string EntryType,
    decimal Amount,
    decimal RunningBalance,
    string DocType,
    Guid DocId,
    DateTimeOffset OccurredAt,
    string? Note);

public sealed record CustomerStatementDto(
    CustomerDto Customer,
    IReadOnlyList<CustomerLedgerRowDto> Entries);

public sealed record CreateCustomerRequest(
    string? Code,
    string Name,
    string? Phone,
    string? Phone2,
    string? Address,
    bool AllowCredit,
    decimal? CreditLimit,
    decimal OpeningBalance,
    string? Notes,
    bool IsActive = true);

public sealed record UpdateCustomerRequest(
    string Name,
    string? Phone,
    string? Phone2,
    string? Address,
    bool AllowCredit,
    decimal? CreditLimit,
    string? Notes,
    bool IsActive);

internal sealed class CreateCustomerValidator : AbstractValidator<CreateCustomerRequest>
{
    public CreateCustomerValidator()
    {
        RuleFor(x => x.Code).MaximumLength(32);
        RuleFor(x => x.Name).NotEmpty().WithMessage("اسم العميل مطلوب").MaximumLength(200);
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.Phone2).MaximumLength(32);
        RuleFor(x => x.Address).MaximumLength(300);
        RuleFor(x => x.CreditLimit).GreaterThanOrEqualTo(0m).When(x => x.CreditLimit.HasValue).WithMessage("حد الائتمان لا يمكن أن يكون سالبًا");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

internal sealed class UpdateCustomerValidator : AbstractValidator<UpdateCustomerRequest>
{
    public UpdateCustomerValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("اسم العميل مطلوب").MaximumLength(200);
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.Phone2).MaximumLength(32);
        RuleFor(x => x.Address).MaximumLength(300);
        RuleFor(x => x.CreditLimit).GreaterThanOrEqualTo(0m).When(x => x.CreditLimit.HasValue).WithMessage("حد الائتمان لا يمكن أن يكون سالبًا");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class ListCustomersHandler(CustomersDbContext db)
{
    public async Task<IReadOnlyList<CustomerDto>> Handle(string? search, bool? activeOnly, CancellationToken ct)
    {
        var query = db.Customers.AsNoTracking();
        if (activeOnly is true)
        {
            query = query.Where(c => c.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            query = query.Where(c => c.Name.Contains(term) || c.Code.Contains(term) || (c.Phone != null && c.Phone.Contains(term)));
        }

        var rows = await query.OrderBy(c => c.Name).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(r => r.Id).ToList();
        var balances = await db.CustomerLedger.AsNoTracking()
            .Where(e => ids.Contains(e.CustomerId))
            .GroupBy(e => e.CustomerId)
            .Select(g => new { CustomerId = g.Key, Balance = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Balance, ct);

        return rows.Select(c => new CustomerDto(
            c.Id, c.Code, c.Name, c.Phone, c.Phone2, c.Address,
            c.AllowCredit, c.CreditLimit, c.Notes, c.IsActive,
            balances.GetValueOrDefault(c.Id, 0m))).ToList();
    }
}

public sealed class GetCustomerHandler(CustomersDbContext db)
{
    public async Task<Result<CustomerDto>> Handle(Guid id, CancellationToken ct)
    {
        var c = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null)
        {
            return Error.NotFound("customers.not_found", "العميل غير موجود");
        }

        decimal balance = await db.CustomerLedger.AsNoTracking()
            .Where(e => e.CustomerId == c.Id)
            .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

        return new CustomerDto(
            c.Id, c.Code, c.Name, c.Phone, c.Phone2, c.Address,
            c.AllowCredit, c.CreditLimit, c.Notes, c.IsActive, balance);
    }
}

public sealed class CreateCustomerHandler(
    CustomersDbContext db,
    IBranchDirectory branches,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<CustomerDto>> Handle(CreateCustomerRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("customers.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        string code = string.IsNullOrWhiteSpace(request.Code)
            ? $"C-{NewId.Next().ToString("N")[..8].ToUpperInvariant()}"
            : Customer.NormalizeCode(request.Code);

        bool duplicate = await db.Customers.AsNoTracking().AnyAsync(c => c.Code == code, ct);
        if (duplicate)
        {
            return Error.Conflict("customers.duplicate_code", $"كود العميل {code} مستخدم بالفعل");
        }

        var customer = new Customer
        {
            TenantId = tenantId,
            Code = code,
            Name = request.Name.Trim(),
            Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim(),
            Phone2 = string.IsNullOrWhiteSpace(request.Phone2) ? null : request.Phone2.Trim(),
            Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim(),
            AllowCredit = request.AllowCredit,
            CreditLimit = request.CreditLimit.HasValue
                ? decimal.Round(request.CreditLimit.Value, 2, MidpointRounding.AwayFromZero)
                : null,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            IsActive = request.IsActive,
        };

        db.Customers.Add(customer);

        decimal opening = decimal.Round(request.OpeningBalance, 2, MidpointRounding.AwayFromZero);
        if (opening != 0m)
        {
            var branch = await branches.ResolveBranchAsync(null, ct);
            if (branch is null)
            {
                return Error.NotFound("customers.branch_not_found", "لا يوجد فرع نشط لتسجيل الرصيد الافتتاحي");
            }

            db.CustomerLedger.Add(new CustomerLedgerEntry
            {
                TenantId = tenantId,
                BranchId = branch.Id,
                CustomerId = customer.Id,
                EntryType = CustomerLedgerEntryTypes.Opening,
                Amount = opening,
                DocType = "opening",
                DocId = customer.Id,
                OccurredAt = clock.GetUtcNow(),
                Note = "رصيد افتتاحي",
            });
        }

        await db.SaveChangesAsync(ct);

        return new CustomerDto(
            customer.Id, customer.Code, customer.Name, customer.Phone, customer.Phone2, customer.Address,
            customer.AllowCredit, customer.CreditLimit, customer.Notes, customer.IsActive, opening);
    }
}

public sealed class UpdateCustomerHandler(CustomersDbContext db)
{
    public async Task<Result<CustomerDto>> Handle(Guid id, UpdateCustomerRequest request, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null)
        {
            return Error.NotFound("customers.not_found", "العميل غير موجود");
        }

        customer.Name = request.Name.Trim();
        customer.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        customer.Phone2 = string.IsNullOrWhiteSpace(request.Phone2) ? null : request.Phone2.Trim();
        customer.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
        customer.AllowCredit = request.AllowCredit;
        customer.CreditLimit = request.CreditLimit.HasValue
            ? decimal.Round(request.CreditLimit.Value, 2, MidpointRounding.AwayFromZero)
            : null;
        customer.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        customer.IsActive = request.IsActive;

        await db.SaveChangesAsync(ct);

        decimal balance = await db.CustomerLedger.AsNoTracking()
            .Where(e => e.CustomerId == customer.Id)
            .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

        return new CustomerDto(
            customer.Id, customer.Code, customer.Name, customer.Phone, customer.Phone2, customer.Address,
            customer.AllowCredit, customer.CreditLimit, customer.Notes, customer.IsActive, balance);
    }
}

public sealed class GetCustomerStatementHandler(CustomersDbContext db)
{
    public async Task<Result<CustomerStatementDto>> Handle(Guid customerId, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null)
        {
            return Error.NotFound("customers.not_found", "العميل غير موجود");
        }

        var entries = await db.CustomerLedger.AsNoTracking()
            .Where(e => e.CustomerId == customerId)
            .OrderBy(e => e.OccurredAt)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        decimal running = 0m;
        var rows = new List<CustomerLedgerRowDto>(entries.Count);
        foreach (var e in entries)
        {
            running += e.Amount;
            rows.Add(new CustomerLedgerRowDto(e.Id, e.EntryType, e.Amount, running, e.DocType, e.DocId, e.OccurredAt, e.Note));
        }

        var dto = new CustomerDto(
            customer.Id, customer.Code, customer.Name, customer.Phone, customer.Phone2, customer.Address,
            customer.AllowCredit, customer.CreditLimit, customer.Notes, customer.IsActive, running);

        return new CustomerStatementDto(dto, rows);
    }
}
