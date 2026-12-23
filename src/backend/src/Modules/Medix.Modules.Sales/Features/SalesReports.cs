using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Sales.Features;

public sealed record DailySalesRowDto(
    DateOnly Date,
    int InvoiceCount,
    int ReturnCount,
    decimal GrossSales,
    decimal SalesReturns,
    decimal NetSales,
    decimal Discounts,
    decimal TaxTotal,
    decimal? NetCogs,
    decimal? GrossProfit,
    decimal? MarginPct);

public sealed record PaymentMethodTotalDto(
    string Method,
    decimal NetAmount,
    int Count);

public sealed record SalesProfitReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    bool IncludesProfit,
    int InvoiceCount,
    int ReturnCount,
    decimal GrossSales,
    decimal SalesReturns,
    decimal NetSales,
    decimal Discounts,
    decimal TaxTotal,
    decimal? NetCogs,
    decimal? GrossProfit,
    decimal? MarginPct,
    IReadOnlyList<PaymentMethodTotalDto> PaymentsByMethod,
    IReadOnlyList<DailySalesRowDto> Days);

public sealed record TopSellingProductDto(
    Guid ProductId,
    string Code,
    string NameAr,
    string NameEn,
    int NetQtyBase,
    string? DefaultUnitName,
    int DefaultUnitFactor,
    int InvoiceCount,
    decimal NetRevenue,
    decimal? NetCogs,
    decimal? GrossProfit,
    decimal? MarginPct);

public sealed record TopSellingProductsReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    bool IncludesProfit,
    string SortBy,
    IReadOnlyList<TopSellingProductDto> Items);

