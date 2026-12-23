using FluentValidation;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace Medix.Modules.Purchasing.Features;

public sealed record PurchaseOrderLineInput(Guid ProductId, Guid UnitId, decimal Qty, decimal UnitCost = 0m);

public sealed record SavePurchaseOrderRequest(
    Guid? BranchId,
    Guid SupplierId,
    DateOnly? ExpectedDate,
    string? Notes,
    IReadOnlyList<PurchaseOrderLineInput> Lines);

public sealed record PurchaseOrderListItemDto(
    Guid Id,
    string Number,
    string SupplierName,
    DateOnly OrderDate,
    DateOnly? ExpectedDate,
    string Status,
    int LinesCount,
    decimal EstimatedTotal);

public sealed record PurchaseOrderLineDto(
    Guid Id,
    int LineNo,
    Guid ProductId,
    string ProductCode,
    string ProductNameAr,
    string ProductNameEn,
    Guid UnitId,
    string UnitName,
    int UnitFactor,
    decimal Qty,
    decimal UnitCost,
    decimal ReceivedQty,
    decimal RemainingQty,
    IReadOnlyList<ProductUnitInfo> Units);

public sealed record PurchaseOrderInvoiceDto(Guid Id, string Number, string Status, DateOnly InvoiceDate, decimal Total);

public sealed record PurchaseOrderDetailDto(
    Guid Id,
    string Number,
    Guid BranchId,
    Guid SupplierId,
    string SupplierName,
    string? SupplierPhone,
    DateOnly OrderDate,
    DateOnly? ExpectedDate,
    string Status,
    bool IsEditable,
    decimal EstimatedTotal,
    string? Notes,
    IReadOnlyList<PurchaseOrderLineDto> Lines,
    IReadOnlyList<PurchaseOrderInvoiceDto> Invoices);

public sealed class SavePurchaseOrderValidator : AbstractValidator<SavePurchaseOrderRequest>
{
    public const int MaxLines = 1000;

    public SavePurchaseOrderValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty().WithMessage("اختار الموزع");
        RuleFor(x => x.Notes).MaximumLength(500).WithMessage("الملاحظات أطول من المسموح");
        RuleFor(x => x.Lines).NotEmpty().WithMessage("ضيف صنف واحد على الأقل للطلبية");
        RuleFor(x => x.Lines).Must(l => l is null || l.Count <= MaxLines).WithMessage($"الطلبية بتاخد لحد {MaxLines} صنف");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ProductId).NotEmpty();
            line.RuleFor(l => l.UnitId).NotEmpty();
            line.RuleFor(l => l.Qty).InclusiveBetween(0.001m, 1_000_000m).WithMessage("كمية الصنف لازم تكون أكبر من صفر");
            line.RuleFor(l => l.UnitCost).InclusiveBetween(0m, 10_000_000m).WithMessage("السعر المتوقع غير صحيح");
        });
    }
}

public sealed class ListPurchaseOrdersHandler(PurchasingDbContext db)
{
    /// <summary><paramref name="status"/>: one status, "open" for everything still expected, or null for all.</summary>
    public async Task<PagedResult<PurchaseOrderListItemDto>> Handle(
        Guid? supplierId, string? status, string? search, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.PurchaseOrders.AsNoTracking();
        if (supplierId is { } sid && sid != Guid.Empty)
        {
            query = query.Where(o => o.SupplierId == sid);
        }

        if (status == "open")
        {
            query = query.Where(o => PurchaseOrderStatus.Open.Contains(o.Status));
        }
        else if (PurchaseOrderStatus.All.Contains(status))
        {
            query = query.Where(o => o.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            query = query.Where(o => o.Number.Contains(term));
        }

        int total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(o => new PurchaseOrderListItemDto(
                o.Id, o.Number,
                db.Suppliers.Where(s => s.Id == o.SupplierId).Select(s => s.Name).FirstOrDefault() ?? "",
                o.OrderDate, o.ExpectedDate, o.Status, o.Lines.Count, o.EstimatedTotal))
            .ToListAsync(ct);
        return new PagedResult<PurchaseOrderListItemDto>(items, total, page, pageSize);
    }
}

public sealed class GetPurchaseOrderHandler(PurchasingDbContext db, ICatalogLookup catalog)
{
    public async Task<Result<PurchaseOrderDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        var order = await db.PurchaseOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
        {
            return Error.NotFound("purchasing.order_not_found", "أمر الشراء غير موجود");
        }

        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == order.SupplierId, ct);
        var products = await catalog.GetProductsByIdsAsync(order.Lines.Select(l => l.ProductId).Distinct().ToList(), ct);
        var invoices = await db.PurchaseInvoices.AsNoTracking()
            .Where(i => i.PurchaseOrderId == id && i.Status != PurchaseInvoiceStatus.Cancelled)
            .OrderBy(i => i.CreatedAt)
            .Select(i => new PurchaseOrderInvoiceDto(i.Id, i.Number, i.Status, i.InvoiceDate, i.Total))
            .ToListAsync(ct);

