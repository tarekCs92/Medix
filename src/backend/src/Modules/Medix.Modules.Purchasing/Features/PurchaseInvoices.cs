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

public sealed record PurchaseInvoiceLineInput(
    Guid ProductId,
    Guid UnitId,
    decimal Qty,
    decimal BonusQty,
    decimal UnitCost,
    decimal DiscountPct,
    decimal DiscountAmount,
    decimal TaxRate,
    string? BatchNo,
    DateOnly? ExpiryDate,
    decimal SellPrice);

public sealed record SavePurchaseInvoiceRequest(
    Guid? BranchId,
    Guid SupplierId,
    string? SupplierInvoiceNo,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    string PaymentType,
    decimal InvoiceDiscount,
    decimal PaidAmount,
    string? Notes,
    IReadOnlyList<PurchaseInvoiceLineInput> Lines,
    Guid? PurchaseOrderId = null);

public sealed record PurchaseInvoiceListItemDto(
    Guid Id,
    string Number,
    Guid BranchId,
    Guid SupplierId,
    string SupplierName,
    string? SupplierInvoiceNo,
    DateOnly InvoiceDate,
    string Status,
    string PaymentType,
    decimal Total,
    decimal PaidAmount,
    int LinesCount);

public sealed record PurchaseInvoiceLineDto(
    Guid Id,
    int LineNo,
    Guid ProductId,
    string ProductCode,
    string ProductNameAr,
    Guid UnitId,
    string UnitName,
    int UnitFactor,
    decimal Qty,
    decimal BonusQty,
    decimal UnitCost,
    decimal DiscountPct,
    decimal DiscountAmount,
    decimal TaxRate,
    decimal LineTotal,
    string BatchNo,
    DateOnly? ExpiryDate,
    decimal SellPrice,
    Guid? BatchId);

public sealed record PurchaseInvoiceDetailDto(
    Guid Id,
    string Number,
    Guid BranchId,
    Guid SupplierId,
    string SupplierName,
    string? SupplierInvoiceNo,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    string Status,
    string PaymentType,
    decimal Subtotal,
    decimal LinesDiscount,
    decimal InvoiceDiscount,
    decimal TaxTotal,
    decimal Total,
    decimal PaidAmount,
    DateTimeOffset? PostedAt,
    string? Notes,
    IReadOnlyList<PurchaseInvoiceLineDto> Lines,
    Guid? PurchaseOrderId = null,
    string? PurchaseOrderNumber = null)
{
    /// <summary>Set by posting: cash was paid but no shift was open, so no drawer shows it.</summary>
    public bool CashOutsideShift { get; init; }
}

public sealed class SavePurchaseInvoiceValidator : AbstractValidator<SavePurchaseInvoiceRequest>
{
    public SavePurchaseInvoiceValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty().WithMessage("اختار الموزع");
        RuleFor(x => x.PaymentType).Must(p => PurchasePaymentType.All.Contains(p))
            .WithMessage("طريقة الدفع غير صحيحة");
        RuleFor(x => x.InvoiceDiscount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.PaidAmount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.SupplierInvoiceNo).MaximumLength(64);
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("لازم تضيف صنف واحد على الأقل للفاتورة");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ProductId).NotEmpty();
            line.RuleFor(l => l.UnitId).NotEmpty();
            line.RuleFor(l => l.Qty).GreaterThan(0).When(l => l.BonusQty <= 0)
                .WithMessage("الكمية لازم تكون أكبر من صفر");
            line.RuleFor(l => l.Qty).GreaterThanOrEqualTo(0);
            line.RuleFor(l => l.BonusQty).GreaterThanOrEqualTo(0);
            line.RuleFor(l => l.UnitCost).GreaterThanOrEqualTo(0);
            line.RuleFor(l => l.DiscountPct).InclusiveBetween(0, 100);
            line.RuleFor(l => l.DiscountAmount).GreaterThanOrEqualTo(0);
            line.RuleFor(l => l.TaxRate).InclusiveBetween(0, 100);
            line.RuleFor(l => l.SellPrice).GreaterThanOrEqualTo(0);
            line.RuleFor(l => l.BatchNo).MaximumLength(64);
        });
    }
}

