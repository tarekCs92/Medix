using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Platform.Contracts;
using Medix.Modules.Sales.Contracts;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Infrastructure;
using Medix.Modules.Treasury.Domain;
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
    int PrintedCount,
    string? CustomerName = null,
    decimal ReturnedTotal = 0m,
    IReadOnlyList<string>? ItemNames = null);

/// <summary>
/// One search box for sales invoices: full or short invoice number, customer name/phone, or a product
/// (name or barcode) that was sold on the invoice.
/// </summary>
public sealed class SalesInvoiceSearch(SalesDbContext db, ICatalogLookup catalog, ICustomerCreditService customers)
{
    private const int ShortNumberMaxDigits = 6;

    public async Task<IQueryable<SalesInvoice>> ApplyAsync(IQueryable<SalesInvoice> query, string? search, CancellationToken ct)
    {
        string term = search?.Trim() ?? string.Empty;
        if (term.Length == 0)
        {
            return query;
        }

        string digits = new(term.Reverse().TakeWhile(char.IsAsciiDigit).Reverse().ToArray());
        if (digits.Length is > 0 and <= ShortNumberMaxDigits)
        {
            string serial = digits.PadLeft(ShortNumberMaxDigits, '0');
            string suffix = "-" + serial;
            if (digits.Length == term.Length)
            {
                // "57" is the invoice serial, not any number that contains 57; "010" can also start a phone number.
                var byPhone = term[0] == '0' && term.Length >= 3
                    ? (await customers.QuickSearchAsync(term, 30, ct)).Select(c => (Guid?)c.Id).ToList()
                    : [];
                return query.Where(i => i.Number.EndsWith(suffix) || byPhone.Contains(i.CustomerId));
            }

            if (term[^(digits.Length + 1)] == '-')
            {
                // A receipt barcode scanned under the Arabic keyboard layout has wrong letters but the right serial.
                if (!term.All(char.IsAscii))
                {
                    return query.Where(i => i.Number.EndsWith(suffix));
                }

                string number = term[..^digits.Length] + serial;
                return query.Where(i => i.Number.EndsWith(number));
            }
        }

        var productIds = (await catalog.QuickSearchAsync(term, 30, ct)).Select(p => p.Id).ToList();
        var customerIds = (await customers.QuickSearchAsync(term, 30, ct)).Select(c => (Guid?)c.Id).ToList();
        return query.Where(i => i.Number.Contains(term)
            || customerIds.Contains(i.CustomerId)
            || i.Lines.Any(l => productIds.Contains(l.ProductId)));
    }

    /// <summary>Adds customer name, refunded amount, and the first product names to a page of invoices.</summary>
    public async Task<IReadOnlyList<SalesInvoiceListItemDto>> LoadPageAsync(IQueryable<SalesInvoice> page, CancellationToken ct)
    {
        var rows = await page
            .Select(i => new
            {
                Item = new SalesInvoiceListItemDto(
                    i.Id, i.BranchId, i.Number, i.ShiftId, i.IssuedAt, i.Total, i.DiscountTotal,
                    i.PaidTotal, i.ChangeDue, i.Lines.Count, i.PrintedCount,
                    null,
                    db.SalesReturns.Where(r => r.OriginalInvoiceId == i.Id).Sum(r => (decimal?)r.Total) ?? 0m,
                    null),
                i.CustomerId,
                ProductIds = i.Lines.OrderBy(l => l.LineNo).Select(l => l.ProductId).ToList(),
            })
            .ToListAsync(ct);

        var names = await customers.GetByIdsAsync(
            rows.Where(r => r.CustomerId.HasValue).Select(r => r.CustomerId!.Value).Distinct().ToList(), ct);
        var products = await catalog.GetProductsByIdsAsync(rows.SelectMany(r => r.ProductIds).Distinct().ToList(), ct);

        return rows.Select(r => r.Item with
        {
            CustomerName = r.CustomerId is { } cid ? names.GetValueOrDefault(cid)?.Name : null,
            ItemNames = r.ProductIds.Distinct()
                .Select(id => products.GetValueOrDefault(id)?.NameAr)
                .OfType<string>()
                .Take(3)
                .ToList(),
        }).ToList();
    }
}

public sealed class ListSalesInvoicesHandler(SalesDbContext db, SalesInvoiceSearch invoiceSearch)
{
    public async Task<PagedResult<SalesInvoiceListItemDto>> Handle(
        Guid? branchId,
        Guid? shiftId,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct,
        DateOnly? from = null,
        DateOnly? to = null)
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

        if (from is not null || to is not null)
        {
            var (startUtc, endUtc) = CairoTime.ToUtcRange(from ?? DateOnly.FromDateTime(DateTime.UnixEpoch), to ?? new DateOnly(2100, 1, 1));
            query = query.Where(i => i.IssuedAt >= startUtc && i.IssuedAt < endUtc);
        }

        query = await invoiceSearch.ApplyAsync(query, search, ct);

        int total = await query.CountAsync(ct);
        var items = await invoiceSearch.LoadPageAsync(
            query.OrderByDescending(i => i.IssuedAt).Skip((page - 1) * pageSize).Take(pageSize),
            ct);

        return new PagedResult<SalesInvoiceListItemDto>(items, total, page, pageSize);
    }
}

