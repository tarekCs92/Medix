using Medix.Infrastructure.Auth;
using Medix.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Policy = MedixPolicies.PlatformAdmin, AuthenticationSchemes = MedixAuth.AdminCookieScheme)]
public sealed class DashboardController(AdminDashboardService dashboard) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(await dashboard.GetDashboardAsync(ct));
}