public sealed class ListPurchaseInvoicesHandler(PurchasingDbContext db)
{
    public async Task<PagedResult<PurchaseInvoiceListItemDto>> Handle(
        Guid? supplierId,
        string? status,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.PurchaseInvoices.AsNoTracking();

        if (supplierId is { } sid && sid != Guid.Empty)
        {
            query = query.Where(i => i.SupplierId == sid);
        }

        if (!string.IsNullOrWhiteSpace(status) && PurchaseInvoiceStatus.All.Contains(status))
        {
            query = query.Where(i => i.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            query = query.Where(i => i.Number.Contains(term)
                || (i.SupplierInvoiceNo != null && i.SupplierInvoiceNo.Contains(term)));
        }

        int total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(i => i.InvoiceDate)
            .ThenByDescending(i => i.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(i => new PurchaseInvoiceListItemDto(
                i.Id,
                i.Number,
                i.BranchId,
                i.SupplierId,
                db.Suppliers.Where(s => s.Id == i.SupplierId).Select(s => s.Name).FirstOrDefault() ?? "",
                i.SupplierInvoiceNo,
                i.InvoiceDate,
                i.Status,
                i.PaymentType,
                i.Total,
                i.PaidAmount,
                i.Lines.Count))
            .ToListAsync(ct);

        return new PagedResult<PurchaseInvoiceListItemDto>(items, total, page, pageSize);
    }
}

public sealed class GetPurchaseInvoiceHandler(PurchasingDbContext db, ICatalogLookup catalog)
{
    public async Task<Result<PurchaseInvoiceDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        var invoice = await db.PurchaseInvoices.AsNoTracking()
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == id, ct);

        if (invoice is null)
        {
            return Error.NotFound("purchasing.invoice_not_found", "فاتورة الشراء غير موجودة");
        }

        return await PurchaseInvoiceBuilder.ToDetailAsync(db, catalog, invoice, ct);
    }
}

