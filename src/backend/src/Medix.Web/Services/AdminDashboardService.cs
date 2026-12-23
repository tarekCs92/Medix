using Medix.Modules.Catalog.Infrastructure;
using Medix.Modules.Customers.Infrastructure;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Platform.Features;
using Medix.Modules.Platform.Infrastructure;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.Modules.Sales.Infrastructure;
using Medix.Modules.Sync.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Web.Services;

public sealed record AdminTenantOverviewRow(
    Guid Id,
    string Slug,
    string NameAr,
    string Status,
    int BranchesCount,
    int UsersCount,
    int ActiveNodesCount,
    DateTimeOffset CreatedAt);

public sealed record AdminSystemDashboardDto(
    PlatformDashboardDto Platform,
    int TotalMasterDrugs,
    int TotalBranches,
    int TotalActiveUsers,
    int TotalEdgeNodes,
    int ActiveEdgeNodes,
    int OnlineNodesLast24h,
    int TotalProductsAcrossTenants,
    int TotalCustomersAcrossTenants,
    int TotalSuppliersAcrossTenants,
    int TodaySalesCount,
    decimal TodaySalesTotal,
    int Last7DaysSalesCount,
    decimal Last7DaysSalesTotal,
    int UnreviewedConflictsCount,
    IReadOnlyList<AdminTenantOverviewRow> RecentTenants);

/// <summary>Global system-wide read-only statistics for the Platform Admin dashboard.</summary>
public sealed class AdminDashboardService(
    PlatformDashboardHandler platformDashboard,
    PlatformDbContext platformDb,
    IdentityDbContext identityDb,
    CatalogDbContext catalogDb,
    CustomersDbContext customersDb,
    PurchasingDbContext purchasingDb,
    SalesDbContext salesDb,
    SyncDbContext syncDb,
    TimeProvider clock)
{
    public async Task<AdminSystemDashboardDto> GetDashboardAsync(CancellationToken ct)
    {
        var platform = await platformDashboard.Handle(ct);
        var nowUtc = clock.GetUtcNow();
        var onlineCutoff = nowUtc.AddHours(-24);
        var today = CairoTime.Today(nowUtc);
        var (todayStart, todayEnd) = CairoTime.ToUtcRange(today, today);
        var (weekStart, weekEnd) = CairoTime.ToUtcRange(today.AddDays(-6), today);

        int totalMasterDrugs = await platformDb.MasterDrugs.AsNoTracking().CountAsync(m => m.IsActive, ct);
        int totalBranches = await identityDb.Branches.IgnoreQueryFilters().AsNoTracking().CountAsync(b => !b.IsDeleted, ct);
        int totalActiveUsers = await identityDb.Users.IgnoreQueryFilters().AsNoTracking().CountAsync(u => !u.IsDeleted && u.IsActive, ct);

        var nodes = await identityDb.Nodes.IgnoreQueryFilters().AsNoTracking()
            .Select(n => new { n.TenantId, n.Status, n.LastSeenAt })
            .ToListAsync(ct);

        int totalEdgeNodes = nodes.Count;
        int activeEdgeNodes = nodes.Count(n => n.Status == EdgeNodeStatus.Active);
        int onlineNodesLast24h = nodes.Count(n => n.Status == EdgeNodeStatus.Active && n.LastSeenAt >= onlineCutoff);

        int totalProducts = await catalogDb.Products.IgnoreQueryFilters().AsNoTracking().CountAsync(p => !p.IsDeleted, ct);
        int totalCustomers = await customersDb.Customers.IgnoreQueryFilters().AsNoTracking().CountAsync(c => !c.IsDeleted, ct);
        int totalSuppliers = await purchasingDb.Suppliers.IgnoreQueryFilters().AsNoTracking().CountAsync(s => !s.IsDeleted, ct);

        var weekSales = await salesDb.SalesInvoices.IgnoreQueryFilters().AsNoTracking()
            .Where(i => !i.IsDeleted && i.IssuedAt >= weekStart && i.IssuedAt < weekEnd)
            .Select(i => new { i.IssuedAt, i.Total })
            .ToListAsync(ct);

        var todayRows = weekSales.Where(i => i.IssuedAt >= todayStart && i.IssuedAt < todayEnd).ToList();
        int todaySalesCount = todayRows.Count;
        decimal todaySalesTotal = decimal.Round(todayRows.Sum(i => i.Total), 2, MidpointRounding.AwayFromZero);
        int weekSalesCount = weekSales.Count;
        decimal weekSalesTotal = decimal.Round(weekSales.Sum(i => i.Total), 2, MidpointRounding.AwayFromZero);

        int unreviewedConflicts = await syncDb.Conflicts.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(c => c.ReviewedAt == null, ct);

        var recentRaw = await platformDb.Tenants.AsNoTracking()
            .OrderByDescending(t => t.CreatedAt)
            .Take(8)
            .Select(t => new { t.Id, t.Slug, t.NameAr, t.Status, t.CreatedAt })
            .ToListAsync(ct);

        var tenantIds = recentRaw.Select(t => t.Id).ToList();
        var branchCounts = tenantIds.Count == 0
            ? new Dictionary<Guid, int>()
            : await identityDb.Branches.IgnoreQueryFilters().AsNoTracking()
                .Where(b => !b.IsDeleted && tenantIds.Contains(b.TenantId))
                .GroupBy(b => b.TenantId)
                .Select(g => new { TenantId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.TenantId, x => x.Count, ct);

        var userCounts = tenantIds.Count == 0
            ? new Dictionary<Guid, int>()
            : await identityDb.Users.IgnoreQueryFilters().AsNoTracking()
                .Where(u => !u.IsDeleted && tenantIds.Contains(u.TenantId))
                .GroupBy(u => u.TenantId)
                .Select(g => new { TenantId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.TenantId, x => x.Count, ct);

        var activeNodeCounts = nodes
            .Where(n => n.Status == EdgeNodeStatus.Active && tenantIds.Contains(n.TenantId))
            .GroupBy(n => n.TenantId)
            .ToDictionary(g => g.Key, g => g.Count());

        var recentTenants = recentRaw.Select(t => new AdminTenantOverviewRow(
            t.Id,
            t.Slug,
            t.NameAr,
            t.Status,
            branchCounts.GetValueOrDefault(t.Id, 0),
            userCounts.GetValueOrDefault(t.Id, 0),
            activeNodeCounts.GetValueOrDefault(t.Id, 0),
            t.CreatedAt)).ToList();

        return new AdminSystemDashboardDto(
            platform,
            totalMasterDrugs,
            totalBranches,
            totalActiveUsers,
            totalEdgeNodes,
            activeEdgeNodes,
            onlineNodesLast24h,
            totalProducts,
            totalCustomers,
            totalSuppliers,
            todaySalesCount,
            todaySalesTotal,
            weekSalesCount,
            weekSalesTotal,
            unreviewedConflicts,
            recentTenants);
    }
}
