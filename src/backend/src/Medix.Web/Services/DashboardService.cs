using Medix.Modules.Catalog.Infrastructure;
using Medix.Modules.Customers.Features;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Inventory.Infrastructure;
using Medix.Modules.Purchasing.Features;
using Medix.Modules.Sales.Features;
using Medix.Modules.Treasury.Features;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Web.Services;

public sealed record BalancesReportDto(
    decimal TotalCustomerReceivables,
    int CustomersWithDebt,
    decimal TotalSupplierPayables,
    int SuppliersWithBalance,
    decimal NetPosition,
    IReadOnlyList<CustomerDto> Customers,
    IReadOnlyList<SupplierDto> Suppliers);

public sealed record DashboardSummaryDto(
    string BranchCode,
    string BranchName,
    string? BranchAddress,
    string? BranchPhone,
    DateOnly Today,
    bool CanReportsView,
    bool CanReportsProfit,
    bool CanInventoryView,
    bool CanTreasuryShift,
    bool CanSalesSell,
    bool CanPurchasingPost,
    bool CanCustomers,
    SalesProfitReportDto? TodaySales,
    SalesProfitReportDto? Last7DaysSales,
    IReadOnlyList<TopSellingProductDto> TopProducts7Days,
    ShiftSummaryDto? OpenShift,
    int ExpiredBatchCount,
    int NearExpiryBatchCount,
    decimal ExpiryRiskValue,
    int ShortageCount,
    decimal CustomerReceivables,
    decimal SupplierPayables,
    int TotalProducts,
    int InStockProducts,
    int TotalBatchesInStock,
    decimal InventoryCostValue,
    int TotalCustomers,
    int TotalSuppliers,
    int TotalBranches,
    int TotalActiveUsers,
    decimal Last7DaysNetSales,
    int Last7DaysInvoiceCount);