internal static class PurchaseInvoiceBuilder
{
    public static async Task<PurchaseInvoiceDetailDto> ToDetailAsync(
        PurchasingDbContext db,
        ICatalogLookup catalog,
        PurchaseInvoice invoice,
        CancellationToken ct)
    {
        string supplierName = await db.Suppliers.AsNoTracking()
            .Where(s => s.Id == invoice.SupplierId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(ct) ?? "";

        string? orderNumber = invoice.PurchaseOrderId is { } orderId
            ? await db.PurchaseOrders.AsNoTracking().Where(o => o.Id == orderId).Select(o => o.Number).FirstOrDefaultAsync(ct)
            : null;

        var productIds = invoice.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);

        var lines = invoice.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            products.TryGetValue(l.ProductId, out var prod);
            var unit = prod?.Units.FirstOrDefault(u => u.Id == l.UnitId);
            return new PurchaseInvoiceLineDto(
                l.Id, l.LineNo, l.ProductId, prod?.Code ?? "", prod?.NameAr ?? prod?.NameEn ?? "",
                l.UnitId, unit?.Name ?? "", l.UnitFactor, l.Qty, l.BonusQty, l.UnitCost,
                l.DiscountPct, l.DiscountAmount, l.TaxRate, l.LineTotal, l.BatchNo, l.ExpiryDate,
                l.SellPrice, l.BatchId);
        }).ToList();

        return new PurchaseInvoiceDetailDto(
            invoice.Id, invoice.Number, invoice.BranchId, invoice.SupplierId, supplierName,
            invoice.SupplierInvoiceNo, invoice.InvoiceDate, invoice.DueDate, invoice.Status,
            invoice.PaymentType, invoice.Subtotal, invoice.LinesDiscount, invoice.InvoiceDiscount,
            invoice.TaxTotal, invoice.Total, invoice.PaidAmount, invoice.PostedAt, invoice.Notes, lines,
            invoice.PurchaseOrderId, orderNumber);
    }

    /// <summary>Checks that need the database: supplier, repeated supplier invoice number, linked order.</summary>
    public static async Task<Error?> CheckHeaderAsync(
        PurchasingDbContext db, Guid branchId, Guid? invoiceId, SavePurchaseInvoiceRequest request, CancellationToken ct)
    {
        if (!await db.Suppliers.AnyAsync(s => s.Id == request.SupplierId, ct))
        {
            return Error.Validation("purchasing.supplier_not_found", "الموزع غير موجود");
        }

        if (await FindDuplicateAsync(db, invoiceId, request.SupplierId, request.SupplierInvoiceNo, ct) is { } duplicate)
        {
            return duplicate;
        }

        if (request.PurchaseOrderId is { } orderId)
        {
            var order = await db.PurchaseOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, ct);
            if (order is null || order.BranchId != branchId || order.SupplierId != request.SupplierId)
            {
                return Error.Validation("purchasing.order_mismatch", "أمر الشراء مش تبع الموزع أو الفرع ده");
            }

            if (!order.IsOpen)
            {
                return Error.Conflict("purchasing.order_not_open", $"أمر الشراء {order.Number} اتقفل أو اتستلم بالكامل");
            }
        }

        return null;
    }

    /// <summary>The same supplier invoice entered twice doubles both the stock and the debt.</summary>
    public static async Task<Error?> FindDuplicateAsync(
        PurchasingDbContext db, Guid? invoiceId, Guid supplierId, string? supplierInvoiceNo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(supplierInvoiceNo))
        {
            return null;
        }

        string number = supplierInvoiceNo.Trim();
        string? existing = await db.PurchaseInvoices.AsNoTracking()
            .Where(i => i.SupplierId == supplierId && i.SupplierInvoiceNo == number
                && i.Status != PurchaseInvoiceStatus.Cancelled && i.Id != invoiceId)
            .Select(i => i.Number)
            .FirstOrDefaultAsync(ct);
        return existing is null
            ? null
            : Error.Conflict("purchasing.duplicate_supplier_invoice", $"فاتورة الموزع رقم {number} متسجلة قبل كده برقم {existing}");
    }

    public static async Task<Result<(PurchaseInvoice Invoice, IReadOnlyDictionary<Guid, ProductCatalogInfo> Products)>>
        BuildLinesAsync(
            PurchaseInvoice invoice,
            SavePurchaseInvoiceRequest request,
            ICatalogLookup catalog,
            CancellationToken ct)
    {
        var productIds = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);

        var calcInputs = new List<PurchaseLineCalcInput>(request.Lines.Count);
        var builtLines = new List<PurchaseInvoiceLine>(request.Lines.Count);

        for (int i = 0; i < request.Lines.Count; i++)
        {
            var input = request.Lines[i];
            if (!products.TryGetValue(input.ProductId, out var prod))
            {
                return Error.Validation("purchasing.invalid_product", $"الصنف في السطر {i + 1} غير موجود");
            }

            var unit = prod.Units.FirstOrDefault(u => u.Id == input.UnitId);
            if (unit is null)
            {
                return Error.Validation("purchasing.invalid_unit", $"الوحدة في السطر {i + 1} مش تبع الصنف ({prod.NameAr})");
            }

            if (prod.TrackExpiry && input.ExpiryDate is null)
            {
                return Error.Validation("purchasing.expiry_required", $"تاريخ الصلاحية مطلوب للصنف ({prod.NameAr}) في السطر {i + 1}");
            }

            if (input.ExpiryDate is { } expiry && expiry < request.InvoiceDate)
            {
                return Error.Validation(
                    "purchasing.expired_on_receipt",
                    $"صلاحية الصنف ({prod.NameAr}) في السطر {i + 1} منتهية قبل تاريخ الفاتورة");
            }

            decimal totalBaseDecimal = (input.Qty + input.BonusQty) * unit.Factor;
            if (totalBaseDecimal <= 0 || totalBaseDecimal != decimal.Truncate(totalBaseDecimal))
            {
                return Error.Validation(
                    "purchasing.invalid_base_qty",
                    $"إجمالي الكمية بالوحدة الأساسية للصنف ({prod.NameAr}) في السطر {i + 1} لازم يكون رقم صحيح أكبر من صفر");
            }

            calcInputs.Add(new PurchaseLineCalcInput(
                input.Qty, input.BonusQty, unit.Factor, input.UnitCost,
                input.DiscountPct, input.DiscountAmount, input.TaxRate));

            builtLines.Add(new PurchaseInvoiceLine
            {
                BranchId = invoice.BranchId,
                PurchaseInvoiceId = invoice.Id,
                LineNo = i + 1,
                ProductId = input.ProductId,
                UnitId = input.UnitId,
                UnitFactor = unit.Factor,
                Qty = input.Qty,
                BonusQty = input.BonusQty,
                UnitCost = input.UnitCost,
                DiscountPct = input.DiscountPct,
                DiscountAmount = input.DiscountAmount,
                TaxRate = input.TaxRate,
                BatchNo = string.IsNullOrWhiteSpace(input.BatchNo) ? "-" : input.BatchNo.Trim().ToUpperInvariant(),
                ExpiryDate = input.ExpiryDate,
                SellPrice = PurchaseCalculator.RoundMoney(input.SellPrice),
            });
        }

        var calc = PurchaseCalculator.Calculate(calcInputs, request.InvoiceDiscount);
        for (int i = 0; i < builtLines.Count; i++)
        {
            builtLines[i].LineTotal = calc.Lines[i].LineTotal;
        }

        decimal paid = request.PaymentType == PurchasePaymentType.Cash
            ? calc.Total
            : Math.Clamp(PurchaseCalculator.RoundMoney(request.PaidAmount), 0m, calc.Total);

        invoice.SupplierId = request.SupplierId;
        invoice.PurchaseOrderId = request.PurchaseOrderId;
        invoice.SupplierInvoiceNo = string.IsNullOrWhiteSpace(request.SupplierInvoiceNo) ? null : request.SupplierInvoiceNo.Trim();
        invoice.InvoiceDate = request.InvoiceDate;
        invoice.DueDate = request.DueDate;
        invoice.PaymentType = request.PaymentType;
        invoice.Subtotal = calc.Subtotal;
        invoice.LinesDiscount = calc.LinesDiscount;
        invoice.InvoiceDiscount = calc.InvoiceDiscount;
        invoice.TaxTotal = calc.TaxTotal;
        invoice.Total = calc.Total;
        invoice.PaidAmount = paid;
        invoice.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        invoice.Lines = builtLines;

        return (invoice, products);
    }
}

