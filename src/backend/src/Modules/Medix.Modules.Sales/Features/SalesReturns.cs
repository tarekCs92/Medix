using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Customers.Domain;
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
    decimal UnitCostBase,
    decimal PaidAmount,
    string? BatchNo,
    DateOnly? ExpiryDate,
    IReadOnlyList<ReturnUnitDto> Units,
    bool IsReturnable = true);

public sealed record ReturnUnitDto(Guid Id, string Name, int Factor);

/// <summary>
/// What can still be returned from an invoice. <c>PaidAmount</c> on each line is its share of the invoice total
/// (after discounts and rounding), so the screen can preview the exact refund. <c>UnpaidDelivery</c>: money the courier
/// has not brought yet; the goods can only be taken off it.
/// </summary>
public sealed record ReturnableInvoiceDto(
    Guid InvoiceId,
    string Number,
    Guid? CustomerId,
    DateTimeOffset IssuedAt,
    decimal Total,
    IReadOnlyList<ReturnableLineDto> Lines,
    string? CustomerName,
    decimal CustomerBalance,
    decimal RefundedTotal,
    decimal MaxCashRefund,
    string SuggestedRefundMethod,
    decimal UnpaidDelivery = 0m,
    int DaysSinceSale = 0,
    int ReturnDays = 0,
    bool IsLate = false);

public sealed record CreateSalesReturnLineRequest(
    Guid? OriginalLineId,
    Guid? ProductId,
    Guid? UnitId,
    decimal Qty,
    decimal? UnitPrice,
    bool Restock = true,
    int? QtyBase = null,
    Guid? BatchId = null);

public sealed record CreateSalesReturnRequest(
    Guid? BranchId,
    Guid? OriginalInvoiceId,
    Guid? CustomerId,
    string RefundMethod,
    string? Reason,
    IReadOnlyList<CreateSalesReturnLineRequest> Lines,
    Guid? ClientRequestId = null,
    ManagerApprovalInput? Approval = null);

public sealed record SalesReturnListItemDto(
    Guid Id,
    Guid BranchId,
    string Number,
    Guid? OriginalInvoiceId,
    Guid ShiftId,
    DateTimeOffset IssuedAt,
    decimal Total,
    string RefundMethod,
    int LineCount,
    string? OriginalInvoiceNumber = null,
    string? CustomerName = null);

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
    bool Restock,
    string? BatchNo = null,
    DateOnly? ExpiryDate = null);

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
    IReadOnlyList<SalesReturnLineDto> Lines,
    string? OriginalInvoiceNumber = null,
    string? CustomerName = null,
    string? CashierName = null);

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
            l.RuleFor(x => x.Qty).GreaterThan(0m).When(x => x.QtyBase is null).WithMessage("كمية المرتجع يجب أن تكون أكبر من صفر");
            l.RuleFor(x => x.QtyBase).GreaterThan(0).When(x => x.QtyBase is not null).WithMessage("كمية المرتجع يجب أن تكون أكبر من صفر");
            l.RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0m).When(x => x.UnitPrice.HasValue);
        });
    }
}