        var lines = order.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var p = products.GetValueOrDefault(l.ProductId);
            return new PurchaseOrderLineDto(
                l.Id, l.LineNo, l.ProductId, p?.Code ?? "", p?.NameAr ?? "", p?.NameEn ?? "",
                l.UnitId, p?.Units.FirstOrDefault(u => u.Id == l.UnitId)?.Name ?? "", l.UnitFactor, l.Qty, l.UnitCost,
                decimal.Round((decimal)l.ReceivedQtyBase / l.UnitFactor, 3),
                decimal.Round((decimal)l.RemainingBase / l.UnitFactor, 3),
                p?.Units ?? []);
        }).ToList();

        return new PurchaseOrderDetailDto(
            order.Id, order.Number, order.BranchId, order.SupplierId, supplier?.Name ?? "", supplier?.Phone,
            order.OrderDate, order.ExpectedDate, order.Status, order.IsEditable, order.EstimatedTotal, order.Notes, lines, invoices);
    }
}

public sealed class SavePurchaseOrderHandler(
    PurchasingDbContext db,
    ISharedSqlSession sqlSession,
    IBranchDirectory branches,
    IBranchWriterGuard writerGuard,
    IDocumentNumberGenerator numbers,
    ICatalogLookup catalog,
    GetPurchaseOrderHandler getOrder,
    ILicenceGuard licenceGuard,
    TimeProvider clock)
{
    /// <summary>Creates the order, or replaces the content of an existing one while it is still editable.</summary>
    public async Task<Result<PurchaseOrderDetailDto>> Handle(Guid? id, SavePurchaseOrderRequest request, CancellationToken ct)
    {
        var licence = licenceGuard.EnsureWriteAllowed();
        if (!licence.IsSuccess)
        {
            return licence.Error!;
        }

        if (!await db.Suppliers.AnyAsync(s => s.Id == request.SupplierId, ct))
        {
            return Error.Validation("purchasing.supplier_not_found", "الموزع غير موجود");
        }

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);

        PurchaseOrder order;
        if (id is { } existingId)
        {
            var found = await db.PurchaseOrders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == existingId, ct);
            if (found is null)
            {
                return Error.NotFound("purchasing.order_not_found", "أمر الشراء غير موجود");
            }

            if (!found.IsEditable)
            {
                return Error.Conflict("purchasing.order_locked", "أمر الشراء ده وصل منه جزء أو اتقفل، ومينفعش يتعدل");
            }

            await writerGuard.EnsureWriterAsync(found.BranchId, ct);
            db.PurchaseOrderLines.RemoveRange(found.Lines);
            order = found;
        }
        else
        {
            var branch = await branches.ResolveBranchAsync(request.BranchId, ct);
            if (branch is null)
            {
                return Error.Validation("purchasing.no_branch", "الفرع غير موجود");
            }

            var now = clock.GetUtcNow();
            order = new PurchaseOrder
            {
                BranchId = branch.Id,
                Number = await numbers.NextNumberAsync(branch.Id, DocumentTypes.PurchaseOrder, now, ct),
                OrderDate = CairoTime.Today(now),
            };
            db.PurchaseOrders.Add(order);
        }

        var products = await catalog.GetProductsByIdsAsync(request.Lines.Select(l => l.ProductId).Distinct().ToList(), ct);
        var lines = new List<PurchaseOrderLine>(request.Lines.Count);
        foreach (var input in request.Lines)
        {
            if (!products.TryGetValue(input.ProductId, out var product))
            {
                return Error.Validation("purchasing.invalid_product", $"الصنف في السطر {lines.Count + 1} غير موجود");
            }

            var unit = product.Units.FirstOrDefault(u => u.Id == input.UnitId);
            decimal qtyBase = input.Qty * (unit?.Factor ?? 0);
            if (unit is null || qtyBase <= 0m || qtyBase != decimal.Truncate(qtyBase) || qtyBase > int.MaxValue)
            {
                return Error.Validation("purchasing.invalid_base_qty", $"راجع الوحدة والكمية للصنف ({product.NameAr})");
            }

            lines.Add(new PurchaseOrderLine
            {
                BranchId = order.BranchId,
                PurchaseOrderId = order.Id,
                LineNo = lines.Count + 1,
                ProductId = product.Id,
                UnitId = unit.Id,
                UnitFactor = unit.Factor,
                Qty = input.Qty,
                QtyBase = (int)qtyBase,
                UnitCost = decimal.Round(input.UnitCost, 4, MidpointRounding.AwayFromZero),
            });
        }

        order.SupplierId = request.SupplierId;
        order.ExpectedDate = request.ExpectedDate;
        order.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        order.EstimatedTotal = lines.Sum(l => PurchaseCalculator.RoundMoney(l.Qty * l.UnitCost));
        order.Lines = lines;
        db.PurchaseOrderLines.AddRange(lines);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await getOrder.Handle(order.Id, ct);
    }
}