public sealed class CreatePurchaseInvoiceHandler(
    PurchasingDbContext db,
    IBranchDirectory branches,
    ICatalogLookup catalog,
    ILicenceGuard licenceGuard)
{
    public async Task<Result<PurchaseInvoiceDetailDto>> Handle(SavePurchaseInvoiceRequest request, CancellationToken ct)
    {
        var licenceCheck = licenceGuard.EnsureWriteAllowed();
        if (!licenceCheck.IsSuccess)
        {
            return licenceCheck.Error!;
        }

        var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
        if (branch is null)
        {
            return Error.Validation("purchasing.no_branch", "الفرع غير موجود");
        }

        if (await PurchaseInvoiceBuilder.CheckHeaderAsync(db, branch.Id, null, request, ct) is { } headerError)
        {
            return headerError;
        }

        var invoice = new PurchaseInvoice
        {
            BranchId = branch.Id,
            Number = $"DRAFT-{NewId.Next().ToString("N")[..10].ToUpperInvariant()}",
            Status = PurchaseInvoiceStatus.Draft,
        };

        var built = await PurchaseInvoiceBuilder.BuildLinesAsync(invoice, request, catalog, ct);
        if (!built.IsSuccess)
        {
            return built.Error!;
        }

        db.PurchaseInvoices.Add(invoice);
        await db.SaveChangesAsync(ct);

        return await PurchaseInvoiceBuilder.ToDetailAsync(db, catalog, invoice, ct);
    }
}