/// <summary>What one invoice was paid with and what was already given back, read once for both preview and posting.</summary>
internal sealed record InvoiceRefundState(
    IReadOnlyDictionary<Guid, int> ReturnedBaseByLine,
    IReadOnlyDictionary<Guid, decimal> PaidByLine,
    decimal CreditPart,
    decimal RefundedInCash,
    decimal RefundedToAccount,
    decimal OnDeliveryPart,
    decimal RefundedOnDelivery)
{
    /// <summary>What the courier still has to collect for the goods.</summary>
    public decimal UnpaidDelivery => Math.Max(0m, OnDeliveryPart - RefundedOnDelivery);

    public static async Task<InvoiceRefundState> LoadAsync(SalesDbContext db, SalesInvoice invoice, CancellationToken ct)
    {
        var lineIds = invoice.Lines.Select(l => l.Id).ToList();
        var returned = await db.SalesReturnLines.AsNoTracking()
            .Where(rl => rl.OriginalLineId != null && lineIds.Contains(rl.OriginalLineId.Value))
            .GroupBy(rl => rl.OriginalLineId!.Value)
            .Select(g => new { LineId = g.Key, QtyBase = g.Sum(x => x.QtyBase) })
            .ToDictionaryAsync(x => x.LineId, x => x.QtyBase, ct);

        var refunds = await db.SalesReturns.AsNoTracking()
            .Where(r => r.OriginalInvoiceId == invoice.Id)
            .GroupBy(r => r.RefundMethod)
            .Select(g => new { Method = g.Key, Total = g.Sum(x => x.Total) })
            .ToListAsync(ct);

        var unpaid = await db.Payments.AsNoTracking()
            .Where(p => p.InvoiceId == invoice.Id && (p.Method == PaymentMethods.Credit || p.Method == PaymentMethods.OnDelivery))
            .GroupBy(p => p.Method)
            .Select(g => new { Method = g.Key, Total = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.Method, x => x.Total, ct);
        decimal Refunded(string method) => refunds.Where(r => r.Method == method).Sum(r => r.Total);

        // The invoice total already carries every discount and the rounding; share it over the lines.
        var ordered = invoice.Lines.OrderBy(l => l.LineNo).ThenBy(l => l.Id).ToList();
        var shares = SalesCalculator.Allocate(invoice.Total, ordered.Select(l => l.LineTotal).ToList());

        return new InvoiceRefundState(
            returned,
            ordered.Select((l, i) => (l.Id, Share: shares[i])).ToDictionary(x => x.Id, x => x.Share),
            unpaid.GetValueOrDefault(PaymentMethods.Credit),
            Refunded(SalesRefundMethods.Cash) + Refunded(SalesRefundMethods.Card),
            Refunded(SalesRefundMethods.Credit),
            unpaid.GetValueOrDefault(PaymentMethods.OnDelivery),
            Refunded(SalesRefundMethods.OnDelivery));
    }

    public decimal MaxCashRefund(decimal invoiceTotal, decimal customerBalance) =>
        ReturnCalculator.MaxCashRefund(invoiceTotal - OnDeliveryPart, CreditPart, RefundedInCash, RefundedToAccount, customerBalance);

    /// <summary>
    /// Points to take back and to give back with this return, by the value of the returned goods. Goods are weighed at
    /// their price before discounts, because points can cover a whole invoice.
    /// </summary>
    public (int Earned, int Redeemed) LoyaltyShare(SalesInvoice invoice, IReadOnlyDictionary<Guid, int> returnedAfter)
    {
        decimal before = Fraction(invoice, ReturnedBaseByLine);
        decimal after = Fraction(invoice, returnedAfter);
        return (
            LoyaltyRules.ReturnShare(invoice.LoyaltyPointsEarned, before, after),
            LoyaltyRules.ReturnShare(invoice.LoyaltyPointsRedeemed, before, after));
    }

    private static decimal Fraction(SalesInvoice invoice, IReadOnlyDictionary<Guid, int> returned)
    {
        if (invoice.Lines.All(l => returned.GetValueOrDefault(l.Id) >= l.QtyBase))
        {
            return 1m;
        }

        decimal all = invoice.Lines.Sum(l => l.UnitPrice * l.QtyBase / l.UnitFactor);
        return all <= 0m ? 0m : invoice.Lines.Sum(l => l.UnitPrice * returned.GetValueOrDefault(l.Id) / l.UnitFactor) / all;
    }
}

public sealed class GetInvoiceReturnableLinesHandler(
    SalesDbContext db,
    ICatalogLookup catalog,
    IInventoryPoster inventory,
    ICustomerCreditService customers,
    IBranchDirectory branches,
    TimeProvider clock)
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

        var state = await InvoiceRefundState.LoadAsync(db, invoice, ct);
        var products = await catalog.GetProductsByIdsAsync(invoice.Lines.Select(l => l.ProductId).Distinct().ToList(), ct);
        var batches = await inventory.GetBatchInfoAsync(invoice.Lines.Select(l => l.BatchId).Distinct().ToList(), ct);
        var customer = invoice.CustomerId is { } customerId
            ? (await customers.GetByIdsAsync([customerId], ct)).GetValueOrDefault(customerId)
            : null;

        var lines = invoice.Lines.OrderBy(l => l.LineNo).ThenBy(l => l.Id).Select(l =>
        {
            products.TryGetValue(l.ProductId, out var p);
            batches.TryGetValue(l.BatchId, out var batch);
            var soldUnit = p?.Units.FirstOrDefault(x => x.Id == l.UnitId);
            int returned = state.ReturnedBaseByLine.GetValueOrDefault(l.Id, 0);
            var units = (p?.Units ?? [])
                .Where(u => u.Factor <= l.QtyBase)
                .OrderByDescending(u => u.Factor)
                .Select(u => new ReturnUnitDto(u.Id, u.Name, u.Factor))
                .ToList();
            return new ReturnableLineDto(
                l.Id, l.ProductId, p?.NameAr ?? "-", p?.NameEn ?? "-",
                l.BatchId, l.UnitId, soldUnit?.Name ?? "-", l.UnitFactor,
                l.QtyBase, returned, ReturnCalculator.CalculateReturnableBase(l.QtyBase, returned),
                l.UnitPrice, l.UnitCostBase, state.PaidByLine[l.Id], batch?.BatchNo, batch?.ExpiryDate, units,
                p?.IsReturnable ?? true);
        }).ToList();

        decimal balance = customer?.CurrentBalance ?? 0m;
        decimal maxCash = state.MaxCashRefund(invoice.Total, balance);
        string suggested = state.UnpaidDelivery > 0m ? SalesRefundMethods.OnDelivery
            : state.CreditPart > 0m && balance > 0m ? SalesRefundMethods.Credit
            : SalesRefundMethods.Cash;
        var now = clock.GetUtcNow();
        int returnDays = (await branches.FindByIdAsync(invoice.BranchId, ct))?.Settings.ReturnDays ?? 0;

        return new ReturnableInvoiceDto(
            invoice.Id, invoice.Number, invoice.CustomerId, invoice.IssuedAt, invoice.Total, lines,
            customer?.Name, balance, state.RefundedInCash + state.RefundedToAccount + state.RefundedOnDelivery, maxCash, suggested,
            state.UnpaidDelivery,
            ReturnPolicy.DaysSinceSale(invoice.IssuedAt, now),
            returnDays,
            state.UnpaidDelivery <= 0m && ReturnPolicy.IsLate(invoice.IssuedAt, now, returnDays));
    }
}