public sealed class GetSalesProfitReportHandler(
    SalesDbContext db,
    IBranchDirectory branches,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<SalesProfitReportDto> Handle(
        Guid? branchId,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct)
    {
        var today = CairoTime.Today(clock.GetUtcNow());
        var from = fromDate ?? today.AddDays(-6);
        var to = toDate ?? today;
        if (from > to)
        {
            (from, to) = (to, from);
        }

        bool canProfit = context.IsOwner || context.HasPermission(Permissions.ReportsProfit);
        var (startUtc, endUtc) = CairoTime.ToUtcRange(from, to);

        var branch = await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return new SalesProfitReportDto(
                from, to, canProfit, 0, 0, 0m, 0m, 0m, 0m, 0m,
                canProfit ? 0m : null, canProfit ? 0m : null, canProfit ? 0m : null,
                [], []);
        }

        // Batched SQL queries (no N+1, group by Cairo date in memory).
        var invoices = await db.SalesInvoices.AsNoTracking()
            .Where(i => i.BranchId == branch.Id && i.IssuedAt >= startUtc && i.IssuedAt < endUtc)
            .Select(i => new { i.Id, i.IssuedAt, i.Total, i.DiscountTotal, i.TaxTotal })
            .ToListAsync(ct);

        var invoiceIds = invoices.Select(i => i.Id).ToList();
        var invoiceCogs = invoiceIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await db.SalesInvoiceLines.AsNoTracking()
                .Where(l => invoiceIds.Contains(l.InvoiceId))
                .GroupBy(l => l.InvoiceId)
                .Select(g => new { InvoiceId = g.Key, Cogs = g.Sum(x => x.QtyBase * x.UnitCostBase) })
                .ToDictionaryAsync(x => x.InvoiceId, x => x.Cogs, ct);

        var returns = await db.SalesReturns.AsNoTracking()
            .Where(r => r.BranchId == branch.Id && r.IssuedAt >= startUtc && r.IssuedAt < endUtc)
            .Select(r => new { r.Id, r.IssuedAt, r.Total })
            .ToListAsync(ct);

        var returnIds = returns.Select(r => r.Id).ToList();
        var returnRestockedCogs = returnIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await db.SalesReturnLines.AsNoTracking()
                .Where(l => returnIds.Contains(l.ReturnId) && l.Restock)
                .GroupBy(l => l.ReturnId)
                .Select(g => new { ReturnId = g.Key, Cogs = g.Sum(x => x.QtyBase * x.UnitCostBase) })
                .ToDictionaryAsync(x => x.ReturnId, x => x.Cogs, ct);

        // A refund includes the tax the customer paid, so that part is not lost revenue.
        var returnTax = returnIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await (
                from rl in db.SalesReturnLines.AsNoTracking()
                join sl in db.SalesInvoiceLines.AsNoTracking() on rl.OriginalLineId equals (Guid?)sl.Id
                where returnIds.Contains(rl.ReturnId) && sl.TaxAmount > 0m && sl.LineTotal > 0m
                group rl.LineTotal * sl.TaxAmount / sl.LineTotal by rl.ReturnId into g
                select new { ReturnId = g.Key, Tax = g.Sum() })
                .ToDictionaryAsync(x => x.ReturnId, x => x.Tax, ct);

        var payments = (invoiceIds.Count == 0 && returnIds.Count == 0)
            ? []
            : (await db.Payments.AsNoTracking()
                .Where(p => (p.InvoiceId != null && invoiceIds.Contains(p.InvoiceId.Value))
                    || (p.ReturnId != null && returnIds.Contains(p.ReturnId.Value)))
                .GroupBy(p => p.Method)
                .Select(g => new PaymentMethodTotalDto(g.Key, g.Sum(x => x.Amount), g.Count()))
                .ToListAsync(ct))
                .Where(p => p.Method != Medix.Modules.Treasury.Domain.PaymentMethods.OnDelivery || p.NetAmount != 0m)
                .OrderByDescending(p => Math.Abs(p.NetAmount))
                .ToList();

        var invByDay = invoices.GroupBy(i => DateOnly.FromDateTime(CairoTime.ToCairo(i.IssuedAt).DateTime))
            .ToDictionary(g => g.Key, g => g.ToList());
        var retByDay = returns.GroupBy(r => DateOnly.FromDateTime(CairoTime.ToCairo(r.IssuedAt).DateTime))
            .ToDictionary(g => g.Key, g => g.ToList());

        var days = new List<DailySalesRowDto>();
        decimal totalGross = 0m;
        decimal totalReturns = 0m;
        decimal totalDiscounts = 0m;
        decimal totalTax = 0m;
        decimal totalSoldCogs = 0m;
        decimal totalReturnCogs = 0m;

        for (var d = to; d >= from; d = d.AddDays(-1))
        {
            var dayInvs = invByDay.TryGetValue(d, out var il) ? il : [];
            var dayRets = retByDay.TryGetValue(d, out var rl) ? rl : [];

            decimal gross = SalesProfitCalculator.RoundMoney(dayInvs.Sum(x => x.Total));
            decimal ret = SalesProfitCalculator.RoundMoney(dayRets.Sum(x => x.Total));
            decimal net = SalesProfitCalculator.RoundMoney(gross - ret);
            decimal disc = SalesProfitCalculator.RoundMoney(dayInvs.Sum(x => x.DiscountTotal));
            decimal tax = SalesProfitCalculator.RoundMoney(
                dayInvs.Sum(x => x.TaxTotal) - dayRets.Sum(x => returnTax.GetValueOrDefault(x.Id)));
            decimal soldCogs = dayInvs.Sum(x => invoiceCogs.GetValueOrDefault(x.Id));
            decimal retCogs = dayRets.Sum(x => returnRestockedCogs.GetValueOrDefault(x.Id));

            totalGross += gross;
            totalReturns += ret;
            totalDiscounts += disc;
            totalTax += tax;
            totalSoldCogs += soldCogs;
            totalReturnCogs += retCogs;

            decimal? netCogs = null;
            decimal? profit = null;
            decimal? margin = null;
            if (canProfit)
            {
                netCogs = SalesProfitCalculator.ComputeNetCogs(soldCogs, retCogs);
                profit = SalesProfitCalculator.ComputeGrossProfit(gross, tax, ret, netCogs.Value);
                margin = SalesProfitCalculator.ComputeMarginPct(gross - tax - ret, profit.Value);
            }

            days.Add(new DailySalesRowDto(
                d, dayInvs.Count, dayRets.Count, gross, ret, net, disc, tax, netCogs, profit, margin));
        }

        decimal totalNet = SalesProfitCalculator.RoundMoney(totalGross - totalReturns);
        decimal? summaryCogs = null;
        decimal? summaryProfit = null;
        decimal? summaryMargin = null;
        if (canProfit)
        {
            summaryCogs = SalesProfitCalculator.ComputeNetCogs(totalSoldCogs, totalReturnCogs);
            summaryProfit = SalesProfitCalculator.ComputeGrossProfit(totalGross, totalTax, totalReturns, summaryCogs.Value);
            summaryMargin = SalesProfitCalculator.ComputeMarginPct(totalGross - totalTax - totalReturns, summaryProfit.Value);
        }

        return new SalesProfitReportDto(
            from,
            to,
            canProfit,
            invoices.Count,
            returns.Count,
            SalesProfitCalculator.RoundMoney(totalGross),
            SalesProfitCalculator.RoundMoney(totalReturns),
            totalNet,
            SalesProfitCalculator.RoundMoney(totalDiscounts),
            SalesProfitCalculator.RoundMoney(totalTax),
            summaryCogs,
            summaryProfit,
            summaryMargin,
            payments,
            days);
    }
}