public sealed class UpdatePurchaseInvoiceHandler(
    PurchasingDbContext db,
    ICatalogLookup catalog,
    ILicenceGuard licenceGuard)
{
    public async Task<Result<PurchaseInvoiceDetailDto>> Handle(
        Guid id,
        SavePurchaseInvoiceRequest request,
        CancellationToken ct)
    {
        var licenceCheck = licenceGuard.EnsureWriteAllowed();
        if (!licenceCheck.IsSuccess)
        {
            return licenceCheck.Error!;
        }

        var invoice = await db.PurchaseInvoices
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == id, ct);

        if (invoice is null)
        {
            return Error.NotFound("purchasing.invoice_not_found", "فاتورة الشراء غير موجودة");
        }

        if (invoice.Status != PurchaseInvoiceStatus.Draft)
        {
            return Error.Conflict("purchasing.invoice_immutable", "الفاتورة المرحّلة أو الملغاة غير قابلة للتعديل");
        }

        if (await PurchaseInvoiceBuilder.CheckHeaderAsync(db, invoice.BranchId, invoice.Id, request, ct) is { } headerError)
        {
            return headerError;
        }

        foreach (var oldLine in invoice.Lines.ToList())
        {
            db.PurchaseInvoiceLines.Remove(oldLine);
        }

        invoice.Lines.Clear();

        var built = await PurchaseInvoiceBuilder.BuildLinesAsync(invoice, request, catalog, ct);
        if (!built.IsSuccess)
        {
            return built.Error!;
        }

        await db.SaveChangesAsync(ct);
        return await PurchaseInvoiceBuilder.ToDetailAsync(db, catalog, invoice, ct);
    }
}

public sealed class CancelPurchaseInvoiceHandler(PurchasingDbContext db)
{
    public async Task<Result> Handle(Guid id, CancellationToken ct)
    {
        var invoice = await db.PurchaseInvoices.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (invoice is null)
        {
            return Error.NotFound("purchasing.invoice_not_found", "فاتورة الشراء غير موجودة");
        }

        if (invoice.Status != PurchaseInvoiceStatus.Draft)
        {
            return Error.Conflict("purchasing.invoice_immutable", "الفاتورة المرحّلة أو الملغاة غير قابلة للإلغاء");
        }

        invoice.Status = PurchaseInvoiceStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class PostPurchaseInvoiceHandler(
    PurchasingDbContext db,
    ISharedSqlSession sqlSession,
    IDocumentNumberGenerator numbers,
    ICatalogLookup catalog,
    IInventoryPoster inventoryPoster,
    ITreasuryService treasury,
    ITenantContext context,
    ILicenceGuard licenceGuard,
    TimeProvider clock)
{
    public async Task<Result<PurchaseInvoiceDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        var licenceCheck = licenceGuard.EnsureWriteAllowed();
        if (!licenceCheck.IsSuccess)
        {
            return licenceCheck.Error!;
        }

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        var invoice = await db.PurchaseInvoices
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == id, ct);

        if (invoice is null)
        {
            return Error.NotFound("purchasing.invoice_not_found", "فاتورة الشراء غير موجودة");
        }

        if (invoice.Status != PurchaseInvoiceStatus.Draft)
        {
            return Error.Conflict("purchasing.invoice_already_posted", "الفاتورة دي مرحّلة أو ملغاة بالفعل");
        }

        if (invoice.Lines.Count == 0)
        {
            return Error.Validation("purchasing.empty_invoice", "مينفعش ترحّل فاتورة فاضية");
        }

        // Two drafts can hold the same number, so it is checked again here.
        if (await PurchaseInvoiceBuilder.FindDuplicateAsync(db, invoice.Id, invoice.SupplierId, invoice.SupplierInvoiceNo, ct) is { } duplicate)
        {
            return duplicate;
        }

        var orderedLines = invoice.Lines.OrderBy(l => l.LineNo).ToList();
        var productIds = orderedLines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);