public sealed class CreateSalesReturnHandler(
    SalesDbContext db,
    IBranchDirectory branches,
    ICatalogLookup catalog,
    IInventoryPoster inventory,
    ITreasuryService treasury,
    ICustomerCreditService customerCredit,
    ILoyaltyService loyalty,
    IManagerApproval approvals,
    IActivityLog activity,
    IDocumentNumberGenerator numbers,
    ISharedSqlSession sqlSession,
    ITenantContext context,
    GetSalesReturnHandler getReturn,
    TimeProvider clock)
{
    private sealed record PreparedLine(
        Guid ReturnLineId,
        Guid? OriginalLineId,
        Guid ProductId,
        Guid? BatchId,
        Guid UnitId,
        int UnitFactor,
        int QtyBase,
        decimal LineTotal,
        decimal? UnitCostBase,
        decimal BatchSellPrice,
        int BatchPriceUnitFactor,
        bool Restock)
    {
        public decimal Qty => decimal.Round((decimal)QtyBase / UnitFactor, 3, MidpointRounding.AwayFromZero);
        public decimal UnitPrice => SalesCalculator.RoundMoney(LineTotal * UnitFactor / QtyBase);
    }

    public async Task<Result<SalesReturnDetailDto>> Handle(CreateSalesReturnRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId || context.UserId is not { } userId)
        {
            return Error.Unauthorized("sales.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        Guid? originalInvoiceId = request.OriginalInvoiceId is { } oid && oid != Guid.Empty ? oid : null;
        var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
        if (branch is null || !branch.IsActive)
        {
            return Error.NotFound("sales.branch_not_found", "الفرع غير موجود أو غير نشط");
        }

        if (await FindPostedAsync(request.ClientRequestId, ct) is { } alreadyPosted)
        {
            return await getReturn.Handle(alreadyPosted, ct);
        }

        var approval = await approvals.VerifyAsync(branch.Id, request.Approval, ct);
        if (!approval.IsSuccess)
        {
            return approval.Error!;
        }

        // One permission covers every return outside the rules: without an invoice, too late, or an item that must not come back.
        var approver = approval.Value;
        bool ownException = context.HasPermission(Permissions.SalesReturnNoInvoice);
        bool mayMakeException = ownException || approver?.HasPermission(Permissions.SalesReturnNoInvoice) == true;
        if (originalInvoiceId is null && !mayMakeException)
        {
            return Error.Forbidden("sales.return_no_invoice_forbidden", "لا تملك صلاحية مرتجع بيع بدون فاتورة");
        }

        var openShift = await treasury.GetOpenShiftAsync(branch.Id, userId, ct);
        if (openShift is null)
        {
            return Error.Conflict("sales.no_open_shift", "يجب فتح وردية قبل تسجيل مرتجع بيع");
        }

        var returnId = NewId.Next();
        var now = clock.GetUtcNow();
        Guid? customerId = request.CustomerId is { } rcid && rcid != Guid.Empty ? rcid : null;

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        // Taken first: it serializes returns of the branch, so "already returned" below cannot go stale.
        string number = await numbers.NextNumberAsync(branch.Id, DocumentTypes.SaleReturn, now, ct);
        if (await FindPostedAsync(request.ClientRequestId, ct) is { } postedMeanwhile)
        {
            await tx.RollbackAsync(ct);
            return await getReturn.Handle(postedMeanwhile, ct);
        }

        SalesInvoice? invoice = null;
        InvoiceRefundState? state = null;
        var breaches = new List<string>();
        Result<List<PreparedLine>> prepared;
        if (originalInvoiceId is { } invoiceId)
        {
            // The courier's money may be coming in right now on another screen.
            await sqlSession.AcquireLockAsync(SqlLockNames.Invoice(invoiceId), exclusive: true, ct);
            invoice = await db.SalesInvoices.AsNoTracking()
                .Include(i => i.Lines)
                .FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
            if (invoice is null)
            {
                return Error.NotFound("sales.invoice_not_found", "الفاتورة الأصلية غير موجودة");
            }

            if (invoice.BranchId != branch.Id)
            {
                return Error.Conflict("sales.return_other_branch", "الفاتورة دي من فرع تاني، سجّل المرتجع من نفس الفرع");
            }

            customerId ??= invoice.CustomerId;
            state = await InvoiceRefundState.LoadAsync(db, invoice, ct);
            prepared = PrepareFromInvoice(request, invoice, state);

            // Goods the customer never received are not a customer return: the policy does not apply.
            if (prepared.IsSuccess && state.UnpaidDelivery <= 0m)
            {
                breaches.AddRange(await FindBreachesAsync(prepared.Value!, invoice, branch.Settings, now, ct));
                if (breaches.Count > 0 && !mayMakeException)
                {
                    return Error.Forbidden("sales.return_policy", $"المرتجع ده محتاج موافقة المدير: {string.Join("، ", breaches)}");
                }
            }
        }
        else
        {
            prepared = await PrepareWithoutInvoiceAsync(request, branch, ct);
        }

        if (!prepared.IsSuccess)
        {
            return prepared.Error!;
        }

        var lines = prepared.Value!;
        decimal total = SalesCalculator.RoundMoney(lines.Sum(p => p.LineTotal));

        bool unpaidDelivery = state?.UnpaidDelivery > 0m;
        if (unpaidDelivery != (request.RefundMethod == SalesRefundMethods.OnDelivery))
        {
            return Error.Conflict(
                "sales.refund_unpaid_delivery",
                unpaidDelivery
                    ? "فلوس الطلب لسه مع المندوب، المرتجع هيتخصم من المبلغ المطلوب تحصيله بس"
                    : "الفاتورة دي مفيهاش مبلغ لسه مع المندوب، اختار طريقة رد تانية");
        }

        if (unpaidDelivery && total > state!.UnpaidDelivery)
        {
            return Error.Conflict("sales.refund_exceeds_paid", $"المبلغ الباقي مع المندوب {state.UnpaidDelivery:0.00} بس");
        }

        if (request.RefundMethod == SalesRefundMethods.Credit)
        {
            if (customerId is null)
            {
                return Error.Validation("sales.customer_required", "رد المبلغ على حساب العميل يتطلب تحديد العميل");
            }
        }
        else if (invoice is not null && state!.CreditPart > 0m)
        {
            decimal balance = invoice.CustomerId is { } debtorId
                ? (await customerCredit.GetByIdsAsync([debtorId], ct)).GetValueOrDefault(debtorId)?.CurrentBalance ?? 0m
                : 0m;
            decimal maxCash = state.MaxCashRefund(invoice.Total, balance);
            if (total > maxCash)
            {
                return Error.Conflict(
                    "sales.refund_exceeds_paid",
                    $"الفاتورة فيها جزء آجل لسه على العميل. أقصى مبلغ يترد نقدي {maxCash:0.00}، اختار الرد على حساب العميل");
            }
        }

        var restockRes = await inventory.RestockSaleReturnAsync(
            new RestockSaleReturnCommand(
                branch.Id,
                returnId,
                number,
                now,
                lines.Select(p => new RestockSaleReturnLineInput(
                    p.ReturnLineId,
                    p.ProductId,
                    p.BatchId,
                    p.QtyBase,
                    p.UnitCostBase,
                    p.BatchSellPrice,
                    p.BatchPriceUnitFactor,
                    p.Restock)).ToList()),
            ct);

        if (!restockRes.IsSuccess)
        {
            return restockRes.Error!;
        }

        var batchMap = restockRes.Value!;
        var batchInfo = await inventory.GetBatchInfoAsync(batchMap.Values.Distinct().ToList(), ct);

        db.SalesReturns.Add(new SalesReturn
        {
            Id = returnId,
            TenantId = tenantId,
            BranchId = branch.Id,
            Number = number,
            OriginalInvoiceId = originalInvoiceId,
            ShiftId = openShift.Id,
            CashierId = userId,
            CustomerId = customerId,
            IssuedAt = now,
            Total = total,
            RefundMethod = request.RefundMethod,
            Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
            ClientRequestId = request.ClientRequestId,
            Lines = lines.Select((p, i) => new SalesReturnLine
            {
                Id = p.ReturnLineId,
                LineNo = i + 1,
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
                UnitCostBase = p.UnitCostBase ?? batchInfo[batchMap[p.ReturnLineId]].UnitCostBase,
                Restock = p.Restock,
            }).ToList(),
        });
        bool nothingLeft = false;
        if (invoice is not null)
        {
            var returnedAfter = new Dictionary<Guid, int>(state!.ReturnedBaseByLine);
            foreach (var line in lines)
            {
                returnedAfter[line.OriginalLineId!.Value] = returnedAfter.GetValueOrDefault(line.OriginalLineId.Value) + line.QtyBase;
            }

            nothingLeft = invoice.Lines.All(l => returnedAfter.GetValueOrDefault(l.Id) >= l.QtyBase);
            if (nothingLeft
                && await db.DeliveryOrders.FirstOrDefaultAsync(
                    d => d.InvoiceId == invoice.Id && DeliveryStatus.Open.Contains(d.Status), ct) is { } order)
            {
                order.Status = DeliveryStatus.Returned;
                order.ClosedAt = now;
            }

            if (invoice.CustomerId is { } owner)
            {
                var (earned, redeemed) = state.LoyaltyShare(invoice, returnedAfter);
                await loyalty.RecordReturnAsync(
                    new LoyaltyReturnCommand(branch.Id, owner, returnId, number, now, earned, redeemed, total), ct);
            }
        }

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
                new CreditCustomerReturnCommand(branch.Id, customerId!.Value, total, "sale_return", returnId, now, number),
                ct);
            if (!creditRes.IsSuccess)
            {
                return creditRes.Error!;
            }
        }
        else if (total > 0m && request.RefundMethod != SalesRefundMethods.OnDelivery)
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

        string action = originalInvoiceId is null ? ActivityActions.SaleReturnNoInvoice
            : breaches.Count > 0 ? ActivityActions.SaleReturnOutsidePolicy
            : ActivityActions.SaleReturn;
        bool exception = action != ActivityActions.SaleReturn;
        string details = string.Join("، ", breaches
            .Prepend(invoice is null ? null : $"فاتورة {invoice.Number}")
            .Append(string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim())
            .Where(x => x is not null));
        await activity.RecordAsync(
            [new ActivityInput(branch.Id, action, total, "sale_return", returnId, number, details, exception && !ownException ? approver?.Id : null)],
            ct);

        await tx.CommitAsync(ct);
        return await getReturn.Handle(returnId, ct);
    }

    private async Task<IReadOnlyList<string>> FindBreachesAsync(
        IReadOnlyList<PreparedLine> lines, SalesInvoice invoice, BranchSettings settings, DateTimeOffset now, CancellationToken ct)
    {
        var breaches = new List<string>();
        if (ReturnPolicy.IsLate(invoice.IssuedAt, now, settings.ReturnDays))
        {
            breaches.Add($"عدّى {ReturnPolicy.DaysSinceSale(invoice.IssuedAt, now)} يوم والمسموح {settings.ReturnDays}");
        }

        var products = await catalog.GetProductsByIdsAsync(lines.Select(l => l.ProductId).Distinct().ToList(), ct);
        breaches.AddRange(products.Values.Where(p => !p.IsReturnable).Select(p => $"{p.NameAr} مبيرجعش"));
        return breaches;
    }

    private static Result<List<PreparedLine>> PrepareFromInvoice(
        CreateSalesReturnRequest request,
        SalesInvoice invoice,
        InvoiceRefundState state)
    {
        var lines = new List<PreparedLine>(request.Lines.Count);
        var returnedBase = new Dictionary<Guid, int>(state.ReturnedBaseByLine);

        foreach (var reqLine in request.Lines)
        {
            if (reqLine.OriginalLineId is not { } originalLineId)
            {
                return Error.Validation("sales.original_line_required", "يجب تحديد سطر الفاتورة الأصلية");
            }

            var original = invoice.Lines.FirstOrDefault(l => l.Id == originalLineId);
            if (original is null)
            {
                return Error.NotFound("sales.original_line_not_found", "سطر الفاتورة الأصلية غير موجود");
            }

            if (ToBaseQty(reqLine, original.UnitFactor) is not { } qtyBase)
            {
                return Error.Validation("sales.non_integer_base_qty", "كمية المرتجع يجب أن تعادل عددًا صحيحًا من أصغر وحدة");
            }

            int before = returnedBase.GetValueOrDefault(original.Id, 0);
            var qtyCheck = ReturnCalculator.ValidateReturnQty(original.QtyBase, before, qtyBase);
            if (!qtyCheck.IsSuccess)
            {
                return qtyCheck.Error!;
            }

            returnedBase[original.Id] = before + qtyBase;
            lines.Add(new PreparedLine(
                NewId.Next(),
                original.Id,
                original.ProductId,
                original.BatchId,
                original.UnitId,
                original.UnitFactor,
                qtyBase,
                ReturnCalculator.RefundFor(state.PaidByLine[original.Id], original.QtyBase, before, qtyBase),
                original.UnitCostBase,
                original.UnitPrice,
                original.UnitFactor,
                reqLine.Restock));
        }

        return lines;
    }

    private async Task<Result<List<PreparedLine>>> PrepareWithoutInvoiceAsync(
        CreateSalesReturnRequest request,
        BranchSummary branch,
        CancellationToken ct)
    {
        var productIds = request.Lines.Where(l => l.ProductId.HasValue).Select(l => l.ProductId!.Value).Distinct().ToList();
        if (productIds.Count == 0)
        {
            return Error.Validation("sales.product_required", "حدد الصنف والوحدة للمرتجع بدون فاتورة");
        }

        var products = await catalog.GetProductsByIdsAsync(productIds, ct);
        var stockMap = await inventory.GetPosStockAsync(branch.Id, productIds, branch.Settings.NearExpiryDays, ct);
        var lines = new List<PreparedLine>(request.Lines.Count);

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

            if (ToBaseQty(reqLine, unit.Factor) is not { } qtyBase)
            {
                return Error.Validation("sales.non_integer_base_qty", $"الكمية للصنف {prod.NameAr} يجب أن تعادل عددًا صحيحًا من أصغر وحدة");
            }

            stockMap.TryGetValue(pid, out var stock);
            decimal refPrice = stock?.FefoSellPrice ?? prod.OfficialPrice ?? 0m;
            int refFactor = stock?.FefoPriceUnitFactor ?? prod.PriceUnitFactor;
            decimal unitPrice = reqLine.UnitPrice is { } explicitPrice
                ? SalesCalculator.RoundMoney(explicitPrice)
                : SalesCalculator.ComputeUnitSellPrice(refPrice, refFactor, unit.Factor, branch.Settings.PriceRounding);

            lines.Add(new PreparedLine(
                NewId.Next(),
                null,
                pid,
                reqLine.BatchId,
                unit.Id,
                unit.Factor,
                qtyBase,
                SalesCalculator.RoundMoney(unitPrice * qtyBase / unit.Factor),
                null,
                refPrice > 0m ? refPrice : unitPrice,
                refPrice > 0m ? refFactor : unit.Factor,
                reqLine.Restock));
        }

        return lines;
    }

    /// <summary>Quantity in the smallest unit, or null when it is not a whole number of it.</summary>
    private static int? ToBaseQty(CreateSalesReturnLineRequest line, int unitFactor)
    {
        if (line.QtyBase is { } explicitBase)
        {
            return explicitBase > 0 ? explicitBase : null;
        }

        decimal raw = line.Qty * unitFactor;
        return raw > 0m && raw <= int.MaxValue && raw == decimal.Truncate(raw) ? (int)raw : null;
    }

    private async Task<Guid?> FindPostedAsync(Guid? clientRequestId, CancellationToken ct)
    {
        if (clientRequestId is not { } key || key == Guid.Empty)
        {
            return null;
        }

        return await db.SalesReturns.AsNoTracking()
            .Where(r => r.ClientRequestId == key)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(ct);
    }
}

