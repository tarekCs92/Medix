using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Customers.Infrastructure;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Treasury.Contracts;
using Medix.Modules.Treasury.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Customers.Features;

public sealed record CustomerPaymentDto(
    Guid Id,
    Guid BranchId,
    string Number,
    Guid CustomerId,
    string CustomerName,
    decimal Amount,
    string Method,
    DateTimeOffset ReceivedAt,
    Guid ShiftId,
    string? Notes);

public sealed record CreateCustomerPaymentRequest(
    Guid? BranchId,
    Guid CustomerId,
    decimal Amount,
    string Method,
    string? Notes);

internal sealed class CreateCustomerPaymentValidator : AbstractValidator<CreateCustomerPaymentRequest>
{
    public CreateCustomerPaymentValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("اختر العميل");
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("المبلغ يجب أن يكون أكبر من صفر");
        RuleFor(x => x.Method)
            .Must(m => CustomerPaymentMethods.All.Contains(m))
            .WithMessage("طريقة التحصيل غير مدعومة");
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class ListCustomerPaymentsHandler(CustomersDbContext db)
{
    public async Task<PagedResult<CustomerPaymentDto>> Handle(
        Guid? customerId,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = from p in db.CustomerPayments.AsNoTracking()
                    join c in db.Customers.AsNoTracking() on p.CustomerId equals c.Id
                    select new { p, c.Name };

        if (customerId is { } cid && cid != Guid.Empty)
        {
            query = query.Where(x => x.p.CustomerId == cid);
        }

        int total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.p.ReceivedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new CustomerPaymentDto(
                x.p.Id, x.p.BranchId, x.p.Number, x.p.CustomerId, x.Name,
                x.p.Amount, x.p.Method, x.p.ReceivedAt, x.p.ShiftId, x.p.Notes))
            .ToListAsync(ct);

        return new PagedResult<CustomerPaymentDto>(items, total, page, pageSize);
    }
}

public sealed class CreateCustomerPaymentHandler(
    CustomersDbContext db,
    IBranchDirectory branches,
    ITreasuryService treasury,
    IDocumentNumberGenerator numbers,
    ISharedSqlSession sqlSession,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<CustomerPaymentDto>> Handle(CreateCustomerPaymentRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId || context.UserId is not { } userId)
        {
            return Error.Unauthorized("customers.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
        if (branch is null || !branch.IsActive)
        {
            return Error.NotFound("customers.branch_not_found", "الفرع غير موجود أو غير نشط");
        }

        var customer = await db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == request.CustomerId, ct);
        if (customer is null)
        {
            return Error.NotFound("customers.not_found", "العميل غير موجود");
        }

        var openShift = await treasury.GetOpenShiftAsync(branch.Id, userId, ct);
        if (openShift is null)
        {
            return Error.Conflict("customers.no_open_shift", "يجب فتح وردية قبل تحصيل دفعة من العميل");
        }

        var now = clock.GetUtcNow();
        decimal amount = decimal.Round(request.Amount, 2, MidpointRounding.AwayFromZero);

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        string number = await numbers.NextNumberAsync(branch.Id, DocumentTypes.CustomerPayment, now, ct);

        var payment = new CustomerPayment
        {
            TenantId = tenantId,
            BranchId = branch.Id,
            Number = number,
            CustomerId = customer.Id,
            Amount = amount,
            Method = request.Method,
            ReceivedAt = now,
            ShiftId = openShift.Id,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
        };

        db.CustomerPayments.Add(payment);
        db.CustomerLedger.Add(new CustomerLedgerEntry
        {
            TenantId = tenantId,
            BranchId = branch.Id,
            CustomerId = customer.Id,
            EntryType = CustomerLedgerEntryTypes.Payment,
            Amount = -amount,
            DocType = "customer_payment",
            DocId = payment.Id,
            OccurredAt = now,
            Note = number,
        });

        await db.SaveChangesAsync(ct);

        await treasury.RecordCashMovementsAsync(
            [
                new RecordCashMovementInput(
                    branch.Id,
                    openShift.Id,
                    CashMovementTypes.CustomerPayment,
                    request.Method,
                    amount,
                    "customer_payment",
                    payment.Id,
                    now,
                    number),
            ],
            ct);

        await tx.CommitAsync(ct);

        return new CustomerPaymentDto(
            payment.Id, payment.BranchId, payment.Number, payment.CustomerId, customer.Name,
            payment.Amount, payment.Method, payment.ReceivedAt, payment.ShiftId, payment.Notes);
    }
}