public sealed class GetTopSellingProductsHandler(
    SalesDbContext db,
    ICatalogLookup catalog,
    IBranchDirectory branches,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<TopSellingProductsReportDto> Handle(
        Guid? branchId,
        DateOnly? fromDate,
        DateOnly? toDate,
        string? sortBy,
        int limit,
        CancellationToken ct)
    {
        var today = CairoTime.Today(clock.GetUtcNow());
        var from = fromDate ?? today.AddDays(-6);
        var to = toDate ?? today;
        if (from > to)
        {
            (from, to) = (to, from);
        }

        limit = Math.Clamp(limit, 1, 100);
        bool canProfit = context.IsOwner || context.HasPermission(Permissions.ReportsProfit);
        string sort = (sortBy?.Trim().ToLowerInvariant()) switch
        {
            "qty" => "qty",
            "profit" when canProfit => "profit",
            _ => "revenue",
        };

        var (startUtc, endUtc) = CairoTime.ToUtcRange(from, to);
        var branch = await branches.ResolveBranchAsync(branchId, ct);
        if (branch is null)
        {
            return new TopSellingProductsReportDto(from, to, canProfit, sort, []);
        }

        var sold = await (
            from l in db.SalesInvoiceLines.AsNoTracking()
            join i in db.SalesInvoices.AsNoTracking() on l.InvoiceId equals i.Id
            where i.BranchId == branch.Id && i.IssuedAt >= startUtc && i.IssuedAt < endUtc
            group l by l.ProductId into g
            select new
            {
                ProductId = g.Key,
                QtyBase = g.Sum(x => x.QtyBase),
                Revenue = g.Sum(x => x.LineTotal),
                Tax = g.Sum(x => x.TaxAmount),
                Cogs = g.Sum(x => x.QtyBase * x.UnitCostBase),
                InvoiceCount = g.Select(x => x.InvoiceId).Distinct().Count(),
            })
            .ToListAsync(ct);

        var returned = await (
            from l in db.SalesReturnLines.AsNoTracking()
            join r in db.SalesReturns.AsNoTracking() on l.ReturnId equals r.Id
            where r.BranchId == branch.Id && r.IssuedAt >= startUtc && r.IssuedAt < endUtc
            group l by l.ProductId into g
            select new
            {
                ProductId = g.Key,
                QtyBase = g.Sum(x => x.QtyBase),
                Revenue = g.Sum(x => x.LineTotal),
                Tax = g.Sum(x => db.SalesInvoiceLines
                    .Where(o => o.Id == x.OriginalLineId && o.LineTotal > 0m)
                    .Select(o => (decimal?)(x.LineTotal * o.TaxAmount / o.LineTotal))
                    .FirstOrDefault() ?? 0m),
                RestockedCogs = g.Sum(x => x.Restock ? x.QtyBase * x.UnitCostBase : 0m),
            })
            .ToListAsync(ct);

        var retMap = returned.ToDictionary(x => x.ProductId);
        var productIds = sold.Select(x => x.ProductId).Union(returned.Select(x => x.ProductId)).Distinct().ToList();
        if (productIds.Count == 0)
        {
            return new TopSellingProductsReportDto(from, to, canProfit, sort, []);
        }

        var soldMap = sold.ToDictionary(x => x.ProductId);
        var rawItems = new List<(Guid ProductId, int NetQty, int InvCount, decimal NetRev, decimal? NetCogs, decimal? Profit, decimal? Margin)>(productIds.Count);

        foreach (var pid in productIds)
        {
            soldMap.TryGetValue(pid, out var s);
            retMap.TryGetValue(pid, out var r);

            int netQty = (s?.QtyBase ?? 0) - (r?.QtyBase ?? 0);
            decimal grossRev = s?.Revenue ?? 0m;
            decimal tax = (s?.Tax ?? 0m) - (r?.Tax ?? 0m);
            decimal retRev = r?.Revenue ?? 0m;
            decimal netRev = SalesProfitCalculator.RoundMoney(grossRev - retRev);

            decimal? netCogs = null;
            decimal? profit = null;
            decimal? margin = null;
            if (canProfit)
            {
                netCogs = SalesProfitCalculator.ComputeNetCogs(s?.Cogs ?? 0m, r?.RestockedCogs ?? 0m);
                profit = SalesProfitCalculator.ComputeGrossProfit(grossRev, tax, retRev, netCogs.Value);
                margin = SalesProfitCalculator.ComputeMarginPct(grossRev - tax - retRev, profit.Value);
            }

            rawItems.Add((pid, netQty, s?.InvoiceCount ?? 0, netRev, netCogs, profit, margin));
        }

        var topRaw = sort switch
        {
            "qty" => rawItems.OrderByDescending(x => x.NetQty).ThenByDescending(x => x.NetRev),
            "profit" => rawItems.OrderByDescending(x => x.Profit ?? 0m).ThenByDescending(x => x.NetRev),
            _ => rawItems.OrderByDescending(x => x.NetRev).ThenByDescending(x => x.NetQty),
        };

        var sliced = topRaw.Take(limit).ToList();
        var products = await catalog.GetProductsByIdsAsync(sliced.Select(x => x.ProductId).ToList(), ct);

        var items = sliced.Select(x =>
        {
            products.TryGetValue(x.ProductId, out var p);
            var defUnit = p?.Units.FirstOrDefault(u => u.Id == p.PriceUnitId) ?? p?.Units.FirstOrDefault();
            return new TopSellingProductDto(
                x.ProductId,
                p?.Code ?? "-",
                p?.NameAr ?? "-",
                p?.NameEn ?? "-",
                x.NetQty,
                defUnit?.Name,
                defUnit?.Factor ?? Math.Max(1, p?.PriceUnitFactor ?? 1),
                x.InvCount,
                x.NetRev,
                x.NetCogs,
                x.Profit,
                x.Margin);
        }).ToList();

        return new TopSellingProductsReportDto(from, to, canProfit, sort, items);
    }
}