public sealed class SetPurchaseOrderStatusHandler(PurchasingDbContext db, IBranchWriterGuard writerGuard)
{
    /// <summary>What a person can set by hand; partial and received come from posting invoices.</summary>
    public async Task<Result> Handle(Guid id, string status, CancellationToken ct)
    {
        var order = await db.PurchaseOrders.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
        {
            return Error.NotFound("purchasing.order_not_found", "أمر الشراء غير موجود");
        }

        bool allowed = (order.Status, status) switch
        {
            (PurchaseOrderStatus.Draft, PurchaseOrderStatus.Sent) => true,
            (PurchaseOrderStatus.Draft or PurchaseOrderStatus.Sent, PurchaseOrderStatus.Cancelled) => true,
            (PurchaseOrderStatus.Partial, PurchaseOrderStatus.Closed) => true,
            _ => false,
        };
        if (!allowed)
        {
            return Error.Conflict("purchasing.order_status", "حالة أمر الشراء مش بتسمح بالخطوة دي");
        }

        await writerGuard.EnsureWriterAsync(order.BranchId, ct);
        order.Status = status;
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class GetOnOrderHandler(PurchasingDbContext db, IBranchDirectory branches)
{
    /// <summary>Base units still expected per product from open orders, drafts included.</summary>
    public async Task<IReadOnlyDictionary<Guid, int>> Handle(Guid? branchId, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return new Dictionary<Guid, int>();
        }

        return await (
            from l in db.PurchaseOrderLines.AsNoTracking()
            join o in db.PurchaseOrders.AsNoTracking() on l.PurchaseOrderId equals o.Id
            where o.BranchId == branch.Id && PurchaseOrderStatus.Open.Contains(o.Status) && l.QtyBase > l.ReceivedQtyBase
            group l by l.ProductId into g
            select new { g.Key, Qty = g.Sum(x => x.QtyBase - x.ReceivedQtyBase) })
            .ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
    }
}

/// <summary>The order as an Excel sheet for the supplier.</summary>
public static class PurchaseOrderSheet
{
    public static byte[] BuildXlsx(PurchaseOrderDetailDto order)
    {
        var rows = order.Lines.Select(l => new Dictionary<string, object>
        {
            ["م"] = l.LineNo,
            ["الصنف"] = l.ProductNameAr,
            ["الاسم الإنجليزي"] = l.ProductNameEn,
            ["الكمية"] = l.Qty,
            ["الوحدة"] = l.UnitName,
        }).ToList();
        using var ms = new MemoryStream();
        ms.SaveAs(rows, excelType: ExcelType.XLSX);
        return ms.ToArray();
    }
}