/// <summary>Composes read-only module handlers into unified balances reports and the home dashboard.</summary>
public sealed class DashboardService(
    GetSalesProfitReportHandler salesProfit,
    GetTopSellingProductsHandler topProducts,
    GetCurrentShiftHandler currentShift,
    GetExpiryAlertsHandler expiryAlerts,
    GetReorderReportHandler reorderReport,
    ListSuppliersHandler listSuppliers,
    ListCustomersHandler listCustomers,
    IBranchDirectory branches,
    CatalogDbContext catalogDb,
    InventoryDbContext inventoryDb,
    IdentityDbContext identityDb,
    ITenantContext context,
    TimeProvider clock)
{
    public async Task<BalancesReportDto> GetBalancesReportAsync(bool onlyNonZero, CancellationToken ct)
    {
        var allCustomers = await listCustomers.Handle(null, null, ct);
        var allSuppliers = await listSuppliers.Handle(null, null, ct);

        decimal totalReceivables = decimal.Round(allCustomers.Sum(c => c.Balance), 2, MidpointRounding.AwayFromZero);
        int customersWithDebt = allCustomers.Count(c => c.Balance > 0m);
        decimal totalPayables = decimal.Round(allSuppliers.Sum(s => s.Balance), 2, MidpointRounding.AwayFromZero);
        int suppliersWithBalance = allSuppliers.Count(s => s.Balance != 0m);

        var customers = (onlyNonZero ? allCustomers.Where(c => c.Balance != 0m) : allCustomers)
            .OrderByDescending(c => c.Balance)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var suppliers = (onlyNonZero ? allSuppliers.Where(s => s.Balance != 0m) : allSuppliers)
            .OrderByDescending(s => s.Balance)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new BalancesReportDto(
            totalReceivables,
            customersWithDebt,
            totalPayables,
            suppliersWithBalance,
            decimal.Round(totalReceivables - totalPayables, 2, MidpointRounding.AwayFromZero),
            customers,
            suppliers);
    }

    public async Task<DashboardSummaryDto> GetDashboardAsync(CancellationToken ct)
    {
        bool isOwner = context.IsOwner;
        bool canReportsView = isOwner || context.HasPermission(Permissions.ReportsView);
        bool canReportsProfit = isOwner || context.HasPermission(Permissions.ReportsProfit);
        bool canInventoryView = isOwner || context.HasPermission(Permissions.InventoryView);
        bool canTreasuryShift = isOwner || context.HasPermission(Permissions.TreasuryShift);
        bool canSalesSell = isOwner || context.HasPermission(Permissions.SalesSell);
        bool canPurchasingView = isOwner || context.HasPermission(Permissions.PurchasingView);
        bool canPurchasingPost = isOwner || context.HasPermission(Permissions.PurchasingPost);
        bool canCustomers = isOwner
            || context.HasPermission(Permissions.CustomersManage)
            || context.HasPermission(Permissions.CustomersCredit);

        var today = CairoTime.Today(clock.GetUtcNow());
        var branch = await branches.ResolveBranchAsync(null, ct);
        string branchCode = branch?.Code ?? "-";
        string branchName = branch?.Name ?? "-";

        SalesProfitReportDto? todaySales = null;
        SalesProfitReportDto? last7Days = null;
        IReadOnlyList<TopSellingProductDto> topItems = [];
        if (canReportsView || canSalesSell)
        {
            todaySales = await salesProfit.Handle(branch?.Id, today, today, ct);
            if (canReportsView)
            {
                last7Days = await salesProfit.Handle(branch?.Id, today.AddDays(-6), today, ct);
                var top = await topProducts.Handle(branch?.Id, today.AddDays(-6), today, "revenue", 5, ct);
                topItems = top.Items;
            }
        }

        ShiftSummaryDto? openShift = canTreasuryShift ? await currentShift.Handle(branch?.Id, ct) : null;

        int expiredCount = 0;
        int nearCount = 0;
        decimal expiryRisk = 0m;
        int shortageCount = 0;
        if (canInventoryView || canReportsView)
        {
            var expiry = await expiryAlerts.Handle(branch?.Id, ct);
            expiredCount = expiry.Expired.Count;
            nearCount = expiry.NearExpiry.Count;
            expiryRisk = decimal.Round(
                expiry.Expired.Sum(b => b.QtyBase * b.UnitCostBase)
                + expiry.NearExpiry.Sum(b => b.QtyBase * b.UnitCostBase),
                2,
                MidpointRounding.AwayFromZero);

            var shortages = await reorderReport.Handle(branch?.Id, false, ct);
            shortageCount = shortages.Count;
        }

        int totalCustomers = 0;
        decimal customerReceivables = 0m;
        if (canCustomers || canReportsView)
        {
            var cust = await listCustomers.Handle(null, null, ct);
            totalCustomers = cust.Count;
            customerReceivables = decimal.Round(cust.Sum(c => c.Balance), 2, MidpointRounding.AwayFromZero);
        }

        int totalSuppliers = 0;
        decimal supplierPayables = 0m;
        if (canPurchasingView || canReportsView)
        {
            var sup = await listSuppliers.Handle(null, null, ct);
            totalSuppliers = sup.Count;
            supplierPayables = decimal.Round(sup.Sum(s => s.Balance), 2, MidpointRounding.AwayFromZero);
        }

        // Always-populated pharmacy snapshot stats (strictly tenant-filtered by EF global filters).
        int totalProducts = await catalogDb.Products.AsNoTracking().CountAsync(p => p.IsActive, ct);
        int totalBranches = await identityDb.Branches.AsNoTracking().CountAsync(b => b.IsActive, ct);
        int totalActiveUsers = await identityDb.Users.AsNoTracking().CountAsync(u => u.IsActive, ct);

        int inStockProducts = 0;
        int totalBatchesInStock = 0;
        decimal inventoryCostValue = 0m;
        if (branch is not null)
        {
            var stockRows = await (
                from sb in inventoryDb.StockBalances.AsNoTracking()
                join b in inventoryDb.Batches.AsNoTracking() on sb.BatchId equals b.Id
                where sb.BranchId == branch.Id && sb.QtyBase > 0
                select new { sb.ProductId, sb.QtyBase, b.UnitCostBase })
                .ToListAsync(ct);

            totalBatchesInStock = stockRows.Count;
            inStockProducts = stockRows.Select(x => x.ProductId).Distinct().Count();
            if (canReportsProfit || canInventoryView)
            {
                inventoryCostValue = decimal.Round(
                    stockRows.Sum(x => x.QtyBase * x.UnitCostBase),
                    2,
                    MidpointRounding.AwayFromZero);
            }
        }

        return new DashboardSummaryDto(
            branchCode,
            branchName,
            branch?.Address,
            branch?.Phone,
            today,
            canReportsView,
            canReportsProfit,
            canInventoryView,
            canTreasuryShift,
            canSalesSell,
            canPurchasingPost,
            canCustomers,
            todaySales,
            last7Days,
            topItems,
            openShift,
            expiredCount,
            nearCount,
            expiryRisk,
            shortageCount,
            customerReceivables,
            supplierPayables,
            totalProducts,
            inStockProducts,
            totalBatchesInStock,
            inventoryCostValue,
            totalCustomers,
            totalSuppliers,
            totalBranches,
            totalActiveUsers,
            last7Days?.NetSales ?? todaySales?.NetSales ?? 0m,
            last7Days?.InvoiceCount ?? todaySales?.InvoiceCount ?? 0);
    }
}
