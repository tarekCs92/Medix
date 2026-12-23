using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Platform.Contracts;
using Medix.Modules.Sales.Contracts;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Infrastructure;
using Medix.Modules.Treasury.Contracts;
using Medix.Modules.Treasury.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Sales.Features;

public sealed record CreateSaleLineRequest(
    Guid ProductId,
    Guid UnitId,
    decimal Qty,
    decimal DiscountPercent = 0m,
    decimal? UnitPriceOverride = null,
    Guid? PreferredBatchId = null);

public sealed record CreateSalePaymentRequest(
    string Method,
    decimal Amount,
    string? Reference = null);

public sealed record CreateSaleRequest(
    Guid? BranchId,
    Guid? CustomerId,
    decimal InvoiceDiscountPercent,
    decimal InvoiceDiscountAmount,
    string? Notes,
    Guid? HeldCartId,
    IReadOnlyList<CreateSaleLineRequest> Lines,
    IReadOnlyList<CreateSalePaymentRequest> Payments,
    Guid? ClientRequestId = null,
    decimal? ExpectedTotal = null,
    int RedeemPoints = 0,
    CreateSaleDeliveryRequest? Delivery = null,
    ManagerApprovalInput? Approval = null);

public sealed record CreateSaleDeliveryRequest(
    string? ContactName,
    string Phone,
    string Address,
    decimal Fee,
    string? Notes = null,
    string? CourierName = null);

public sealed record SaleInvoiceLineDto(
    Guid Id,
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
    decimal DiscountAmount,
    decimal TaxRate,
    decimal TaxAmount,
    decimal LineTotal,
    decimal UnitCostBase,
    string? BatchNo = null,
    DateOnly? ExpiryDate = null);

public sealed record SalePaymentDto(
    Guid Id,
    string Method,
    decimal Amount,
    string? Reference);

public sealed record SaleInvoiceDetailDto(
    Guid Id,
    Guid BranchId,
    string Number,
    Guid ShiftId,
    Guid CashierId,
    Guid? CustomerId,
    string Source,
    DateTimeOffset IssuedAt,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal Rounding,
    decimal Total,
    decimal PaidTotal,
    decimal ChangeDue,
    string? Notes,
    int PrintedCount,
    IReadOnlyList<SaleInvoiceLineDto> Lines,
    IReadOnlyList<SalePaymentDto> Payments,
    ReceiptDto? Receipt,
    string? CustomerName = null,
    string? CashierName = null,
    decimal ReturnedTotal = 0m,
    int LoyaltyPointsEarned = 0,
    int LoyaltyPointsRedeemed = 0,
    decimal LoyaltyDiscount = 0m);

internal sealed class CreateSaleValidator : AbstractValidator<CreateSaleRequest>
{
    public CreateSaleValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithMessage("أضف صنفًا واحدًا على الأقل إلى الفاتورة");
        RuleFor(x => x.Payments).NotNull().WithMessage("أدخل طريقة دفع واحدة على الأقل");
        RuleFor(x => x.RedeemPoints).GreaterThanOrEqualTo(0).WithMessage("عدد النقاط غير صحيح");
        RuleFor(x => x.Delivery!).ChildRules(d =>
        {
            d.RuleFor(x => x.Phone).NotEmpty().WithMessage("اكتب موبايل التوصيل").MaximumLength(32);
            d.RuleFor(x => x.Address).NotEmpty().WithMessage("اكتب عنوان التوصيل").MaximumLength(300);
            d.RuleFor(x => x.ContactName).MaximumLength(120);
            d.RuleFor(x => x.CourierName).MaximumLength(100);
            d.RuleFor(x => x.Notes).MaximumLength(300);
            d.RuleFor(x => x.Fee).InclusiveBetween(0m, 100000m).WithMessage("رسوم التوصيل غير صحيحة");
        }).When(x => x.Delivery is not null);
        RuleFor(x => x.InvoiceDiscountPercent).InclusiveBetween(0m, 100m).WithMessage("نسبة الخصم يجب أن تكون بين 0 و 100");
        RuleFor(x => x.InvoiceDiscountAmount).GreaterThanOrEqualTo(0m).WithMessage("قيمة الخصم لا يمكن أن تكون سالبة");
        RuleFor(x => x.Notes).MaximumLength(500);

        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ProductId).NotEmpty();
            line.RuleFor(l => l.UnitId).NotEmpty();
            line.RuleFor(l => l.Qty).GreaterThan(0m).WithMessage("الكمية يجب أن تكون أكبر من صفر");
            line.RuleFor(l => l.DiscountPercent).InclusiveBetween(0m, 100m).WithMessage("نسبة خصم السطر غير صحيحة");
            line.RuleFor(l => l.UnitPriceOverride).GreaterThanOrEqualTo(0m).When(l => l.UnitPriceOverride.HasValue);
        });

        RuleForEach(x => x.Payments).ChildRules(p =>
        {
            p.RuleFor(x => x.Method)
                .Must(m => PaymentMethods.AllSaleMethods.Contains(m))
                .WithMessage("طريقة دفع غير مدعومة");
            p.RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("مبلغ الدفع يجب أن يكون أكبر من صفر");
            p.RuleFor(x => x.Reference).MaximumLength(100);
        });
    }
}

