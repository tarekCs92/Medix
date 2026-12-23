using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Purchasing.Features;

/// <summary>
/// The latest posted purchase of a product from one supplier. Prices are per the product's price unit.
/// <c>NetCost</c> is what one unit really cost: after discounts and tax, bonus units included.
/// </summary>
public sealed record SupplierPriceDto(
    Guid ProductId,
    Guid SupplierId,
    string SupplierName,
    Guid InvoiceId,
    string InvoiceNumber,
    DateOnly InvoiceDate,
    decimal UnitCost,
    decimal DiscountPct,
    decimal Qty,
    decimal BonusQty,
    string UnitName,
    decimal NetCost,
    decimal SellPrice);

public sealed class GetSupplierPricesHandler(PurchasingDbContext db, ICatalogLookup catalog)
{
    private const int MaxLinesPerProduct = 100;

    /// <summary>One row per product and supplier, cheapest real cost first.</summary>
    public async Task<IReadOnlyList<SupplierPriceDto>> Handle(IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        var ids = productIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var latest = await (
            from l in db.PurchaseInvoiceLines.AsNoTracking()
            join i in db.PurchaseInvoices.AsNoTracking() on l.PurchaseInvoiceId equals i.Id
            join s in db.Suppliers.AsNoTracking() on i.SupplierId equals s.Id
            where ids.Contains(l.ProductId) && i.Status == PurchaseInvoiceStatus.Posted && l.Qty > 0
            orderby i.InvoiceDate descending, i.PostedAt descending, l.LineNo
            select new { Line = l, InvoiceId = i.Id, i.Number, i.InvoiceDate, SupplierId = s.Id, SupplierName = s.Name })
            .Take(ids.Count * MaxLinesPerProduct)
            .ToListAsync(ct);

        var products = await catalog.GetProductsByIdsAsync(ids, ct);
        return latest
            .GroupBy(x => (x.Line.ProductId, x.SupplierId))
            .Select(g => g.First())
            .Where(x => products.ContainsKey(x.Line.ProductId))
            .Select(x =>
            {
                var product = products[x.Line.ProductId];
                var l = x.Line;
                decimal toPriceUnit = (decimal)product.PriceUnitFactor / Math.Max(1, l.UnitFactor);
                decimal gross = l.Qty * l.UnitCost;
                decimal discount = l.DiscountAmount > 0m && gross > 0m ? l.DiscountAmount / gross * 100m : l.DiscountPct;
                return new SupplierPriceDto(
                    l.ProductId, x.SupplierId, x.SupplierName, x.InvoiceId, x.Number, x.InvoiceDate,
                    decimal.Round(l.UnitCost * toPriceUnit, 4, MidpointRounding.AwayFromZero),
                    PurchaseCalculator.RoundMoney(discount),
                    l.Qty, l.BonusQty,
                    product.Units.FirstOrDefault(u => u.Id == l.UnitId)?.Name ?? "",
                    PurchaseCalculator.RoundMoney(l.LineTotal / (l.Qty + l.BonusQty) * toPriceUnit),
                    l.SellPrice);
            })
            .OrderBy(x => x.ProductId).ThenBy(x => x.NetCost).ThenByDescending(x => x.InvoiceDate)
            .ToList();
    }
}

public sealed record BatchSupplierDto(Guid SupplierId, string SupplierName);

public sealed class GetBatchSuppliersHandler(PurchasingDbContext db)
{
    /// <summary>Who delivered each batch last. Batches from opening stock or counts have no supplier.</summary>
    public async Task<IReadOnlyDictionary<Guid, BatchSupplierDto>> Handle(IReadOnlyCollection<Guid> batchIds, CancellationToken ct)
    {
        var rows = await (
            from l in db.PurchaseInvoiceLines.AsNoTracking()
            join i in db.PurchaseInvoices.AsNoTracking() on l.PurchaseInvoiceId equals i.Id
            join s in db.Suppliers.AsNoTracking() on i.SupplierId equals s.Id
            where l.BatchId != null && batchIds.Contains(l.BatchId.Value) && i.Status == PurchaseInvoiceStatus.Posted
            orderby i.InvoiceDate descending, i.PostedAt descending
            select new { BatchId = l.BatchId!.Value, s.Id, s.Name })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.BatchId).ToDictionary(g => g.Key, g => new BatchSupplierDto(g.First().Id, g.First().Name));
    }
}
