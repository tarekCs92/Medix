using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Platform.Contracts;
using Medix.Modules.Sales.Contracts;
using Medix.Modules.Sales.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Sales.Features;

public sealed record SalesInvoiceListItemDto(
    Guid Id,
    Guid BranchId,
    string Number,
    Guid ShiftId,
    DateTimeOffset IssuedAt,
    decimal Total,
    decimal DiscountTotal,
    decimal PaidTotal,
    decimal ChangeDue,
    int LineCount,
    int PrintedCount);

public sealed class ListSalesInvoicesHandler(SalesDbContext db)
{
    public async Task<PagedResult<SalesInvoiceListItemDto>> Handle(
        Guid? branchId,
        Guid? shiftId,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = db.SalesInvoices.AsNoTracking();

        if (branchId is { } bid && bid != Guid.Empty)
        {
            query = query.Where(i => i.BranchId == bid);
        }

        if (shiftId is { } sid && sid != Guid.Empty)
        {
            query = query.Where(i => i.ShiftId == sid);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            query = query.Where(i => i.Number.Contains(term));
        }

        int total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(i => i.IssuedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(i => new SalesInvoiceListItemDto(
                i.Id,
                i.BranchId,
                i.Number,
                i.ShiftId,
                i.IssuedAt,
                i.Total,
                i.DiscountTotal,
                i.PaidTotal,
                i.ChangeDue,
                i.Lines.Count,
                i.PrintedCount))
            .ToListAsync(ct);

        return new PagedResult<SalesInvoiceListItemDto>(items, total, page, pageSize);
    }
}

public sealed class GetSaleInvoiceHandler(
    SalesDbContext db,
    ICatalogLookup catalog)
{
    public async Task<Result<SaleInvoiceDetailDto>> Handle(Guid id, CancellationToken ct)
    {
        var invoice = await db.SalesInvoices.AsNoTracking()
            .Include(i => i.Lines)
            .Include(i => i.Payments)
            .FirstOrDefaultAsync(i => i.Id == id, ct);

        if (invoice is null)
        {
            return Error.NotFound("sales.invoice_not_found", "الفاتورة غير موجودة");
        }

        var productIds = invoice.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);

        var lines = invoice.Lines.Select(l =>
        {
            products.TryGetValue(l.ProductId, out var p);
            var u = p?.Units.FirstOrDefault(x => x.Id == l.UnitId);
            return new SaleInvoiceLineDto(
                l.Id, l.ProductId, p?.NameAr ?? "-", p?.NameEn ?? "-",
                l.BatchId, l.UnitId, u?.Name ?? "-", l.UnitFactor,
                l.Qty, l.QtyBase, l.UnitPrice, l.DiscountAmount, l.TaxRate, l.TaxAmount, l.LineTotal, l.UnitCostBase);
        }).ToList();

        var payments = invoice.Payments
            .Select(p => new SalePaymentDto(p.Id, p.Method, p.Amount, p.Reference))
            .ToList();

        return new SaleInvoiceDetailDto(
            invoice.Id, invoice.BranchId, invoice.Number, invoice.ShiftId, invoice.CashierId,
            invoice.CustomerId, invoice.Source, invoice.IssuedAt, invoice.Subtotal, invoice.DiscountTotal,
            invoice.TaxTotal, invoice.Rounding, invoice.Total, invoice.PaidTotal, invoice.ChangeDue,
            invoice.Notes, invoice.PrintedCount, lines, payments, null);
    }
}

public sealed class GetReceiptDataHandler(
    SalesDbContext db,
    ITenantDirectory tenants,
    IBranchDirectory branches,
    ICatalogLookup catalog,
    ITenantContext context)
{
    public async Task<Result<ReceiptDto>> Handle(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await db.SalesInvoices.AsNoTracking()
            .Include(i => i.Lines)
            .Include(i => i.Payments)
            .FirstOrDefaultAsync(i => i.Id == invoiceId, ct);

        if (invoice is null)
        {
            return Error.NotFound("sales.invoice_not_found", "الفاتورة غير موجودة");
        }

        var tenant = await tenants.FindByIdAsync(invoice.TenantId, ct);
        var branch = await branches.FindByIdAsync(invoice.BranchId, ct);
        var productIds = invoice.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);

        var lines = invoice.Lines.Select(l =>
        {
            products.TryGetValue(l.ProductId, out var p);
            var u = p?.Units.FirstOrDefault(x => x.Id == l.UnitId);
            return new ReceiptLineDto(
                p?.NameAr ?? "-",
                p?.NameEn ?? "-",
                u?.Name ?? "-",
                l.Qty,
                l.UnitPrice,
                l.DiscountAmount,
                l.LineTotal,
                null,
                "-");
        }).ToList();

        var payments = invoice.Payments
            .Select(p => new ReceiptPaymentDto(p.Method, p.Amount, p.Reference))
            .ToList();

        return new ReceiptDto(
            invoice.Id,
            invoice.Number,
            invoice.IssuedAt,
            tenant?.NameAr ?? "",
            tenant?.NameEn,
            branch?.Name ?? "",
            branch?.Code ?? "",
            branch?.Address,
            branch?.Phone,
            context.FullName ?? "",
            lines,
            invoice.Subtotal,
            invoice.DiscountTotal,
            invoice.TaxTotal,
            invoice.Rounding,
            invoice.Total,
            invoice.PaidTotal,
            invoice.ChangeDue,
            payments,
            branch?.Settings.ReceiptHeader,
            branch?.Settings.ReceiptFooter,
            invoice.Notes,
            invoice.PrintedCount);
    }
}

public sealed class MarkInvoicePrintedHandler(SalesDbContext db)
{
    public async Task<Result> Handle(Guid invoiceId, CancellationToken ct)
    {
        int updated = await db.SalesInvoices
            .Where(i => i.Id == invoiceId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.PrintedCount, i => i.PrintedCount + 1), ct);

        return updated == 0
            ? Error.NotFound("sales.invoice_not_found", "الفاتورة غير موجودة")
            : Result.Success();
    }
}
