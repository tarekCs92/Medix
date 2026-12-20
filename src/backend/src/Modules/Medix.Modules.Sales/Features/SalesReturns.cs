using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Infrastructure;
using Medix.Modules.Treasury.Contracts;
using Medix.Modules.Treasury.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Sales.Features;

public sealed record ReturnableLineDto(
    Guid OriginalLineId,
    Guid ProductId,
    string ProductNameAr,
    string ProductNameEn,
    Guid BatchId,
    Guid UnitId,
    string UnitName,
    int UnitFactor,
    int OriginalQtyBase,
    int ReturnedQtyBase,
    int RemainingQtyBase,
    decimal UnitPrice,
    decimal UnitCostBase);

public sealed record ReturnableInvoiceDto(
    Guid InvoiceId,
    string Number,
    Guid? CustomerId,
    DateTimeOffset IssuedAt,
    decimal Total,
    IReadOnlyList<ReturnableLineDto> Lines);

public sealed record CreateSalesReturnLineRequest(
    Guid? OriginalLineId,
    Guid? ProductId,
    Guid? UnitId,
    decimal Qty,
    decimal? UnitPrice,
    bool Restock = true);

public sealed record CreateSalesReturnRequest(
    Guid? BranchId,
    Guid? OriginalInvoiceId,
    Guid? CustomerId,
    string RefundMethod,
    string? Reason,
    IReadOnlyList<CreateSalesReturnLineRequest> Lines);

public sealed record SalesReturnListItemDto(
    Guid Id,
    Guid BranchId,
    string Number,
    Guid? OriginalInvoiceId,
    Guid ShiftId,
    DateTimeOffset IssuedAt,
    decimal Total,
    string RefundMethod,
    int LineCount);

public sealed record SalesReturnLineDto(
    Guid Id,
    Guid? OriginalLineId,
    Guid ProductId,
    string ProductNameAr,
    string ProductNameEn,
    Guid BatchId,
    Guid UnitId,
    string UnitName,
    int UnitFactor,
    decimal Qty,
    int QtyBase,
    decimal UnitPrice,
    decimal LineTotal,
    decimal UnitCostBase,
    bool Restock);

public sealed record SalesReturnDetailDto(
    Guid Id,
    Guid BranchId,
    string Number,
    Guid? OriginalInvoiceId,
    Guid ShiftId,
    Guid CashierId,
    Guid? CustomerId,
    DateTimeOffset IssuedAt,
    decimal Total,
    string RefundMethod,
    string? Reason,
    IReadOnlyList<SalesReturnLineDto> Lines);

internal sealed class CreateSalesReturnValidator : AbstractValidator<CreateSalesReturnRequest>
{
    public CreateSalesReturnValidator()
    {
        RuleFor(x => x.RefundMethod)
            .Must(m => SalesRefundMethods.All.Contains(m))
            .WithMessage("طريقة رد المبلغ غير مدعومة");
        RuleFor(x => x.Reason).MaximumLength(500);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("أضف صنفًا واحدًا على الأقل للمرتجع");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("كمية المرتجع يجب أن تكون أكبر من صفر");
            l.RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0m).When(x => x.UnitPrice.HasValue);
        });
    }
}

