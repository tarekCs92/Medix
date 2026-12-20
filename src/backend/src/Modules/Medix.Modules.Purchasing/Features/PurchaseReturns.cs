using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.Modules.Treasury.Contracts;
using Medix.Modules.Treasury.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Purchasing.Features;

public sealed record PurchaseReturnLineInput(
    Guid ProductId,
    Guid BatchId,
    Guid UnitId,
    decimal Qty,
    decimal UnitCost,
    string? Reason);

public sealed record CreatePurchaseReturnRequest(
    Guid? BranchId,
    Guid SupplierId,
    Guid? OriginalInvoiceId,
    DateOnly? ReturnDate,
    string Settlement,
    string? Notes,
    IReadOnlyList<PurchaseReturnLineInput> Lines);

public sealed record PurchaseReturnListItemDto(
    Guid Id,
    Guid BranchId,
    string Number,
    Guid SupplierId,
    string SupplierName,
    DateOnly ReturnDate,
    string Status,
    string Settlement,
    decimal Total,
    int LineCount);

public sealed record PurchaseReturnLineDto(
    Guid Id,
    Guid ProductId,
    string ProductNameAr,
    string ProductNameEn,
    Guid BatchId,
    Guid UnitId,
    string UnitName,
    int UnitFactor,
    decimal Qty,
    decimal UnitCost,
    decimal LineTotal,
    string? Reason);

public sealed record PurchaseReturnDetailDto(
    Guid Id,
    Guid BranchId,
    string Number,
    Guid SupplierId,
    string SupplierName,
    Guid? OriginalInvoiceId,
    DateOnly ReturnDate,
    string Status,
    string Settlement,
    decimal Total,
    DateTimeOffset? PostedAt,
    Guid? PostedBy,
    string? Notes,
    IReadOnlyList<PurchaseReturnLineDto> Lines);

internal sealed class CreatePurchaseReturnValidator : AbstractValidator<CreatePurchaseReturnRequest>
{
    public CreatePurchaseReturnValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty().WithMessage("اختر الموزع");
        RuleFor(x => x.Settlement)
            .Must(s => PurchaseReturnSettlement.All.Contains(s))
            .WithMessage("طريقة التسوية غير مدعومة");
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("أضف صنفًا واحدًا على الأقل");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.ProductId).NotEmpty();
            l.RuleFor(x => x.BatchId).NotEmpty();
            l.RuleFor(x => x.UnitId).NotEmpty();
            l.RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("الكمية يجب أن تكون أكبر من صفر");
            l.RuleFor(x => x.UnitCost).GreaterThanOrEqualTo(0m).WithMessage("التكلفة لا يمكن أن تكون سالبة");
            l.RuleFor(x => x.Reason).MaximumLength(200);
        });
    }
}

public sealed class ListPurchaseReturnsHandler(PurchasingDbContext db)
{
    public async Task<PagedResult<PurchaseReturnListItemDto>> Handle(
        Guid? supplierId,
        string? status,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = from r in db.PurchaseReturns.AsNoTracking()
                    join s in db.Suppliers.AsNoTracking() on r.SupplierId equals s.Id
                    select new { r, s.Name };

        if (supplierId is { } sid && sid != Guid.Empty)
        {
            query = query.Where(x => x.r.SupplierId == sid);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(x => x.r.Status == status);
        }

        int total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.r.ReturnDate)
            .ThenByDescending(x => x.r.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new PurchaseReturnListItemDto(
                x.r.Id, x.r.BranchId, x.r.Number, x.r.SupplierId, x.Name,
                x.r.ReturnDate, x.r.Status, x.r.Settlement, x.r.Total, x.r.Lines.Count))
            .ToListAsync(ct);

        return new PagedResult<PurchaseReturnListItemDto>(items, total, page, pageSize);
    }
}

