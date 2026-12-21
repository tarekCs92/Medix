using Medix.Modules.Identity.Features;
using Medix.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Controllers;

public sealed record HomeDashboardViewModel(UserProfile Profile, DashboardSummaryDto Summary);

[Authorize]
public sealed class HomeController(MeHandler me, DashboardService dashboard) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var result = await me.Handle(ct);
        if (!result.IsSuccess)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login", "Account");
        }

        var summary = await dashboard.GetDashboardAsync(ct);
        return View(new HomeDashboardViewModel(result.Value!, summary));
    }
}
