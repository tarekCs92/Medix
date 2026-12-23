using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Inventory.Infrastructure;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Platform.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Medix.Web.Controllers;

public sealed record PublicBranchPageViewModel(
    string TenantNameAr,
    string? TenantNameEn,
    string TenantSlug,
    string BranchCode,
    string BranchName,
    string? Address,
    string? City,
    string? Area,
    string? Phone,
    int AvailableProductsCount);

[AllowAnonymous]
[Route("p")]
public sealed class StorefrontController(
    PlatformDbContext platformDb,
    IdentityDbContext identityDb,
    InventoryDbContext inventoryDb) : Controller
{
    [HttpGet("{tenantSlug}/{branchCode}")]
    public async Task<IActionResult> Branch(string tenantSlug, string branchCode, CancellationToken ct)
    {
        string normSlug = tenantSlug.Trim().ToLowerInvariant();
        string normBranch = branchCode.Trim().ToUpperInvariant();

        var tenant = await platformDb.Tenants.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Slug == normSlug, ct);

        if (tenant is null || !TenantStatus.CanSignIn(tenant.Status))
        {
            return NotFound();
        }

        var branch = await identityDb.Branches.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenant.Id && b.Code == normBranch && b.IsActive && !b.IsDeleted, ct);

        if (branch is null)
        {
            return NotFound();
        }

        int inStockProducts = await inventoryDb.StockBalances.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.TenantId == tenant.Id && s.BranchId == branch.Id && s.QtyBase > 0)
            .Select(s => s.ProductId)
            .Distinct()
            .CountAsync(ct);

        return View(new PublicBranchPageViewModel(
            tenant.NameAr,
            tenant.NameEn,
            tenant.Slug,
            branch.Code,
            branch.Name,
            branch.Address,
            branch.City,
            branch.Area,
            branch.Phone,
            inStockProducts));
    }
}