public sealed class ListSalesReturnsHandler(SalesDbContext db, ICustomerCreditService customers)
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
            query = query.Where(r => r.Number.Contains(term)
                || db.SalesInvoices.Any(i => i.Id == r.OriginalInvoiceId && i.Number.Contains(term)));
        }

        int total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(r => r.IssuedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(r => new
            {
                Item = new SalesReturnListItemDto(
                    r.Id, r.BranchId, r.Number, r.OriginalInvoiceId, r.ShiftId,
                    r.IssuedAt, r.Total, r.RefundMethod, r.Lines.Count,
                    db.SalesInvoices.Where(i => i.Id == r.OriginalInvoiceId).Select(i => i.Number).FirstOrDefault(),
                    null),
                r.CustomerId,
            })
            .ToListAsync(ct);
        var names = await customers.GetByIdsAsync(
            items.Where(x => x.CustomerId.HasValue).Select(x => x.CustomerId!.Value).Distinct().ToList(), ct);

        return new PagedResult<SalesReturnListItemDto>(
            items.Select(x => x.CustomerId is { } cid ? x.Item with { CustomerName = names.GetValueOrDefault(cid)?.Name } : x.Item).ToList(),
            total, page, pageSize);
    }
}

public sealed class GetSalesReturnHandler(
    SalesDbContext db,
    ICatalogLookup catalog,
    IInventoryPoster inventory,
    ICustomerCreditService customers,
    IUserDirectory users)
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
        var batches = await inventory.GetBatchInfoAsync(ret.Lines.Select(l => l.BatchId).Distinct().ToList(), ct);
        var lines = ret.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            products.TryGetValue(l.ProductId, out var p);
            batches.TryGetValue(l.BatchId, out var batch);
            var u = p?.Units.FirstOrDefault(x => x.Id == l.UnitId);
            return new SalesReturnLineDto(
                l.Id, l.OriginalLineId, l.ProductId, p?.NameAr ?? "-", p?.NameEn ?? "-",
                l.BatchId, l.UnitId, u?.Name ?? "-", l.UnitFactor,
                l.Qty, l.QtyBase, l.UnitPrice, l.LineTotal, l.UnitCostBase, l.Restock, batch?.BatchNo, batch?.ExpiryDate);
        }).ToList();

        string? invoiceNumber = ret.OriginalInvoiceId is { } invoiceId
            ? await db.SalesInvoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => i.Number).FirstOrDefaultAsync(ct)
            : null;
        string? customerName = ret.CustomerId is { } customerId
            ? (await customers.GetByIdsAsync([customerId], ct)).GetValueOrDefault(customerId)?.Name
            : null;
        string? cashierName = (await users.GetUserFullNamesAsync([ret.CashierId], ct)).GetValueOrDefault(ret.CashierId);

        return new SalesReturnDetailDto(
            ret.Id, ret.BranchId, ret.Number, ret.OriginalInvoiceId, ret.ShiftId, ret.CashierId,
            ret.CustomerId, ret.IssuedAt, ret.Total, ret.RefundMethod, ret.Reason, lines,
            invoiceNumber, customerName, cashierName);
    }
}