public sealed class GetPurchaseReturnHandler(PurchasingDbContext db, ICatalogLookup catalog)
{
    public async Task<Result<PurchaseReturnDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        var ret = await db.PurchaseReturns.AsNoTracking()
            .Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == id, ct);

        if (ret is null)
        {
            return Error.NotFound("purchasing.return_not_found", "مرتجع الشراء غير موجود");
        }

        string supplierName = await db.Suppliers.AsNoTracking()
            .Where(s => s.Id == ret.SupplierId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(ct) ?? "-";

        var products = await catalog.GetProductsByIdsAsync(ret.Lines.Select(l => l.ProductId).Distinct().ToList(), ct);
        var lines = ret.Lines.Select(l =>
        {
            products.TryGetValue(l.ProductId, out var p);
            var u = p?.Units.FirstOrDefault(x => x.Id == l.UnitId);
            return new PurchaseReturnLineDto(
                l.Id, l.ProductId, p?.NameAr ?? "-", p?.NameEn ?? "-",
                l.BatchId, l.UnitId, u?.Name ?? "-", l.UnitFactor,
                l.Qty, l.UnitCost, l.LineTotal, l.Reason);
        }).ToList();

        return new PurchaseReturnDetailDto(
            ret.Id, ret.BranchId, ret.Number, ret.SupplierId, supplierName,
            ret.OriginalInvoiceId, ret.ReturnDate, ret.Status, ret.Settlement,
            ret.Total, ret.PostedAt, ret.PostedBy, ret.Notes, lines);
    }
}

public sealed class CreatePurchaseReturnHandler(
    PurchasingDbContext db,
    IBranchDirectory branches,
    ICatalogLookup catalog,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<PurchaseReturnDetailDto>> Handle(CreatePurchaseReturnRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId)
        {
            return Error.Unauthorized("purchasing.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
        if (branch is null || !branch.IsActive)
        {
            return Error.NotFound("purchasing.branch_not_found", "الفرع غير موجود أو غير نشط");
        }

        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == request.SupplierId, ct);
        if (supplier is null)
        {
            return Error.NotFound("purchasing.supplier_not_found", "الموزع غير موجود");
        }

        var products = await catalog.GetProductsByIdsAsync(request.Lines.Select(l => l.ProductId).Distinct().ToList(), ct);
        var returnId = NewId.Next();
        var lines = new List<PurchaseReturnLine>(request.Lines.Count);
        var lineDtos = new List<PurchaseReturnLineDto>(request.Lines.Count);

        foreach (var l in request.Lines)
        {
            if (!products.TryGetValue(l.ProductId, out var p))
            {
                return Error.NotFound("purchasing.product_not_found", "أحد الأصناف غير موجود");
            }

            var unit = p.Units.FirstOrDefault(u => u.Id == l.UnitId);
            if (unit is null)
            {
                return Error.Validation("purchasing.invalid_unit", $"الوحدة غير صالحة للصنف {p.NameAr}");
            }

            decimal rawBase = l.Qty * unit.Factor;
            if (rawBase <= 0m || rawBase != decimal.Truncate(rawBase))
            {
                return Error.Validation("purchasing.non_integer_base_qty", $"الكمية للصنف {p.NameAr} يجب أن تعادل عددًا صحيحًا من أصغر وحدة");
            }

            decimal unitCost = decimal.Round(l.UnitCost, 4, MidpointRounding.AwayFromZero);
            decimal lineTotal = decimal.Round(l.Qty * unitCost, 2, MidpointRounding.AwayFromZero);
            string? reason = string.IsNullOrWhiteSpace(l.Reason) ? null : l.Reason.Trim();

            var entityLine = new PurchaseReturnLine
            {
                TenantId = tenantId,
                PurchaseReturnId = returnId,
                ProductId = p.Id,
                BatchId = l.BatchId,
                UnitId = unit.Id,
                UnitFactor = unit.Factor,
                Qty = decimal.Round(l.Qty, 3, MidpointRounding.AwayFromZero),
                UnitCost = unitCost,
                LineTotal = lineTotal,
                Reason = reason,
            };
            lines.Add(entityLine);
            lineDtos.Add(new PurchaseReturnLineDto(
                entityLine.Id, p.Id, p.NameAr, p.NameEn, l.BatchId,
                unit.Id, unit.Name, unit.Factor, entityLine.Qty, unitCost, lineTotal, reason));
        }

        var draft = new PurchaseReturn
        {
            Id = returnId,
            TenantId = tenantId,
            BranchId = branch.Id,
            Number = $"DRAFT-{NewId.Next().ToString("N")[..8].ToUpperInvariant()}",
            SupplierId = supplier.Id,
            OriginalInvoiceId = request.OriginalInvoiceId is { } oid && oid != Guid.Empty ? oid : null,
            ReturnDate = request.ReturnDate ?? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime),
            Status = PurchaseReturnStatus.Draft,
            Settlement = request.Settlement,
            Total = decimal.Round(lines.Sum(x => x.LineTotal), 2, MidpointRounding.AwayFromZero),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            Lines = lines,
        };

        db.PurchaseReturns.Add(draft);
        await db.SaveChangesAsync(ct);

        return new PurchaseReturnDetailDto(
            draft.Id, draft.BranchId, draft.Number, draft.SupplierId, supplier.Name,
            draft.OriginalInvoiceId, draft.ReturnDate, draft.Status, draft.Settlement,
            draft.Total, null, null, draft.Notes, lineDtos);
    }
}

