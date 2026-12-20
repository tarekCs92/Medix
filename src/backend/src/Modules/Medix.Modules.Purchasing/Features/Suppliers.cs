using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Purchasing.Features;

public sealed record SupplierDto(
    Guid Id,
    string Name,
    string? Phone,
    string? Address,
    string? ContactPerson,
    string? TaxRegNo,
    int? PaymentTermsDays,
    string? Notes,
    bool IsActive,
    decimal Balance);

public sealed record SupplierLedgerItemDto(
    Guid Id,
    string EntryType,
    decimal Amount,
    decimal RunningBalance,
    string DocType,
    Guid DocId,
    DateTimeOffset OccurredAt,
    string? Note);

public sealed record SupplierStatementDto(SupplierDto Supplier, IReadOnlyList<SupplierLedgerItemDto> Entries);

public sealed record CreateSupplierRequest(
    string Name,
    string? Phone,
    string? Address,
    string? ContactPerson,
    string? TaxRegNo,
    int? PaymentTermsDays,
    string? Notes,
    decimal OpeningBalance = 0m);

public sealed record UpdateSupplierRequest(
    string Name,
    string? Phone,
    string? Address,
    string? ContactPerson,
    string? TaxRegNo,
    int? PaymentTermsDays,
    string? Notes,
    bool IsActive);

public sealed class CreateSupplierValidator : AbstractValidator<CreateSupplierRequest>
{
    public CreateSupplierValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.Address).MaximumLength(300);
        RuleFor(x => x.ContactPerson).MaximumLength(150);
        RuleFor(x => x.TaxRegNo).MaximumLength(50);
        RuleFor(x => x.PaymentTermsDays).InclusiveBetween(0, 365).When(x => x.PaymentTermsDays.HasValue);
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class UpdateSupplierValidator : AbstractValidator<UpdateSupplierRequest>
{
    public UpdateSupplierValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Phone).MaximumLength(32);
        RuleFor(x => x.Address).MaximumLength(300);
        RuleFor(x => x.ContactPerson).MaximumLength(150);
        RuleFor(x => x.TaxRegNo).MaximumLength(50);
        RuleFor(x => x.PaymentTermsDays).InclusiveBetween(0, 365).When(x => x.PaymentTermsDays.HasValue);
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class ListSuppliersHandler(PurchasingDbContext db)
{
    public async Task<IReadOnlyList<SupplierDto>> Handle(string? search, bool? activeOnly, CancellationToken ct)
    {
        var query = db.Suppliers.AsNoTracking();
        if (activeOnly == true)
        {
            query = query.Where(s => s.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            query = query.Where(s => s.Name.Contains(term) || (s.Phone != null && s.Phone.Contains(term)));
        }

        var suppliers = await query.OrderBy(s => s.Name).ToListAsync(ct);
        var ids = suppliers.Select(s => s.Id).ToList();

        var balances = ids.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await db.SupplierLedger.AsNoTracking()
                .Where(e => ids.Contains(e.SupplierId))
                .GroupBy(e => e.SupplierId)
                .Select(g => new { SupplierId = g.Key, Balance = g.Sum(x => x.Amount) })
                .ToDictionaryAsync(x => x.SupplierId, x => x.Balance, ct);

        return suppliers.Select(s => new SupplierDto(
            s.Id, s.Name, s.Phone, s.Address, s.ContactPerson, s.TaxRegNo,
            s.PaymentTermsDays, s.Notes, s.IsActive,
            balances.TryGetValue(s.Id, out decimal bal) ? bal : 0m)).ToList();
    }
}

public sealed class GetSupplierHandler(PurchasingDbContext db)
{
    public async Task<Result<SupplierDto>> Handle(Guid id, CancellationToken ct)
    {
        var s = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null)
        {
            return Error.NotFound("purchasing.supplier_not_found", "الموزع غير موجود");
        }

        decimal balance = await db.SupplierLedger.AsNoTracking()
            .Where(e => e.SupplierId == id)
            .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

        return new SupplierDto(
            s.Id, s.Name, s.Phone, s.Address, s.ContactPerson, s.TaxRegNo,
            s.PaymentTermsDays, s.Notes, s.IsActive, balance);
    }
}

