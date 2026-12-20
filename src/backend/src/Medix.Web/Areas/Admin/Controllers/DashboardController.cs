using Medix.Infrastructure.Auth;
using Medix.Modules.Platform.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Policy = MedixPolicies.PlatformAdmin, AuthenticationSchemes = MedixAuth.AdminCookieScheme)]
public sealed class DashboardController(PlatformDashboardHandler dashboard) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(await dashboard.Handle(ct));
}