public sealed class GetSaleInvoiceHandler(
    SalesDbContext db,
    ICatalogLookup catalog,
    IInventoryPoster inventory,
    ICustomerCreditService customers,
    IUserDirectory users)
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

        var batches = await inventory.GetBatchInfoAsync(invoice.Lines.Select(l => l.BatchId).Distinct().ToList(), ct);
        var lines = invoice.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            products.TryGetValue(l.ProductId, out var p);
            batches.TryGetValue(l.BatchId, out var batch);
            var u = p?.Units.FirstOrDefault(x => x.Id == l.UnitId);
            return new SaleInvoiceLineDto(
                l.Id, l.ProductId, p?.NameAr ?? "-", p?.NameEn ?? "-",
                l.BatchId, l.UnitId, u?.Name ?? "-", l.UnitFactor,
                l.Qty, l.QtyBase, l.UnitPrice, l.DiscountAmount, l.TaxRate, l.TaxAmount, l.LineTotal, l.UnitCostBase,
                batch?.BatchNo, batch?.ExpiryDate);
        }).ToList();

        var payments = SalePayments.Settled(invoice.Payments)
            .Select(p => new SalePaymentDto(p.Id, p.Method, p.Amount, p.Reference))
            .ToList();

        string? customerName = invoice.CustomerId is { } customerId
            ? (await customers.GetByIdsAsync([customerId], ct)).GetValueOrDefault(customerId)?.Name
            : null;
        string? cashierName = (await users.GetUserFullNamesAsync([invoice.CashierId], ct)).GetValueOrDefault(invoice.CashierId);
        decimal returnedTotal = await db.SalesReturns.AsNoTracking()
            .Where(r => r.OriginalInvoiceId == invoice.Id)
            .SumAsync(r => (decimal?)r.Total, ct) ?? 0m;

        return new SaleInvoiceDetailDto(
            invoice.Id, invoice.BranchId, invoice.Number, invoice.ShiftId, invoice.CashierId,
            invoice.CustomerId, invoice.Source, invoice.IssuedAt, invoice.Subtotal, invoice.DiscountTotal,
            invoice.TaxTotal, invoice.Rounding, invoice.Total, invoice.PaidTotal, invoice.ChangeDue,
            invoice.Notes, invoice.PrintedCount, lines, payments, null,
            customerName, cashierName, returnedTotal,
            invoice.LoyaltyPointsEarned, invoice.LoyaltyPointsRedeemed, invoice.LoyaltyDiscount);
    }
}

public sealed class GetReceiptDataHandler(
    SalesDbContext db,
    ITenantDirectory tenants,
    IBranchDirectory branches,
    ICatalogLookup catalog,
    IInventoryPoster inventory,
    IUserDirectory users,
    ICustomerCreditService customers,
    ILoyaltyService loyalty)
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
        var cashiers = await users.GetUserFullNamesAsync([invoice.CashierId], ct);
        var productIds = invoice.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(productIds, ct);

        var batches = await inventory.GetBatchInfoAsync(invoice.Lines.Select(l => l.BatchId).Distinct().ToList(), ct);
        var lines = invoice.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            products.TryGetValue(l.ProductId, out var p);
            batches.TryGetValue(l.BatchId, out var batch);
            var u = p?.Units.FirstOrDefault(x => x.Id == l.UnitId);
            return new ReceiptLineDto(
                p?.NameAr ?? "-",
                p?.NameEn ?? "-",
                u?.Name ?? "-",
                l.Qty,
                l.UnitPrice,
                l.DiscountAmount,
                SalesCalculator.RoundMoney(l.UnitPrice * l.QtyBase / Math.Max(1, l.UnitFactor)),
                batch?.ExpiryDate,
                batch?.BatchNo ?? "-");
        }).ToList();

        var payments = SalePayments.Settled(invoice.Payments)
            .Select(p => new ReceiptPaymentDto(p.Method, p.Amount, p.Reference))
            .ToList();

        string? customerName = null;
        int? pointsBalance = null;
        if (invoice.CustomerId is { } customerId)
        {
            customerName = (await customers.GetByIdsAsync([customerId], ct)).GetValueOrDefault(customerId)?.Name;
            if (branch?.Settings.LoyaltyEarnPer > 0m)
            {
                pointsBalance = (await loyalty.GetBalancesAsync(invoice.BranchId, [customerId], ct)).GetValueOrDefault(customerId);
            }
        }

        var order = await db.DeliveryOrders.AsNoTracking().FirstOrDefaultAsync(d => d.InvoiceId == invoice.Id, ct);
        decimal toCollect = 0m;
        if (order is { IsOpen: true })
        {
            decimal returnedUnpaid = await db.SalesReturns.AsNoTracking()
                .Where(r => r.OriginalInvoiceId == invoice.Id && r.RefundMethod == SalesRefundMethods.OnDelivery)
                .SumAsync(r => (decimal?)r.Total, ct) ?? 0m;
            toCollect = order.DeliveryFee
                + invoice.Payments.Where(p => p.Method == PaymentMethods.OnDelivery).Sum(p => p.Amount)
                - returnedUnpaid;
        }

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
            cashiers.GetValueOrDefault(invoice.CashierId) ?? "",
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
            invoice.PrintedCount,
            customerName,
            invoice.LoyaltyPointsEarned,
            invoice.LoyaltyPointsRedeemed,
            invoice.LoyaltyDiscount,
            pointsBalance,
            order is null
                ? null
                : new ReceiptDeliveryDto(
                    order.ContactName, order.Phone, order.Address, order.DeliveryFee, toCollect, order.CourierName, order.Notes));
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
