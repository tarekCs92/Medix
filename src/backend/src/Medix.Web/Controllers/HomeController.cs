using Medix.Modules.Customers.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Features;
using Medix.Modules.Sales.Features;
using Medix.SharedKernel;
using Medix.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Medix.Web.Controllers;

public sealed record HomeDashboardViewModel(
    UserProfile Profile,
    DashboardSummaryDto Summary,
    string? BranchQrUrl,
    string? BranchQrSvg,
    int DueRefills,
    int OpenDeliveries);

[Authorize]
public sealed class HomeController(
    MeHandler me,
    DashboardService dashboard,
    IBranchDirectory branches,
    IRefillService refills,
    ListDeliveriesHandler deliveries,
    TimeProvider clock,
    IOptions<MedixOptions> medixOptions) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var result = await me.Handle(ct);
        if (!result.IsSuccess)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login", "Account");
        }

        var profile = result.Value!;
        var summary = await dashboard.GetDashboardAsync(ct);

        string? qrUrl = null;
        string? qrSvg = null;
        if (!string.IsNullOrWhiteSpace(profile.TenantCode) && summary.BranchCode != "-")
        {
            string baseUrl = !string.IsNullOrWhiteSpace(medixOptions.Value.PublicStorefrontBaseUrl)
                ? medixOptions.Value.PublicStorefrontBaseUrl.TrimEnd('/')
                : $"{Request.Scheme}://{Request.Host}";
            qrUrl = $"{baseUrl}/p/{Uri.EscapeDataString(profile.TenantCode)}/{Uri.EscapeDataString(summary.BranchCode)}";
            qrSvg = QrCodeSvgGenerator.RenderSvg(qrUrl, quietZone: 3, cssClass: "medix-qr-svg");
        }

        int dueRefills = 0;
        int openDeliveries = 0;
        if (summary.CanSalesSell && await branches.ResolveBranchAsync(null, ct) is { } branch)
        {
            dueRefills = await refills.CountDueCustomersAsync(branch.Id, CairoTime.Today(clock.GetUtcNow()), ct);
            openDeliveries = await deliveries.CountOpenAsync(branch.Id, ct);
        }

        return View(new HomeDashboardViewModel(profile, summary, qrUrl, qrSvg, dueRefills, openDeliveries));
    }
}
