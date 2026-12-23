using Medix.Infrastructure.Auth;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Features;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Sales.Features;
using Medix.Modules.Treasury.Features;
using Medix.SharedKernel;
using Medix.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Reports.Controllers;

[Area("Reports")]
[HasPermission(Permissions.ReportsView)]
public sealed class ReportsController(
    GetSalesProfitReportHandler salesProfit,
    GetTopSellingProductsHandler topProducts,
    GetShiftsReportHandler shiftsReport,
    GetExpiryAlertsHandler expiryAlerts,
    GetReorderReportHandler reorderReport,
    DashboardService dashboard,
    ListActivityHandler activity,
    ListUsersHandler users,
    IBranchDirectory branches,
    TimeProvider clock) : Controller
{
    public async Task<IActionResult> Index(
        DateOnly? from,
        DateOnly? to,
        string? preset,
        CancellationToken ct = default)
    {
        var (resolvedFrom, resolvedTo, activePreset) = ResolveRange(from, to, preset);
        ViewBag.From = resolvedFrom;
        ViewBag.To = resolvedTo;
        ViewBag.Preset = activePreset;
        var model = await salesProfit.Handle(null, resolvedFrom, resolvedTo, ct);
        return View(model);
    }

    public async Task<IActionResult> TopProducts(
        DateOnly? from,
        DateOnly? to,
        string? preset,
        string? sortBy,
        int limit = 25,
        CancellationToken ct = default)
    {
        var (resolvedFrom, resolvedTo, activePreset) = ResolveRange(from, to, preset);
        ViewBag.From = resolvedFrom;
        ViewBag.To = resolvedTo;
        ViewBag.Preset = activePreset;
        ViewBag.Limit = limit;
        var model = await topProducts.Handle(null, resolvedFrom, resolvedTo, sortBy, limit, ct);
        return View(model);
    }

    public async Task<IActionResult> Shifts(
        DateOnly? from,
        DateOnly? to,
        string? preset,
        CancellationToken ct = default)
    {
        var (resolvedFrom, resolvedTo, activePreset) = ResolveRange(from, to, preset);
        ViewBag.From = resolvedFrom;
        ViewBag.To = resolvedTo;
        ViewBag.Preset = activePreset;
        var model = await shiftsReport.Handle(null, resolvedFrom, resolvedTo, ct);
        return View(model);
    }

    public async Task<IActionResult> Inventory(CancellationToken ct = default)
    {
        var expiry = await expiryAlerts.Handle(null, ct);
        var shortages = await reorderReport.Handle(null, false, ct);
        ViewBag.Shortages = shortages;
        return View(expiry);
    }

    public async Task<IActionResult> Balances(bool onlyNonZero = true, CancellationToken ct = default)
    {
        ViewBag.OnlyNonZero = onlyNonZero;
        var model = await dashboard.GetBalancesReportAsync(onlyNonZero, ct);
        return View(model);
    }

    public async Task<IActionResult> Activity(
        DateOnly? from,
        DateOnly? to,
        string? preset,
        Guid? branchId,
        Guid? userId,
        // "action" is also the route value of this page, so the filter must come from the query string.
        [FromQuery(Name = "action")] string? type,
        int page = 1,
        CancellationToken ct = default)
    {
        var (resolvedFrom, resolvedTo, activePreset) = ResolveRange(from, to, preset);
        ViewBag.From = resolvedFrom;
        ViewBag.To = resolvedTo;
        ViewBag.Preset = activePreset;
        ViewBag.Branches = await branches.ListActiveAsync(ct);
        ViewBag.Users = await users.Handle(ct);
        ViewBag.BranchId = branchId;
        ViewBag.UserId = userId;
        ViewBag.Action = type;
        return View(await activity.Handle(resolvedFrom, resolvedTo, branchId, userId, type, page, 50, ct));
    }

    private (DateOnly From, DateOnly To, string Preset) ResolveRange(DateOnly? from, DateOnly? to, string? preset)
    {
        var today = CairoTime.Today(clock.GetUtcNow());
        if (from.HasValue && to.HasValue)
        {
            return from <= to ? (from.Value, to.Value, "custom") : (to.Value, from.Value, "custom");
        }

        string p = (preset ?? "7d").Trim().ToLowerInvariant();
        return p switch
        {
            "today" => (today, today, "today"),
            "month" => (new DateOnly(today.Year, today.Month, 1), today, "month"),
            "prev_month" => PrevMonthRange(today),
            _ => (today.AddDays(-6), today, "7d"),
        };
    }

    private static (DateOnly From, DateOnly To, string Preset) PrevMonthRange(DateOnly today)
    {
        var prev = today.AddMonths(-1);
        var start = new DateOnly(prev.Year, prev.Month, 1);
        var end = new DateOnly(prev.Year, prev.Month, DateTime.DaysInMonth(prev.Year, prev.Month));
        return (start, end, "prev_month");
    }
}