public sealed class GetInvoiceReturnableLinesHandler(
    SalesDbContext db,
    ICatalogLookup catalog)
{
    public async Task<Result<ReturnableInvoiceDto>> Handle(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await db.SalesInvoices.AsNoTracking()
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId, ct);

        if (invoice is null)
        {
            return Error.NotFound("sales.invoice_not_found", "الفاتورة غير موجودة");
        }

        var lineIds = invoice.Lines.Select(l => l.Id).ToList();
        var returnedByLine = await db.SalesReturnLines.AsNoTracking()
            .Where(rl => rl.OriginalLineId != null && lineIds.Contains(rl.OriginalLineId.Value))
            .GroupBy(rl => rl.OriginalLineId!.Value)
            .Select(g => new { LineId = g.Key, QtyBase = g.Sum(x => x.QtyBase) })
            .ToDictionaryAsync(x => x.LineId, x => x.QtyBase, ct);

        var productIds = invoice.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);

        var lines = invoice.Lines.Select(l =>
        {
            products.TryGetValue(l.ProductId, out var p);
            var u = p?.Units.FirstOrDefault(x => x.Id == l.UnitId);
            int returned = returnedByLine.GetValueOrDefault(l.Id, 0);
            int remaining = ReturnCalculator.CalculateReturnableBase(l.QtyBase, returned);
            return new ReturnableLineDto(
                l.Id, l.ProductId, p?.NameAr ?? "-", p?.NameEn ?? "-",
                l.BatchId, l.UnitId, u?.Name ?? "-", l.UnitFactor,
                l.QtyBase, returned, remaining, l.UnitPrice, l.UnitCostBase);
        }).ToList();

        return new ReturnableInvoiceDto(invoice.Id, invoice.Number, invoice.CustomerId, invoice.IssuedAt, invoice.Total, lines);
    }
}

