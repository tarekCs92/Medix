using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.Modules.Treasury.Contracts;
using Medix.Modules.Treasury.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Purchasing.Features;

public sealed record SupplierPaymentDto(
    Guid Id,
    string Number,
    Guid BranchId,
    Guid SupplierId,
    string SupplierName,
    decimal Amount,
    string Method,
    string? Reference,
    DateTimeOffset PaidAt,
    string? Notes)
{
    /// <summary>Paid in cash with no shift open, so no drawer shows it.</summary>
    public bool CashOutsideShift { get; init; }
}

public sealed record CreateSupplierPaymentRequest(
    Guid? BranchId,
    Guid SupplierId,
    decimal Amount,
    string Method,
    string? Reference,
    string? Notes);

public sealed class CreateSupplierPaymentValidator : AbstractValidator<CreateSupplierPaymentRequest>
{
    public CreateSupplierPaymentValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty().WithMessage("اختار الموزع");
        RuleFor(x => x.Amount).GreaterThan(0).WithMessage("مبلغ السداد لازم يكون أكبر من صفر");
        RuleFor(x => x.Method).Must(m => SupplierPaymentMethod.All.Contains(m))
            .WithMessage("طريقة السداد غير صحيحة");
        RuleFor(x => x.Reference).MaximumLength(100);
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class ListSupplierPaymentsHandler(PurchasingDbContext db)
{
    public async Task<PagedResult<SupplierPaymentDto>> Handle(
        Guid? supplierId,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.SupplierPayments.AsNoTracking();
        if (supplierId is { } sid && sid != Guid.Empty)
        {
            query = query.Where(p => p.SupplierId == sid);
        }

        int total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(p => p.PaidAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new SupplierPaymentDto(
                p.Id,
                p.Number,
                p.BranchId,
                p.SupplierId,
                db.Suppliers.Where(s => s.Id == p.SupplierId).Select(s => s.Name).FirstOrDefault() ?? "",
                p.Amount,
                p.Method,
                p.Reference,
                p.PaidAt,
                p.Notes))
            .ToListAsync(ct);

        return new PagedResult<SupplierPaymentDto>(items, total, page, pageSize);
    }
}

public sealed class CreateSupplierPaymentHandler(
    PurchasingDbContext db,
    ISharedSqlSession sqlSession,
    IBranchDirectory branches,
    IDocumentNumberGenerator numbers,
    ITreasuryService treasury,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<SupplierPaymentDto>> Handle(CreateSupplierPaymentRequest request, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
        if (branch is null)
        {
            return Error.Validation("purchasing.no_branch", "الفرع غير موجود");
        }

        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == request.SupplierId, ct);
        if (supplier is null)
        {
            return Error.NotFound("purchasing.supplier_not_found", "الموزع غير موجود");
        }

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        var now = clock.GetUtcNow();
        string number = await numbers.NextNumberAsync(branch.Id, DocumentTypes.SupplierPayment, now, ct);
        decimal amount = PurchaseCalculator.RoundMoney(request.Amount);

        OpenShiftInfo? openShift = null;
        if (request.Method == SupplierPaymentMethod.Cash && context.UserId is { } userId)
        {
            openShift = await treasury.GetOpenShiftAsync(branch.Id, userId, ct);
        }

        var payment = new SupplierPayment
        {
            BranchId = branch.Id,
            Number = number,
            SupplierId = supplier.Id,
            Amount = amount,
            Method = request.Method,
            Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
            PaidAt = now,
            ShiftId = openShift?.Id,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
        };
        db.SupplierPayments.Add(payment);

        db.SupplierLedger.Add(new SupplierLedgerEntry
        {
            BranchId = branch.Id,
            SupplierId = supplier.Id,
            EntryType = SupplierLedgerEntryType.Payment,
            Amount = -amount,
            DocType = "supplier_payment",
            DocId = payment.Id,
            OccurredAt = now,
            Note = number,
        });

        await db.SaveChangesAsync(ct);

        if (openShift is not null)
        {
            await treasury.RecordCashMovementsAsync(
                [
                    new RecordCashMovementInput(
                        branch.Id,
                        openShift.Id,
                        CashMovementTypes.SupplierPayment,
                        PaymentMethods.Cash,
                        -amount,
                        "supplier_payment",
                        payment.Id,
                        now,
                        $"{number} · {supplier.Name}"),
                ],
                ct);
        }

        await tx.CommitAsync(ct);

        return new SupplierPaymentDto(
            payment.Id, payment.Number, payment.BranchId, payment.SupplierId,
            supplier.Name, payment.Amount, payment.Method, payment.Reference, payment.PaidAt, payment.Notes)
        {
            CashOutsideShift = payment.Method == SupplierPaymentMethod.Cash && openShift is null,
        };
    }
}