public sealed class CreateSaleHandler(
    SalesDbContext db,
    ITenantDirectory tenants,
    IBranchDirectory branches,
    ICatalogLookup catalog,
    IInventoryPoster inventory,
    ITreasuryService treasury,
    ICustomerCreditService customerCredit,
    ILoyaltyService loyalty,
    IRefillService refills,
    IManagerApproval approvals,
    IActivityLog activity,
    IDocumentNumberGenerator numbers,
    ISharedSqlSession sqlSession,
    ITenantContext context,
    ILicenceGuard licenceGuard,
    GetSaleInvoiceHandler getInvoice,
    TimeProvider clock)
{
    public async Task<Result<SaleInvoiceDetailDto>> Handle(CreateSaleRequest request, CancellationToken ct)
    {
        var licenceCheck = licenceGuard.EnsureWriteAllowed();
        if (!licenceCheck.IsSuccess)
        {
            return licenceCheck.Error!;
        }

        if (context.TenantId is not { } tenantId || context.UserId is not { } userId)
        {
            return Error.Unauthorized("sales.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
        if (branch is null || !branch.IsActive)
        {
            return Error.NotFound("sales.branch_not_found", "الفرع غير موجود أو غير نشط");
        }

        if (await FindPostedAsync(request.ClientRequestId, ct) is { } alreadyPosted)
        {
            return await getInvoice.Handle(alreadyPosted, ct);
        }

        bool hasCredit = request.Payments.Any(p => p.Method == PaymentMethods.Credit);
        if (hasCredit)
        {
            if (!context.HasPermission(Permissions.CustomersCredit))
            {
                return Error.Forbidden("sales.credit_forbidden", "لا تملك صلاحية البيع الآجل");
            }

            if (request.CustomerId is null || request.CustomerId == Guid.Empty)
            {
                return Error.Validation("sales.customer_required", "البيع الآجل يتطلب تحديد العميل");
            }
        }

        // Money with the courier needs an order to collect it on, and is all or nothing so the return rules stay simple.
        if (request.Payments.Any(p => p.Method == PaymentMethods.OnDelivery)
            && (request.Delivery is null || request.Payments.Count > 1))
        {
            return Error.Validation("sales.cod_needs_delivery", "الدفع عند التسليم لازم يبقى لطلب توصيل ولكل المبلغ");
        }

        if (request.Delivery is { } delivery
            && (string.IsNullOrWhiteSpace(delivery.Phone) || string.IsNullOrWhiteSpace(delivery.Address)))
        {
            return Error.Validation("sales.delivery_address", "اكتب موبايل وعنوان التوصيل");
        }

        Guid? customerId = request.CustomerId is { } requestedCustomer && requestedCustomer != Guid.Empty ? requestedCustomer : null;
        var settings = branch.Settings;
        if (request.RedeemPoints > 0)
        {
            if (customerId is null)
            {
                return Error.Validation("sales.loyalty_customer", "اختار العميل الأول علشان تستبدل نقاطه");
            }

            if (settings.LoyaltyPointValue <= 0m)
            {
                return Error.Conflict("sales.loyalty_off", "استبدال النقاط مش مفعّل في الفرع");
            }

            if (request.RedeemPoints < settings.LoyaltyMinRedeem)
            {
                return Error.Validation("sales.loyalty_minimum", $"أقل عدد نقط للاستبدال {settings.LoyaltyMinRedeem}");
            }
        }

        // Checked before the transaction: a wrong PIN must be counted even though nothing is posted.
        var approval = await approvals.VerifyAsync(branch.Id, request.Approval, ct);
        if (!approval.IsSuccess)
        {
            return approval.Error!;
        }

        var approver = approval.Value;
        bool mayOverridePrice = context.HasPermission(Permissions.SalesPriceOverride);
        bool hasPriceOverride = request.Lines.Any(l => l.UnitPriceOverride.HasValue);
        if (hasPriceOverride && !mayOverridePrice && approver?.HasPermission(Permissions.SalesPriceOverride) != true)
        {
            return Error.Forbidden("sales.price_override_forbidden", "لا تملك صلاحية تعديل سعر البيع");
        }

        decimal ownDiscountPct = SalesCalculator.MaxAllowedDiscountPercent(
            context.IsOwner,
            context.HasPermission(Permissions.SalesDiscount),
            mayOverridePrice,
            settings.MaxCashierDiscountPercent);
        decimal maxDiscountPct = approver is null
            ? ownDiscountPct
            : Math.Max(ownDiscountPct, SalesCalculator.MaxAllowedDiscountPercent(
                approver.IsOwner,
                approver.HasPermission(Permissions.SalesDiscount),
                approver.HasPermission(Permissions.SalesPriceOverride),
                settings.MaxCashierDiscountPercent));

        bool anyDiscount = request.InvoiceDiscountPercent > 0m
            || request.InvoiceDiscountAmount > 0m
            || request.Lines.Any(l => l.DiscountPercent > 0m);

        if (anyDiscount && maxDiscountPct <= 0m)
        {
            return Error.Forbidden("sales.discount_forbidden", "لا تملك صلاحية إعطاء خصم");
        }

        // Preload tenant, shift, and catalog info before opening the shared SQL transaction.
        var tenantInfo = await tenants.FindByIdAsync(tenantId, ct);
        var openShift = await treasury.GetOpenShiftAsync(branch.Id, userId, ct);
        if (openShift is null)
        {
            return Error.Conflict("sales.no_open_shift", "يجب فتح وردية قبل إتمام عملية البيع");
        }

        var productIds = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);

        var preparedLines = new List<(Guid RequestLineId, CreateSaleLineRequest Req, ProductCatalogInfo Product, ProductUnitInfo Unit, int QtyBase)>(request.Lines.Count);
        foreach (var line in request.Lines)
        {
            if (!products.TryGetValue(line.ProductId, out var product) || !product.IsActive)
            {
                return Error.NotFound("sales.product_not_found", "أحد الأصناف غير موجود أو موقوف");
            }

            var unit = product.Units.FirstOrDefault(u => u.Id == line.UnitId);
            if (unit is null || !unit.IsSellable)
            {
                return Error.Validation("sales.invalid_unit", $"الوحدة غير متاحة للبيع للصنف {product.NameAr}");
            }

            decimal rawBase = line.Qty * unit.Factor;
            if (rawBase <= 0m || rawBase != decimal.Truncate(rawBase))
            {
                return Error.Validation("sales.non_integer_base_qty", $"الكمية للصنف {product.NameAr} يجب أن تعادل عددًا صحيحًا من أصغر وحدة");
            }

            preparedLines.Add((NewId.Next(), line, product, unit, (int)rawBase));
        }

        var now = clock.GetUtcNow();
        var businessDate = CairoTime.Today(now);
        var invoiceId = NewId.Next();

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        string invoiceNumber = await numbers.NextNumberAsync(branch.Id, DocumentTypes.Sale, now, ct);

        // The number sequence serializes sales of the branch, so a twin request is visible by now.
        if (await FindPostedAsync(request.ClientRequestId, ct) is { } postedMeanwhile)
        {
            await tx.RollbackAsync(ct);
            return await getInvoice.Handle(postedMeanwhile, ct);
        }

        var deductResult = await inventory.DeductForSaleAsync(
            new DeductSaleCommand(
                branch.Id,
                invoiceId,
                invoiceNumber,
                now,
                businessDate,
                branch.Settings.AllowNegativeStock,
                preparedLines.Select(p => new DeductSaleLineInput(p.RequestLineId, p.Product.Id, p.QtyBase, p.Req.PreferredBatchId)).ToList()),
            ct);

        if (!deductResult.IsSuccess)
        {
            return deductResult.Error!;
        }

        var allocatedByReq = deductResult.Value!
            .GroupBy(a => a.RequestLineId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var invoiceLines = new List<SalesInvoiceLine>();
        var receiptLines = new List<ReceiptLineDto>();
        decimal subtotal = 0m;
        decimal lineDiscountTotal = 0m;
        decimal taxTotal = 0m;
        decimal priceCut = 0m;
        var priceChanges = new List<string>();

        foreach (var item in preparedLines)
        {
            var allocs = allocatedByReq[item.RequestLineId];
            foreach (var alloc in allocs)
            {
                decimal unitQty = (decimal)alloc.QtyBase / item.Unit.Factor;
                decimal listPrice = SalesCalculator.ComputeUnitSellPrice(
                    alloc.SellPrice, alloc.PriceUnitFactor, item.Unit.Factor, settings.PriceRounding);
                decimal unitSellPrice = item.Req.UnitPriceOverride is { } ovr ? SalesCalculator.RoundMoney(ovr) : listPrice;
                if (unitSellPrice != listPrice)
                {
                    priceCut += (listPrice - unitSellPrice) * unitQty;
                    priceChanges.Add($"{item.Product.NameAr}: {listPrice:0.00} ← {unitSellPrice:0.00}");
                }

                decimal gross = SalesCalculator.RoundMoney(unitQty * unitSellPrice);
                if (item.Req.DiscountPercent > maxDiscountPct)
                {
                    return Error.Forbidden("sales.discount_limit_exceeded", $"نسبة الخصم المسموحة لك هي {maxDiscountPct:0.##}% كحد أقصى");
                }

                decimal discount = SalesCalculator.RoundMoney(gross * item.Req.DiscountPercent / 100m);
                decimal netAfterLineDisc = SalesCalculator.RoundMoney(gross - discount);
                decimal taxAmount = SalesCalculator.RoundMoney(netAfterLineDisc * item.Product.TaxRate / 100m);
                decimal lineTotal = SalesCalculator.RoundMoney(netAfterLineDisc + taxAmount);

                subtotal += gross;
                lineDiscountTotal += discount;
                taxTotal += taxAmount;

                invoiceLines.Add(new SalesInvoiceLine
                {
                    InvoiceId = invoiceId,
                    LineNo = invoiceLines.Count + 1,
                    TenantId = tenantId,
                    ProductId = item.Product.Id,
                    BatchId = alloc.BatchId,
                    UnitId = item.Unit.Id,
                    UnitFactor = item.Unit.Factor,
                    Qty = decimal.Round(unitQty, 3, MidpointRounding.AwayFromZero),
                    QtyBase = alloc.QtyBase,
                    UnitPrice = unitSellPrice,
                    DiscountAmount = discount,
                    TaxRate = item.Product.TaxRate,
                    TaxAmount = taxAmount,
                    LineTotal = lineTotal,
                    UnitCostBase = alloc.UnitCostBase,
                });

                receiptLines.Add(new ReceiptLineDto(
                    item.Product.NameAr,
                    item.Product.NameEn,
                    item.Unit.Name,
                    decimal.Round(unitQty, 3, MidpointRounding.AwayFromZero),
                    unitSellPrice,
                    discount,
                    gross,
                    alloc.ExpiryDate,
                    alloc.BatchNo));
            }
        }

        subtotal = SalesCalculator.RoundMoney(subtotal);
        decimal afterLineDisc = SalesCalculator.RoundMoney(subtotal - lineDiscountTotal);
        decimal invDiscount = request.InvoiceDiscountAmount > 0m
            ? SalesCalculator.RoundMoney(request.InvoiceDiscountAmount)
            : SalesCalculator.RoundMoney(afterLineDisc * request.InvoiceDiscountPercent / 100m);

        if (invDiscount > afterLineDisc)
        {
            return Error.Validation("sales.discount_too_high", "الخصم لا يمكن أن يتجاوز قيمة الفاتورة");
        }

        decimal loyaltyDiscount = LoyaltyRules.ValueOf(request.RedeemPoints, settings.LoyaltyPointValue);
        if (loyaltyDiscount > afterLineDisc - invDiscount)
        {
            return Error.Validation("sales.loyalty_too_high", "قيمة النقاط أكبر من قيمة الفاتورة، قلل عدد النقاط");
        }

        // Invoice-level discounts are spread on the lines, so each line holds what the customer really paid for it.
        var discountShares = SalesCalculator.Allocate(
            invDiscount + loyaltyDiscount,
            invoiceLines.Select(l => l.LineTotal - l.TaxAmount).ToList());
        for (int i = 0; i < invoiceLines.Count; i++)
        {
            invoiceLines[i].DiscountAmount += discountShares[i];
            invoiceLines[i].LineTotal -= discountShares[i];
        }

        decimal totalDiscount = SalesCalculator.RoundMoney(lineDiscountTotal + invDiscount);
        decimal effectiveDiscountPct = subtotal > 0m ? (totalDiscount / subtotal) * 100m : 0m;
        if (effectiveDiscountPct > maxDiscountPct + 0.01m)
        {
            return Error.Forbidden("sales.discount_limit_exceeded", $"إجمالي الخصم ({effectiveDiscountPct:0.##}%) يتجاوز الحد المسموح ({maxDiscountPct:0.##}%)");
        }

        decimal largestDiscountPct = Math.Max(effectiveDiscountPct - 0.01m, request.Lines.Max(l => l.DiscountPercent));
        bool discountApproved = largestDiscountPct > ownDiscountPct;

        // Points were earned earlier, so they do not count against the cashier's discount limit.
        decimal rawTotal = SalesCalculator.RoundMoney(subtotal - totalDiscount - loyaltyDiscount + taxTotal);
        var (roundedTotal, roundingDelta) = SalesCalculator.RoundTotal(rawTotal, branch.Settings.PriceRounding);

        if (request.ExpectedTotal is { } expected && SalesCalculator.RoundMoney(expected) != roundedTotal)
        {
            return Error.Conflict(
                "sales.total_changed",
                $"سعر أو رصيد صنف في السلة اتغير. الإجمالي الصحيح {roundedTotal:0.00} بدل {expected:0.00}، راجع السلة وأكد مرة ثانية");
        }

        var payCalc = SalesCalculator.CalculatePayments(
            roundedTotal,
            request.Payments.Select(p => (p.Method, p.Amount)).ToList());

        if (!payCalc.Succeeded)
        {
            return Error.Validation(payCalc.ErrorCode ?? "sales.payment_error", payCalc.ErrorMessage ?? "خطأ في الدفع");
        }

        // Credit earns nothing: the points would be spent before the debt is paid.
        decimal paidNow = roundedTotal - request.Payments.Where(p => p.Method == PaymentMethods.Credit).Sum(p => p.Amount);
        int earnedPoints = customerId is null ? 0 : LoyaltyRules.Earned(paidNow, settings.LoyaltyEarnPer);

        var invoice = new SalesInvoice
        {
            Id = invoiceId,
            TenantId = tenantId,
            BranchId = branch.Id,
            Number = invoiceNumber,
            ShiftId = openShift.Id,
            CashierId = userId,
            CustomerId = customerId,
            Source = SaleSources.Pos,
            IssuedAt = now,
            Subtotal = subtotal,
            DiscountTotal = totalDiscount + loyaltyDiscount,
            TaxTotal = SalesCalculator.RoundMoney(taxTotal),
            Rounding = roundingDelta,
            Total = roundedTotal,
            PaidTotal = payCalc.PaidTotal,
            ChangeDue = payCalc.ChangeDue,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            PrintedCount = 0,
            LoyaltyPointsEarned = earnedPoints,
            LoyaltyPointsRedeemed = request.RedeemPoints,
            LoyaltyDiscount = loyaltyDiscount,
            ClientRequestId = request.ClientRequestId,
            Lines = invoiceLines,
        };

        var payments = new List<SalePayment>(request.Payments.Count);
        var cashMovements = new List<RecordCashMovementInput>();

        decimal remainingChange = payCalc.ChangeDue;
        foreach (var p in request.Payments)
        {
            decimal amt = SalesCalculator.RoundMoney(p.Amount);
            payments.Add(new SalePayment
            {
                TenantId = tenantId,
                BranchId = branch.Id,
                InvoiceId = invoiceId,
                Method = p.Method,
                Amount = amt,
                Reference = string.IsNullOrWhiteSpace(p.Reference) ? null : p.Reference.Trim(),
                ShiftId = openShift.Id,
            });

            if (p.Method == PaymentMethods.Cash)
            {
                decimal changeUsed = Math.Min(amt, remainingChange);
                decimal net = SalesCalculator.RoundMoney(amt - changeUsed);
                remainingChange = SalesCalculator.RoundMoney(remainingChange - changeUsed);
                if (net > 0m)
                {
                    cashMovements.Add(new RecordCashMovementInput(
                        branch.Id, openShift.Id, CashMovementTypes.Sale, PaymentMethods.Cash,
                        net, "sale", invoiceId, now, invoiceNumber));
                }
            }
            else if (p.Method is PaymentMethods.Card or PaymentMethods.Wallet)
            {
                cashMovements.Add(new RecordCashMovementInput(
                    branch.Id, openShift.Id, CashMovementTypes.Sale, p.Method,
                    amt, "sale", invoiceId, now, invoiceNumber));
            }
        }

        invoice.Payments = payments;
        db.SalesInvoices.Add(invoice);

        DeliveryOrder? order = null;
        if (request.Delivery is { } to)
        {
            order = new DeliveryOrder
            {
                BranchId = branch.Id,
                InvoiceId = invoiceId,
                CustomerId = customerId,
                ContactName = Clean(to.ContactName),
                Phone = to.Phone.Trim(),
                Address = to.Address.Trim(),
                CourierName = Clean(to.CourierName),
                DeliveryFee = SalesCalculator.RoundMoney(to.Fee),
                Notes = Clean(to.Notes),
            };
            db.DeliveryOrders.Add(order);
        }

        if (request.HeldCartId is { } heldId && heldId != Guid.Empty)
        {
            var held = await db.HeldCarts.FirstOrDefaultAsync(h => h.Id == heldId, ct);
            if (held is not null)
            {
                db.HeldCarts.Remove(held);
            }
        }

        await db.SaveChangesAsync(ct);

        decimal creditTotal = payments
            .Where(p => p.Method == PaymentMethods.Credit)
            .Sum(p => p.Amount);

        if (creditTotal > 0m)
        {
            var creditResult = await customerCredit.ChargeSaleCreditAsync(
                new ChargeCustomerCreditCommand(
                    branch.Id,
                    invoice.CustomerId!.Value,
                    creditTotal,
                    "sale",
                    invoiceId,
                    now,
                    invoiceNumber),
                ct);

            if (!creditResult.IsSuccess)
            {
                return creditResult.Error!;
            }
        }

        int? pointsBalance = null;
        if (customerId is { } buyer)
        {
            var points = await loyalty.RecordSaleAsync(
                new LoyaltySaleCommand(
                    branch.Id, buyer, invoiceId, invoiceNumber, now, earnedPoints, paidNow, request.RedeemPoints, loyaltyDiscount),
                ct);
            if (!points.IsSuccess)
            {
                return points.Error!;
            }

            if (settings.LoyaltyEarnPer > 0m)
            {
                pointsBalance = (await loyalty.GetBalancesAsync(branch.Id, [buyer], ct)).GetValueOrDefault(buyer);
            }

            await refills.MarkDispensedAsync(
                branch.Id, buyer, preparedLines.Select(p => new DispensedItem(p.Product.Id, p.QtyBase)).ToList(), now, ct);
        }

        await treasury.RecordCashMovementsAsync(cashMovements, ct);

        var log = new List<ActivityInput>();
        if (totalDiscount > 0m)
        {
            log.Add(new ActivityInput(
                branch.Id, ActivityActions.SaleDiscount, totalDiscount, "sale", invoiceId, invoiceNumber,
                $"خصم {effectiveDiscountPct:0.##}% من {subtotal:0.00}", discountApproved ? approver?.Id : null));
        }

        if (priceChanges.Count > 0)
        {
            log.Add(new ActivityInput(
                branch.Id, ActivityActions.SalePriceOverride, priceCut, "sale", invoiceId, invoiceNumber,
                string.Join("، ", priceChanges), mayOverridePrice ? null : approver?.Id));
        }

        await activity.RecordAsync(log, ct);
        await tx.CommitAsync(ct);

        string cashierName = context.FullName ?? "";
        var receipt = new ReceiptDto(
            invoice.Id,
            invoice.Number,
            invoice.IssuedAt,
            tenantInfo?.NameAr ?? "",
            tenantInfo?.NameEn,
            branch.Name,
            branch.Code,
            branch.Address,
            branch.Phone,
            cashierName,
            receiptLines,
            invoice.Subtotal,
            invoice.DiscountTotal,
            invoice.TaxTotal,
            invoice.Rounding,
            invoice.Total,
            invoice.PaidTotal,
            invoice.ChangeDue,
            payments.Select(p => new ReceiptPaymentDto(p.Method, p.Amount, p.Reference)).ToList(),
            branch.Settings.ReceiptHeader,
            branch.Settings.ReceiptFooter,
            invoice.Notes,
            invoice.PrintedCount,
            null,
            earnedPoints,
            request.RedeemPoints,
            loyaltyDiscount,
            pointsBalance,
            order is null
                ? null
                : new ReceiptDeliveryDto(
                    order.ContactName, order.Phone, order.Address, order.DeliveryFee,
                    order.DeliveryFee + payments.Where(p => p.Method == PaymentMethods.OnDelivery).Sum(p => p.Amount),
                    order.CourierName, order.Notes));

        var lineDtos = invoice.Lines.Select((l, i) => new SaleInvoiceLineDto(
            l.Id, l.ProductId, receiptLines[i].ProductNameAr, receiptLines[i].ProductNameEn,
            l.BatchId, l.UnitId, receiptLines[i].UnitName, l.UnitFactor,
            l.Qty, l.QtyBase, l.UnitPrice, l.DiscountAmount, l.TaxRate, l.TaxAmount, l.LineTotal, l.UnitCostBase)).ToList();

        var paymentDtos = payments.Select(p => new SalePaymentDto(p.Id, p.Method, p.Amount, p.Reference)).ToList();

        return new SaleInvoiceDetailDto(
            invoice.Id, invoice.BranchId, invoice.Number, invoice.ShiftId, invoice.CashierId,
            invoice.CustomerId, invoice.Source, invoice.IssuedAt, invoice.Subtotal, invoice.DiscountTotal,
            invoice.TaxTotal, invoice.Rounding, invoice.Total, invoice.PaidTotal, invoice.ChangeDue,
            invoice.Notes, invoice.PrintedCount, lineDtos, paymentDtos, receipt,
            LoyaltyPointsEarned: earnedPoints, LoyaltyPointsRedeemed: request.RedeemPoints, LoyaltyDiscount: loyaltyDiscount);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<Guid?> FindPostedAsync(Guid? clientRequestId, CancellationToken ct)
    {
        if (clientRequestId is not { } key || key == Guid.Empty)
        {
            return null;
        }

        return await db.SalesInvoices.AsNoTracking()
            .Where(i => i.ClientRequestId == key)
            .Select(i => (Guid?)i.Id)
            .FirstOrDefaultAsync(ct);
    }
}