public sealed class GetSupplierStatementHandler(PurchasingDbContext db)
{
    public async Task<Result<SupplierStatementDto>> Handle(Guid supplierId, CancellationToken ct)
    {
        var s = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == supplierId, ct);
        if (s is null)
        {
            return Error.NotFound("purchasing.supplier_not_found", "الموزع غير موجود");
        }

        var rows = await db.SupplierLedger.AsNoTracking()
            .Where(e => e.SupplierId == supplierId)
            .OrderBy(e => e.OccurredAt)
            .ThenBy(e => e.CreatedAt)
            .ToListAsync(ct);

        decimal running = 0m;
        var items = new List<SupplierLedgerItemDto>(rows.Count);
        foreach (var r in rows)
        {
            running += r.Amount;
            items.Add(new SupplierLedgerItemDto(
                r.Id, r.EntryType, r.Amount, running, r.DocType, r.DocId, r.OccurredAt, r.Note));
        }

        var dto = new SupplierDto(
            s.Id, s.Name, s.Phone, s.Address, s.ContactPerson, s.TaxRegNo,
            s.PaymentTermsDays, s.Notes, s.IsActive, running);

        return new SupplierStatementDto(dto, items);
    }
}

public sealed class CreateSupplierHandler(
    PurchasingDbContext db,
    IBranchDirectory branches,
    ISharedSqlSession sqlSession,
    TimeProvider clock)
{
    public async Task<Result<SupplierDto>> Handle(CreateSupplierRequest request, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null)
        {
            return Error.Validation("purchasing.no_branch", "مفيش فرع نشط في الصيدلية");
        }

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        var supplier = new Supplier
        {
            Name = request.Name.Trim(),
            Phone = Clean(request.Phone),
            Address = Clean(request.Address),
            ContactPerson = Clean(request.ContactPerson),
            TaxRegNo = Clean(request.TaxRegNo),
            PaymentTermsDays = request.PaymentTermsDays,
            Notes = Clean(request.Notes),
            IsActive = true,
        };
        db.Suppliers.Add(supplier);

        decimal opening = PurchaseCalculator.RoundMoney(request.OpeningBalance);
        if (opening != 0m)
        {
            db.SupplierLedger.Add(new SupplierLedgerEntry
            {
                BranchId = branch.Id,
                SupplierId = supplier.Id,
                EntryType = SupplierLedgerEntryType.Opening,
                Amount = opening,
                DocType = "opening",
                DocId = supplier.Id,
                OccurredAt = clock.GetUtcNow(),
                Note = "رصيد افتتاحي",
            });
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new SupplierDto(
            supplier.Id, supplier.Name, supplier.Phone, supplier.Address, supplier.ContactPerson,
            supplier.TaxRegNo, supplier.PaymentTermsDays, supplier.Notes, supplier.IsActive, opening);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class UpdateSupplierHandler(PurchasingDbContext db)
{
    public async Task<Result<SupplierDto>> Handle(Guid id, UpdateSupplierRequest request, CancellationToken ct)
    {
        var s = await db.Suppliers.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null)
        {
            return Error.NotFound("purchasing.supplier_not_found", "الموزع غير موجود");
        }

        s.Name = request.Name.Trim();
        s.Phone = Clean(request.Phone);
        s.Address = Clean(request.Address);
        s.ContactPerson = Clean(request.ContactPerson);
        s.TaxRegNo = Clean(request.TaxRegNo);
        s.PaymentTermsDays = request.PaymentTermsDays;
        s.Notes = Clean(request.Notes);
        s.IsActive = request.IsActive;

        await db.SaveChangesAsync(ct);

        decimal balance = await db.SupplierLedger.AsNoTracking()
            .Where(e => e.SupplierId == id)
            .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

        return new SupplierDto(
            s.Id, s.Name, s.Phone, s.Address, s.ContactPerson, s.TaxRegNo,
            s.PaymentTermsDays, s.Notes, s.IsActive, balance);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