        var receiveLines = new List<ReceivePurchaseLineInput>(orderedLines.Count);
        foreach (var line in orderedLines)
        {
            if (!products.TryGetValue(line.ProductId, out var prod))
            {
                return Error.Validation("purchasing.invalid_product", $"الصنف في السطر {line.LineNo} غير موجود");
            }

            if (prod.TrackExpiry && line.ExpiryDate is null)
            {
                return Error.Validation("purchasing.expiry_required", $"تاريخ الصلاحية مطلوب للصنف ({prod.NameAr})");
            }

            if (line.SellPrice <= 0m)
            {
                return Error.Validation("purchasing.sell_price_required", $"اكتب سعر البيع للصنف ({prod.NameAr}) في السطر {line.LineNo}");
            }

            decimal exactBase = (line.Qty + line.BonusQty) * line.UnitFactor;
            int qtyBase = (int)decimal.Round(exactBase, 0, MidpointRounding.AwayFromZero);
            if (qtyBase <= 0 || exactBase != decimal.Truncate(exactBase))
            {
                return Error.Validation("purchasing.invalid_base_qty", $"الكمية بالوحدة الأساسية في السطر {line.LineNo} غير صحيحة");
            }

            // Bonus lowers the real unit cost per base unit.
            decimal unitCostBase = decimal.Round(line.LineTotal / qtyBase, 4, MidpointRounding.AwayFromZero);
            receiveLines.Add(new ReceivePurchaseLineInput(
                line.Id, line.ProductId, line.BatchNo, line.ExpiryDate,
                line.SellPrice, prod.PriceUnitFactor, qtyBase, unitCostBase));
        }

        var now = clock.GetUtcNow();
        string officialNumber = await numbers.NextNumberAsync(invoice.BranchId, DocumentTypes.Purchase, now, ct);

        var batchMap = await inventoryPoster.ReceivePurchaseAsync(
            new ReceivePurchaseCommand(invoice.BranchId, invoice.Id, officialNumber, now, receiveLines),
            ct);

        foreach (var line in orderedLines)
        {
            line.BatchId = batchMap[line.Id];
        }

        invoice.Number = officialNumber;
        invoice.Status = PurchaseInvoiceStatus.Posted;
        invoice.PostedAt = now;
        invoice.PostedBy = context.UserId;

        db.SupplierLedger.Add(new SupplierLedgerEntry
        {
            BranchId = invoice.BranchId,
            SupplierId = invoice.SupplierId,
            EntryType = SupplierLedgerEntryType.Invoice,
            Amount = invoice.Total,
            DocType = "purchase",
            DocId = invoice.Id,
            OccurredAt = now,
            Note = officialNumber,
        });

        if (invoice.PaidAmount > 0m)
        {
            db.SupplierLedger.Add(new SupplierLedgerEntry
            {
                BranchId = invoice.BranchId,
                SupplierId = invoice.SupplierId,
                EntryType = SupplierLedgerEntryType.Payment,
                Amount = -invoice.PaidAmount,
                DocType = "purchase_cash",
                DocId = invoice.Id,
                OccurredAt = now,
                Note = $"سداد مع فاتورة {officialNumber}",
            });
        }

        if (invoice.PurchaseOrderId is { } orderId)
        {
            var order = await db.PurchaseOrders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId, ct);
            order?.ApplyReceipt(orderedLines.Select(l => (l.ProductId, (int)(l.Qty * l.UnitFactor))));
        }

        await db.SaveChangesAsync(ct);

        bool cashOutsideShift = invoice.PaidAmount > 0m;
        if (invoice.PaidAmount > 0m && context.UserId is { } userId)
        {
            var openShift = await treasury.GetOpenShiftAsync(invoice.BranchId, userId, ct);
            if (openShift is not null)
            {
                cashOutsideShift = false;
                await treasury.RecordCashMovementsAsync(
                    [
                        new RecordCashMovementInput(
                            invoice.BranchId,
                            openShift.Id,
                            CashMovementTypes.PurchaseCash,
                            PaymentMethods.Cash,
                            -invoice.PaidAmount,
                            "purchase",
                            invoice.Id,
                            now,
                            officialNumber),
                    ],
                    ct);
            }
        }

        await tx.CommitAsync(ct);

        return (await PurchaseInvoiceBuilder.ToDetailAsync(db, catalog, invoice, ct)) with { CashOutsideShift = cashOutsideShift };
    }
}
