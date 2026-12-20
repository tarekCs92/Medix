using Medix.Modules.Identity.Features;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Controllers;

[Authorize]
public sealed class HomeController(MeHandler me) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var result = await me.Handle(ct);
        if (!result.IsSuccess)
        {
            // The user was removed or disabled since sign-in: drop the cookie.
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login", "Account");
        }

        return View(result.Value);
    }
}