public sealed class CreateSalesReturnHandler(
    SalesDbContext db,
    IBranchDirectory branches,
    ICatalogLookup catalog,
    IInventoryPoster inventory,
    ITreasuryService treasury,
    ICustomerCreditService customerCredit,
    IDocumentNumberGenerator numbers,
    ISharedSqlSession sqlSession,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<Result<SalesReturnDetailDto>> Handle(CreateSalesReturnRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId || context.UserId is not { } userId)
        {
            return Error.Unauthorized("sales.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        bool hasOriginalInvoice = request.OriginalInvoiceId is { } checkOrig && checkOrig != Guid.Empty;
        if (!hasOriginalInvoice && !context.HasPermission(Permissions.SalesReturnNoInvoice))
        {
            return Error.Forbidden("sales.return_no_invoice_forbidden", "لا تملك صلاحية مرتجع بيع بدون فاتورة");
        }

        var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
        if (branch is null || !branch.IsActive)
        {
            return Error.NotFound("sales.branch_not_found", "الفرع غير موجود أو غير نشط");
        }

        var openShift = await treasury.GetOpenShiftAsync(branch.Id, userId, ct);
        if (openShift is null)
        {
            return Error.Conflict("sales.no_open_shift", "يجب فتح وردية قبل تسجيل مرتجع بيع");
        }

        var returnId = NewId.Next();
        var now = clock.GetUtcNow();
        Guid? effectiveCustomerId = request.CustomerId is { } rcid && rcid != Guid.Empty ? rcid : null;

        var prepared = new List<(
            Guid ReturnLineId,
            Guid? OriginalLineId,
            Guid ProductId,
            string NameAr,
            string NameEn,
            Guid? BatchId,
            Guid UnitId,
            string UnitName,
            int UnitFactor,
            decimal Qty,
            int QtyBase,
            decimal UnitPrice,
            decimal LineTotal,
            decimal UnitCostBase,
            decimal SellPriceForBatch,
            int PriceUnitFactor,
            bool Restock)>();

        if (request.OriginalInvoiceId is { } origId && origId != Guid.Empty)
        {
            var origInvoice = await db.SalesInvoices.AsNoTracking()
                .Include(i => i.Lines)
                .FirstOrDefaultAsync(i => i.Id == origId, ct);

            if (origInvoice is null)
            {
                return Error.NotFound("sales.invoice_not_found", "الفاتورة الأصلية غير موجودة");
            }

            effectiveCustomerId ??= origInvoice.CustomerId;

            var origLineIds = origInvoice.Lines.Select(l => l.Id).ToList();
            var returnedMap = await db.SalesReturnLines.AsNoTracking()
                .Where(rl => rl.OriginalLineId != null && origLineIds.Contains(rl.OriginalLineId.Value))
                .GroupBy(rl => rl.OriginalLineId!.Value)
                .Select(g => new { LineId = g.Key, QtyBase = g.Sum(x => x.QtyBase) })
                .ToDictionaryAsync(x => x.LineId, x => x.QtyBase, ct);

            var products = await catalog.GetProductsByIdsAsync(origInvoice.Lines.Select(l => l.ProductId).Distinct().ToList(), ct);
            var runningRequested = new Dictionary<Guid, int>();

            foreach (var reqLine in request.Lines)
            {
                if (reqLine.OriginalLineId is not { } olid)
                {
                    return Error.Validation("sales.original_line_required", "يجب تحديد سطر الفاتورة الأصلية");
                }

                var origLine = origInvoice.Lines.FirstOrDefault(l => l.Id == olid);
                if (origLine is null)
                {
                    return Error.NotFound("sales.original_line_not_found", "سطر الفاتورة الأصلية غير موجود");
                }

                decimal rawBase = reqLine.Qty * origLine.UnitFactor;
                if (rawBase <= 0m || rawBase != decimal.Truncate(rawBase))
                {
                    return Error.Validation("sales.non_integer_base_qty", "كمية المرتجع يجب أن تعادل عددًا صحيحًا من أصغر وحدة");
                }

                int qtyBase = (int)rawBase;
                int prevReturned = returnedMap.GetValueOrDefault(origLine.Id, 0) + runningRequested.GetValueOrDefault(origLine.Id, 0);
                var qtyCheck = ReturnCalculator.ValidateReturnQty(origLine.QtyBase, prevReturned, qtyBase);
                if (!qtyCheck.IsSuccess)
                {
                    return qtyCheck.Error!;
                }

                runningRequested[origLine.Id] = runningRequested.GetValueOrDefault(origLine.Id, 0) + qtyBase;

                products.TryGetValue(origLine.ProductId, out var prod);
                var unit = prod?.Units.FirstOrDefault(u => u.Id == origLine.UnitId);

                decimal effectiveUnitPrice = origLine.Qty > 0m
                    ? SalesCalculator.RoundMoney(origLine.LineTotal / origLine.Qty)
                    : origLine.UnitPrice;
                decimal lineTotal = SalesCalculator.RoundMoney(reqLine.Qty * effectiveUnitPrice);

                prepared.Add((
                    NewId.Next(),
                    origLine.Id,
                    origLine.ProductId,
                    prod?.NameAr ?? "-",
                    prod?.NameEn ?? "-",
                    origLine.BatchId,
                    origLine.UnitId,
                    unit?.Name ?? "-",
                    origLine.UnitFactor,
                    decimal.Round(reqLine.Qty, 3, MidpointRounding.AwayFromZero),
                    qtyBase,
                    effectiveUnitPrice,
                    lineTotal,
                    origLine.UnitCostBase,
                    origLine.UnitPrice,
                    origLine.UnitFactor,
                    reqLine.Restock));
            }
        }
        else
        {
            var prodIds = request.Lines.Where(l => l.ProductId.HasValue).Select(l => l.ProductId!.Value).Distinct().ToList();
            if (prodIds.Count == 0)
            {
                return Error.Validation("sales.product_required", "حدد الصنف والوحدة للمرتجع بدون فاتورة");
            }

            var products = await catalog.GetProductsByIdsAsync(prodIds, ct);
            var stockMap = await inventory.GetPosStockAsync(branch.Id, prodIds, branch.Settings.NearExpiryDays, ct);

            foreach (var reqLine in request.Lines)
            {
                if (reqLine.ProductId is not { } pid || !products.TryGetValue(pid, out var prod))
                {
                    return Error.NotFound("sales.product_not_found", "أحد الأصناف غير موجود");
                }

                var unit = prod.Units.FirstOrDefault(u => u.Id == reqLine.UnitId)
                           ?? prod.Units.FirstOrDefault(u => u.Id == prod.PriceUnitId)
                           ?? prod.Units.FirstOrDefault();

                if (unit is null)
                {
                    return Error.Validation("sales.invalid_unit", $"الوحدة غير صالحة للصنف {prod.NameAr}");
                }

                decimal rawBase = reqLine.Qty * unit.Factor;
                if (rawBase <= 0m || rawBase != decimal.Truncate(rawBase))
                {
                    return Error.Validation("sales.non_integer_base_qty", $"الكمية للصنف {prod.NameAr} يجب أن تعادل عددًا صحيحًا من أصغر وحدة");
                }

                stockMap.TryGetValue(pid, out var stock);
                decimal refPrice = stock?.FefoSellPrice ?? prod.OfficialPrice ?? 0m;
                int refFactor = stock?.FefoPriceUnitFactor ?? prod.PriceUnitFactor;
                decimal unitPrice = reqLine.UnitPrice is { } explicitPrice
                    ? SalesCalculator.RoundMoney(explicitPrice)
                    : SalesCalculator.ComputeUnitSellPrice(refPrice, refFactor, unit.Factor, branch.Settings.PriceRounding);
                decimal lineTotal = SalesCalculator.RoundMoney(reqLine.Qty * unitPrice);

                prepared.Add((
                    NewId.Next(),
                    null,
                    pid,
                    prod.NameAr,
                    prod.NameEn,
                    null,
                    unit.Id,
                    unit.Name,
                    unit.Factor,
                    decimal.Round(reqLine.Qty, 3, MidpointRounding.AwayFromZero),
                    (int)rawBase,
                    unitPrice,
                    lineTotal,
                    0m,
                    refPrice > 0m ? refPrice : unitPrice,
                    refFactor,
                    reqLine.Restock));
            }
        }

        if (request.RefundMethod == SalesRefundMethods.Credit && effectiveCustomerId is null)
        {
            return Error.Validation("sales.customer_required", "رد المبلغ على حساب العميل يتطلب تحديد العميل");
        }

        decimal total = SalesCalculator.RoundMoney(prepared.Sum(p => p.LineTotal));

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        string number = await numbers.NextNumberAsync(branch.Id, DocumentTypes.SaleReturn, now, ct);

        var restockRes = await inventory.RestockSaleReturnAsync(
            new RestockSaleReturnCommand(
                branch.Id,
                returnId,
                number,
                now,
                prepared.Select(p => new RestockSaleReturnLineInput(
                    p.ReturnLineId,
                    p.ProductId,
                    p.BatchId,
                    p.QtyBase,
                    p.UnitCostBase,
                    p.SellPriceForBatch,
                    p.PriceUnitFactor,
                    p.Restock)).ToList()),
            ct);

        if (!restockRes.IsSuccess)
        {
            return restockRes.Error!;
        }

        var batchMap = restockRes.Value!;
        var entity = new SalesReturn
        {
            Id = returnId,
            TenantId = tenantId,
            BranchId = branch.Id,
            Number = number,
            OriginalInvoiceId = request.OriginalInvoiceId is { } oi && oi != Guid.Empty ? oi : null,
            ShiftId = openShift.Id,
            CashierId = userId,
            CustomerId = effectiveCustomerId,
            IssuedAt = now,
            Total = total,
            RefundMethod = request.RefundMethod,
            Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
            Lines = prepared.Select(p => new SalesReturnLine
            {
                Id = p.ReturnLineId,
                TenantId = tenantId,
                ReturnId = returnId,
                OriginalLineId = p.OriginalLineId,
                ProductId = p.ProductId,
                BatchId = batchMap[p.ReturnLineId],
                UnitId = p.UnitId,
                UnitFactor = p.UnitFactor,
                Qty = p.Qty,
                QtyBase = p.QtyBase,
                UnitPrice = p.UnitPrice,
                LineTotal = p.LineTotal,
                UnitCostBase = p.UnitCostBase,
                Restock = p.Restock,
            }).ToList(),
        };

        db.SalesReturns.Add(entity);
        db.Payments.Add(new SalePayment
        {
            TenantId = tenantId,
            BranchId = branch.Id,
            ReturnId = returnId,
            Method = request.RefundMethod,
            Amount = -total,
            ShiftId = openShift.Id,
        });

        await db.SaveChangesAsync(ct);

        if (request.RefundMethod == SalesRefundMethods.Credit)
        {
            var creditRes = await customerCredit.CreditSaleReturnAsync(
                new CreditCustomerReturnCommand(branch.Id, effectiveCustomerId!.Value, total, "sale_return", returnId, now, number),
                ct);
            if (!creditRes.IsSuccess)
            {
                return creditRes.Error!;
            }
        }
        else if (total > 0m)
        {
            await treasury.RecordCashMovementsAsync(
                [
                    new RecordCashMovementInput(
                        branch.Id,
                        openShift.Id,
                        CashMovementTypes.SaleReturn,
                        request.RefundMethod,
                        -total,
                        "sale_return",
                        returnId,
                        now,
                        number),
                ],
                ct);
        }

        await tx.CommitAsync(ct);

        var lineDtos = prepared.Select(p => new SalesReturnLineDto(
            p.ReturnLineId, p.OriginalLineId, p.ProductId, p.NameAr, p.NameEn,
            batchMap[p.ReturnLineId], p.UnitId, p.UnitName, p.UnitFactor,
            p.Qty, p.QtyBase, p.UnitPrice, p.LineTotal, p.UnitCostBase, p.Restock)).ToList();

        return new SalesReturnDetailDto(
            entity.Id, entity.BranchId, entity.Number, entity.OriginalInvoiceId,
            entity.ShiftId, entity.CashierId, entity.CustomerId,
            entity.IssuedAt, entity.Total, entity.RefundMethod, entity.Reason, lineDtos);
    }
}

public sealed class ListSalesReturnsHandler(SalesDbContext db)
{
    public async Task<PagedResult<SalesReturnListItemDto>> Handle(
        Guid? branchId,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = db.SalesReturns.AsNoTracking();
        if (branchId is { } bid && bid != Guid.Empty)
        {
            query = query.Where(r => r.BranchId == bid);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            query = query.Where(r => r.Number.Contains(term));
        }

        int total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(r => r.IssuedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(r => new SalesReturnListItemDto(
                r.Id, r.BranchId, r.Number, r.OriginalInvoiceId, r.ShiftId,
                r.IssuedAt, r.Total, r.RefundMethod, r.Lines.Count))
            .ToListAsync(ct);

        return new PagedResult<SalesReturnListItemDto>(items, total, page, pageSize);
    }
}

public sealed class GetSalesReturnHandler(SalesDbContext db, ICatalogLookup catalog)
{
    public async Task<Result<SalesReturnDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        var ret = await db.SalesReturns.AsNoTracking()
            .Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == id, ct);

        if (ret is null)
        {
            return Error.NotFound("sales.return_not_found", "المرتجع غير موجود");
        }

        var products = await catalog.GetProductsByIdsAsync(ret.Lines.Select(l => l.ProductId).Distinct().ToList(), ct);
        var lines = ret.Lines.Select(l =>
        {
            products.TryGetValue(l.ProductId, out var p);
            var u = p?.Units.FirstOrDefault(x => x.Id == l.UnitId);
            return new SalesReturnLineDto(
                l.Id, l.OriginalLineId, l.ProductId, p?.NameAr ?? "-", p?.NameEn ?? "-",
                l.BatchId, l.UnitId, u?.Name ?? "-", l.UnitFactor,
                l.Qty, l.QtyBase, l.UnitPrice, l.LineTotal, l.UnitCostBase, l.Restock);
        }).ToList();

        return new SalesReturnDetailDto(
            ret.Id, ret.BranchId, ret.Number, ret.OriginalInvoiceId, ret.ShiftId, ret.CashierId,
            ret.CustomerId, ret.IssuedAt, ret.Total, ret.RefundMethod, ret.Reason, lines);
    }
}