public sealed class CancelPurchaseReturnHandler(PurchasingDbContext db)
{
    public async Task<Result> Handle(Guid id, CancellationToken ct)
    {
        var ret = await db.PurchaseReturns.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (ret is null)
        {
            return Error.NotFound("purchasing.return_not_found", "مرتجع الشراء غير موجود");
        }

        if (ret.Status != PurchaseReturnStatus.Draft)
        {
            return Error.Conflict("purchasing.return_not_draft", "لا يمكن إلغاء مرتجع تم ترحيله أو إلغاؤه بالفعل");
        }

        ret.Status = PurchaseReturnStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class PostPurchaseReturnHandler(
    PurchasingDbContext db,
    IBranchDirectory branches,
    IInventoryPoster inventory,
    ITreasuryService treasury,
    IDocumentNumberGenerator numbers,
    ISharedSqlSession sqlSession,
    ITenantContext context,
    TimeProvider clock,
    GetPurchaseReturnHandler getReturn)
{
    public async Task<Result<PurchaseReturnDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId || context.UserId is not { } userId)
        {
            return Error.Unauthorized("purchasing.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        var ret = await db.PurchaseReturns
            .Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == id, ct);

        if (ret is null)
        {
            return Error.NotFound("purchasing.return_not_found", "مرتجع الشراء غير موجود");
        }

        if (ret.Status != PurchaseReturnStatus.Draft)
        {
            return Error.Conflict("purchasing.return_already_posted", "هذا المرتجع مرحّل أو ملغي بالفعل");
        }

        if (ret.Lines.Count == 0)
        {
            return Error.Validation("purchasing.empty_lines", "المرتجع لا يحتوي على أصناف");
        }

        var branch = await branches.FindByIdAsync(ret.BranchId, ct);
        if (branch is null)
        {
            return Error.NotFound("purchasing.branch_not_found", "الفرع غير موجود");
        }

        OpenShiftInfo? openShift = null;
        if (ret.Settlement == PurchaseReturnSettlement.Cash)
        {
            openShift = await treasury.GetOpenShiftAsync(branch.Id, userId, ct);
            if (openShift is null)
            {
                return Error.Conflict("purchasing.no_open_shift", "يجب فتح وردية قبل استرداد قيمة المرتجع نقدًا");
            }
        }

        var now = clock.GetUtcNow();
        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        string number = await numbers.NextNumberAsync(branch.Id, DocumentTypes.PurchaseReturn, now, ct);

        var deductRes = await inventory.DeductPurchaseReturnAsync(
            new DeductPurchaseReturnCommand(
                branch.Id,
                ret.Id,
                number,
                now,
                branch.Settings.AllowNegativeStock,
                ret.Lines.Select(l => new DeductPurchaseReturnLineInput(
                    l.Id,
                    l.ProductId,
                    l.BatchId,
                    (int)(l.Qty * l.UnitFactor),
                    l.UnitFactor > 0 ? l.UnitCost / l.UnitFactor : l.UnitCost)).ToList()),
            ct);

        if (!deductRes.IsSuccess)
        {
            return deductRes.Error!;
        }

        ret.Number = number;
        ret.Status = PurchaseReturnStatus.Posted;
        ret.PostedAt = now;
        ret.PostedBy = userId;

        if (ret.Settlement == PurchaseReturnSettlement.CreditNote)
        {
            db.SupplierLedger.Add(new SupplierLedgerEntry
            {
                TenantId = tenantId,
                BranchId = branch.Id,
                SupplierId = ret.SupplierId,
                EntryType = SupplierLedgerEntryType.Return,
                Amount = -ret.Total,
                DocType = "purchase_return",
                DocId = ret.Id,
                OccurredAt = now,
                Note = number,
            });
        }

        await db.SaveChangesAsync(ct);

        if (ret.Settlement == PurchaseReturnSettlement.Cash && ret.Total > 0m && openShift is not null)
        {
            await treasury.RecordCashMovementsAsync(
                [
                    new RecordCashMovementInput(
                        branch.Id,
                        openShift.Id,
                        CashMovementTypes.PurchaseCash,
                        PaymentMethods.Cash,
                        ret.Total,
                        "purchase_return",
                        ret.Id,
                        now,
                        number),
                ],
                ct);
        }

        await tx.CommitAsync(ct);
        return await getReturn.Handle(ret.Id, ct);
    }
}
