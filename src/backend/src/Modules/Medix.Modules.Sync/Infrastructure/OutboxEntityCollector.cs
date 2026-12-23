using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Domain;
using Medix.Modules.Catalog.Infrastructure;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Infrastructure;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Infrastructure;
using Medix.Modules.Sync.Domain;
using Medix.Modules.Treasury.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Sync.Infrastructure;

/// <summary>
/// Inspects EF Core ChangeTracker entries on Edge saves and builds ordered, state-based
/// aggregate snapshot records for [sync].[outbox].
/// </summary>
internal sealed class OutboxEntityCollector : IOutboxCollector
{
    private static readonly HashSet<string> UserLocalOnlyProperties = new(StringComparer.Ordinal)
    {
        nameof(User.FailedLogins),
        nameof(User.LockoutEnd),
        nameof(User.PinFailures),
        nameof(User.PinLockoutEnd),
    };

    private static readonly HashSet<string> ProductLocalOnlyProperties = new(StringComparer.Ordinal)
    {
        nameof(Product.AlternativeSearchCount),
        nameof(Product.LastAlternativeSearchedAt),
    };

    public IReadOnlyList<OutboxRecord> Collect(DbContext context, Guid? nodeId, DateTimeOffset now)
    {
        var entries = context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        if (entries.Count == 0)
        {
            return [];
        }

        var records = new List<(int SortOrder, OutboxRecord Record)>();
        var roleIds = new HashSet<Guid>();
        var userIds = new HashSet<Guid>();
        var productIds = new HashSet<Guid>();
        var stockCountIds = new HashSet<Guid>();
        var adjustmentIds = new HashSet<Guid>();
        var purchaseInvoiceIds = new HashSet<Guid>();
        var purchaseReturnIds = new HashSet<Guid>();
        var purchaseOrderIds = new HashSet<Guid>();
        var priceChangeIds = new HashSet<Guid>();
        var salesInvoiceIds = new HashSet<Guid>();
        var salesReturnIds = new HashSet<Guid>();

        foreach (var entry in entries)
        {
            switch (entry.Entity)
            {
                case Branch b:
                    records.Add((10, Create(SyncMessageTypes.IdentityBranchUpserted, b.Id, SyncPayloadMapper.ToPayload(b), now)));
                    break;
                case Role r:
                    roleIds.Add(r.Id);
                    break;
                case RolePermission rp:
                    roleIds.Add(rp.RoleId);
                    break;
                case User u:
                    if (entry.State == EntityState.Modified && OnlyModified(entry, UserLocalOnlyProperties))
                    {
                        break;
                    }

                    userIds.Add(u.Id);
                    break;
                case UserRole ur:
                    userIds.Add(ur.UserId);
                    break;
                case UserBranch ub:
                    userIds.Add(ub.UserId);
                    break;
                case Category c:
                    records.Add((40, Create(SyncMessageTypes.CatalogCategoryUpserted, c.Id, SyncPayloadMapper.ToPayload(c), now)));
                    break;
                case Product p:
                    if (entry.State == EntityState.Modified && OnlyModified(entry, ProductLocalOnlyProperties))
                    {
                        break;
                    }

                    productIds.Add(p.Id);
                    break;
                case ProductUnit pu:
                    productIds.Add(pu.ProductId);
                    break;
                case ProductBarcode pb:
                    productIds.Add(pb.ProductId);
                    break;
                case Supplier s:
                    records.Add((60, Create(SyncMessageTypes.PurchasingSupplierUpserted, s.Id, SyncPayloadMapper.ToPayload(s), now)));
                    break;
                case Customer cust:
                    records.Add((65, Create(SyncMessageTypes.CustomersCustomerUpserted, cust.Id, SyncPayloadMapper.ToPayload(cust), now)));
                    break;
                case Batch batch:
                    records.Add((70, Create(SyncMessageTypes.InventoryBatchUpserted, batch.Id, SyncPayloadMapper.ToPayload(batch), now)));
                    break;
                case Shift shift:
                    records.Add((75, Create(SyncMessageTypes.TreasuryShiftUpserted, shift.Id, SyncPayloadMapper.ToPayload(shift), now)));
                    break;
                case StockCount sc:
                    stockCountIds.Add(sc.Id);
                    break;
                case StockCountLine scl:
                    stockCountIds.Add(scl.CountId);
                    break;
                case StockAdjustment sa:
                    adjustmentIds.Add(sa.Id);
                    break;
                case StockAdjustmentLine sal:
                    adjustmentIds.Add(sal.AdjustmentId);
                    break;
                case PurchaseInvoice pi:
                    purchaseInvoiceIds.Add(pi.Id);
                    break;
                case PurchaseInvoiceLine pil:
                    purchaseInvoiceIds.Add(pil.PurchaseInvoiceId);
                    break;
                case PurchaseOrder po:
                    purchaseOrderIds.Add(po.Id);
                    break;
                case PurchaseOrderLine pol:
                    purchaseOrderIds.Add(pol.PurchaseOrderId);
                    break;
                case ProductLocation pl:
                    records.Add((72, Create(SyncMessageTypes.InventoryProductLocationUpserted, pl.Id, SyncPayloadMapper.ToPayload(pl), now)));
                    break;
                case PriceChange pc:
                    priceChangeIds.Add(pc.Id);
                    break;
                case PurchaseReturn pr:
                    purchaseReturnIds.Add(pr.Id);
                    break;
                case PurchaseReturnLine prl:
                    purchaseReturnIds.Add(prl.PurchaseReturnId);
                    break;
                case SupplierPayment sp:
                    records.Add((90, Create(SyncMessageTypes.PurchasingSupplierPaymentUpserted, sp.Id, SyncPayloadMapper.ToPayload(sp), now)));
                    break;
                case CustomerPayment cp:
                    records.Add((92, Create(SyncMessageTypes.CustomersPaymentUpserted, cp.Id, SyncPayloadMapper.ToPayload(cp), now)));
                    break;
                case CustomerRefill refill:
                    records.Add((93, Create(SyncMessageTypes.CustomersRefillUpserted, refill.Id, SyncPayloadMapper.ToPayload(refill), now)));
                    break;
                case DeliveryOrder order:
                    // After its invoice.
                    records.Add((115, Create(SyncMessageTypes.SalesDeliveryOrderUpserted, order.Id, SyncPayloadMapper.ToPayload(order), now)));
                    break;
                case SalesInvoice si:
                    salesInvoiceIds.Add(si.Id);
                    break;
                case SalesInvoiceLine sil:
                    salesInvoiceIds.Add(sil.InvoiceId);
                    break;
                case SalePayment pay:
                    if (pay.InvoiceId is { } invId)
                    {
                        salesInvoiceIds.Add(invId);
                    }
                    else if (pay.ReturnId is { } retId)
                    {
                        salesReturnIds.Add(retId);
                    }

                    break;
                case SalesReturn sr:
                    salesReturnIds.Add(sr.Id);
                    break;
                case SalesReturnLine srl:
                    salesReturnIds.Add(srl.ReturnId);
                    break;
                case StockMovement sm when entry.State == EntityState.Added:
                    records.Add((120, Create(SyncMessageTypes.InventoryStockMovementInserted, sm.Id, SyncPayloadMapper.ToPayload(sm), now)));
                    break;
                case SupplierLedgerEntry sle when entry.State == EntityState.Added:
                    records.Add((121, Create(SyncMessageTypes.PurchasingSupplierLedgerInserted, sle.Id, SyncPayloadMapper.ToPayload(sle), now)));
                    break;
                case CashMovement cm when entry.State == EntityState.Added:
                    records.Add((122, Create(SyncMessageTypes.TreasuryCashMovementInserted, cm.Id, SyncPayloadMapper.ToPayload(cm), now)));
                    break;
                case CustomerLedgerEntry cle when entry.State == EntityState.Added:
                    records.Add((123, Create(SyncMessageTypes.CustomersCustomerLedgerInserted, cle.Id, SyncPayloadMapper.ToPayload(cle), now)));
                    break;
                case LoyaltyEntry le when entry.State == EntityState.Added:
                    records.Add((124, Create(SyncMessageTypes.CustomersLoyaltyLedgerInserted, le.Id, SyncPayloadMapper.ToPayload(le), now)));
                    break;
                case ActivityEntry ae when entry.State == EntityState.Added:
                    records.Add((125, Create(SyncMessageTypes.IdentityActivityInserted, ae.Id, SyncPayloadMapper.ToPayload(ae), now)));
                    break;
            }
        }

        // Load full parent+child graphs for composite aggregates.
        if (context is IdentityDbContext idDb)
        {
            foreach (Guid roleId in roleIds)
            {
                var role = idDb.Roles.Local.FirstOrDefault(r => r.Id == roleId)
                           ?? idDb.Roles.IgnoreQueryFilters().AsNoTracking().FirstOrDefault(r => r.Id == roleId);
                if (role is null) continue;

                var perms = MergeChildRows(
                    idDb.ChangeTracker.Entries<RolePermission>().Where(e => e.Entity.RoleId == roleId),
                    () => idDb.RolePermissions.AsNoTracking().Where(p => p.RoleId == roleId).ToList(),
                    p => p.Permission);
                records.Add((20, Create(SyncMessageTypes.IdentityRoleUpserted, role.Id, SyncPayloadMapper.ToPayload(role, perms), now)));
            }

            foreach (Guid userId in userIds)
            {
                var user = idDb.Users.Local.FirstOrDefault(u => u.Id == userId)
                           ?? idDb.Users.IgnoreQueryFilters().AsNoTracking().FirstOrDefault(u => u.Id == userId);
                if (user is null) continue;

                var roles = MergeChildRows(
                    idDb.ChangeTracker.Entries<UserRole>().Where(e => e.Entity.UserId == userId),
                    () => idDb.UserRoles.AsNoTracking().Where(x => x.UserId == userId).ToList(),
                    x => x.RoleId);
                var branches = MergeChildRows(
                    idDb.ChangeTracker.Entries<UserBranch>().Where(e => e.Entity.UserId == userId),
                    () => idDb.UserBranches.AsNoTracking().Where(x => x.UserId == userId).ToList(),
                    x => x.BranchId);

                records.Add((30, Create(SyncMessageTypes.IdentityUserUpserted, user.Id,
                    SyncPayloadMapper.ToPayload(user, roles.Select(r => r.RoleId), branches.Select(b => b.BranchId)), now)));
            }
        }

        if (context is CatalogDbContext catDb)
        {
            foreach (Guid productId in productIds)
            {
                var product = catDb.Products.Local.FirstOrDefault(p => p.Id == productId)
                              ?? catDb.Products.IgnoreQueryFilters().AsNoTracking().FirstOrDefault(p => p.Id == productId);
                if (product is null) continue;

                var units = MergeChildRows(
                    catDb.ChangeTracker.Entries<ProductUnit>().Where(e => e.Entity.ProductId == productId),
                    () => catDb.ProductUnits.IgnoreQueryFilters().AsNoTracking().Where(u => u.ProductId == productId).ToList(),
                    u => u.Id);
                var barcodes = MergeChildRows(
                    catDb.ChangeTracker.Entries<ProductBarcode>().Where(e => e.Entity.ProductId == productId),
                    () => catDb.ProductBarcodes.IgnoreQueryFilters().AsNoTracking().Where(b => b.ProductId == productId).ToList(),
                    b => b.Id);

                records.Add((50, Create(SyncMessageTypes.CatalogProductUpserted, product.Id,
                    SyncPayloadMapper.ToPayload(product, units, barcodes), now)));
            }
        }

        if (context is InventoryDbContext invDb)
        {
            foreach (Guid countId in stockCountIds)
            {
                var sc = invDb.StockCounts.Local.FirstOrDefault(c => c.Id == countId)
                         ?? invDb.StockCounts.IgnoreQueryFilters().AsNoTracking().FirstOrDefault(c => c.Id == countId);
                if (sc is null) continue;

                var lines = MergeChildRows(
                    invDb.ChangeTracker.Entries<StockCountLine>().Where(e => e.Entity.CountId == countId),
                    () => invDb.StockCountLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.CountId == countId).ToList(),
                    l => l.Id);
                records.Add((80, Create(SyncMessageTypes.InventoryStockCountUpserted, sc.Id,
                    SyncPayloadMapper.ToPayload(sc, lines), now)));
            }

            foreach (Guid adjId in adjustmentIds)
            {
                var sa = invDb.Adjustments.Local.FirstOrDefault(a => a.Id == adjId)
                         ?? invDb.Adjustments.IgnoreQueryFilters().AsNoTracking().FirstOrDefault(a => a.Id == adjId);
                if (sa is null) continue;

                var lines = MergeChildRows(
                    invDb.ChangeTracker.Entries<StockAdjustmentLine>().Where(e => e.Entity.AdjustmentId == adjId),
                    () => invDb.AdjustmentLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.AdjustmentId == adjId).ToList(),
                    l => l.Id);
                records.Add((82, Create(SyncMessageTypes.InventoryStockAdjustmentUpserted, sa.Id,
                    SyncPayloadMapper.ToPayload(sa, lines), now)));
            }
        }

        if (context is InventoryDbContext priceDb)
        {
            foreach (Guid changeId in priceChangeIds)
            {
                // Posted once and never edited, so the whole document is tracked.
                var pc = priceDb.PriceChanges.Local.First(c => c.Id == changeId);
                records.Add((83, Create(SyncMessageTypes.InventoryPriceChangeUpserted, pc.Id, SyncPayloadMapper.ToPayload(pc, pc.Lines), now)));
            }
        }

        if (context is PurchasingDbContext purDb)
        {
            foreach (Guid orderId in purchaseOrderIds)
            {
                var po = purDb.PurchaseOrders.Local.FirstOrDefault(o => o.Id == orderId)
                         ?? purDb.PurchaseOrders.IgnoreQueryFilters().AsNoTracking().FirstOrDefault(o => o.Id == orderId);
                if (po is null) continue;

                var lines = MergeChildRows(
                    purDb.ChangeTracker.Entries<PurchaseOrderLine>().Where(e => e.Entity.PurchaseOrderId == orderId),
                    () => purDb.PurchaseOrderLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.PurchaseOrderId == orderId).ToList(),
                    l => l.Id);
                records.Add((84, Create(SyncMessageTypes.PurchasingOrderUpserted, po.Id, SyncPayloadMapper.ToPayload(po, lines), now)));
            }

            foreach (Guid invId in purchaseInvoiceIds)
            {
                var pi = purDb.PurchaseInvoices.Local.FirstOrDefault(i => i.Id == invId)
                         ?? purDb.PurchaseInvoices.IgnoreQueryFilters().AsNoTracking().FirstOrDefault(i => i.Id == invId);
                if (pi is null) continue;

                var lines = MergeChildRows(
                    purDb.ChangeTracker.Entries<PurchaseInvoiceLine>().Where(e => e.Entity.PurchaseInvoiceId == invId),
                    () => purDb.PurchaseInvoiceLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.PurchaseInvoiceId == invId).ToList(),
                    l => l.Id);
                records.Add((85, Create(SyncMessageTypes.PurchasingInvoiceUpserted, pi.Id,
                    SyncPayloadMapper.ToPayload(pi, lines), now)));
            }

            foreach (Guid retId in purchaseReturnIds)
            {
                var pr = purDb.PurchaseReturns.Local.FirstOrDefault(r => r.Id == retId)
                         ?? purDb.PurchaseReturns.IgnoreQueryFilters().AsNoTracking().FirstOrDefault(r => r.Id == retId);
                if (pr is null) continue;

                var lines = MergeChildRows(
                    purDb.ChangeTracker.Entries<PurchaseReturnLine>().Where(e => e.Entity.PurchaseReturnId == retId),
                    () => purDb.PurchaseReturnLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.PurchaseReturnId == retId).ToList(),
                    l => l.Id);
                records.Add((88, Create(SyncMessageTypes.PurchasingReturnUpserted, pr.Id,
                    SyncPayloadMapper.ToPayload(pr, lines), now)));
            }
        }

        if (context is SalesDbContext salesDb)
        {
            foreach (Guid invId in salesInvoiceIds)
            {
                var si = salesDb.SalesInvoices.Local.FirstOrDefault(i => i.Id == invId)
                         ?? salesDb.SalesInvoices.IgnoreQueryFilters().AsNoTracking().FirstOrDefault(i => i.Id == invId);
                if (si is null) continue;

                var lines = MergeChildRows(
                    salesDb.ChangeTracker.Entries<SalesInvoiceLine>().Where(e => e.Entity.InvoiceId == invId),
                    () => salesDb.SalesInvoiceLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.InvoiceId == invId).ToList(),
                    l => l.Id);
                var payments = MergeChildRows(
                    salesDb.ChangeTracker.Entries<SalePayment>().Where(e => e.Entity.InvoiceId == invId),
                    () => salesDb.Payments.IgnoreQueryFilters().AsNoTracking().Where(p => p.InvoiceId == invId).ToList(),
                    p => p.Id);
                records.Add((95, Create(SyncMessageTypes.SalesInvoicePosted, si.Id,
                    SyncPayloadMapper.ToPayload(si, lines, payments), now)));
            }

            foreach (Guid retId in salesReturnIds)
            {
                var sr = salesDb.SalesReturns.Local.FirstOrDefault(r => r.Id == retId)
                         ?? salesDb.SalesReturns.IgnoreQueryFilters().AsNoTracking().FirstOrDefault(r => r.Id == retId);
                if (sr is null) continue;

                var lines = MergeChildRows(
                    salesDb.ChangeTracker.Entries<SalesReturnLine>().Where(e => e.Entity.ReturnId == retId),
                    () => salesDb.SalesReturnLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.ReturnId == retId).ToList(),
                    l => l.Id);
                var refunds = MergeChildRows(
                    salesDb.ChangeTracker.Entries<SalePayment>().Where(e => e.Entity.ReturnId == retId),
                    () => salesDb.Payments.IgnoreQueryFilters().AsNoTracking().Where(p => p.ReturnId == retId).ToList(),
                    p => p.Id);
                records.Add((98, Create(SyncMessageTypes.SalesReturnPosted, sr.Id,
                    SyncPayloadMapper.ToPayload(sr, lines, refunds), now)));
            }
        }

        return records
            .OrderBy(r => r.SortOrder)
            .Select(r => r.Record)
            .ToList();
    }

    private static OutboxRecord Create<T>(string type, Guid aggregateId, T payload, DateTimeOffset now) =>
        new(NewId.Next(now), type, aggregateId, 1, SyncJson.Serialize(payload), now);

    private static bool OnlyModified(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, HashSet<string> allowed)
    {
        bool any = false;
        foreach (var prop in entry.Properties)
        {
            if (!prop.IsModified) continue;
            any = true;
            if (!allowed.Contains(prop.Metadata.Name)) return false;
        }

        return any;
    }

    private static List<T> MergeChildRows<T, TKey>(
        IEnumerable<Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<T>> trackedEntries,
        Func<List<T>> loadFromDb,
        Func<T, TKey> keySelector)
        where T : class
        where TKey : notnull
    {
        var map = new Dictionary<TKey, T>();
        foreach (var dbRow in loadFromDb())
        {
            map[keySelector(dbRow)] = dbRow;
        }

        foreach (var entry in trackedEntries)
        {
            var key = keySelector(entry.Entity);
            if (entry.State == EntityState.Deleted)
            {
                map.Remove(key);
            }
            else
            {
                map[key] = entry.Entity;
            }
        }

        return map.Values.ToList();
    }
}
