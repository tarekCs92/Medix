using System.Security.Claims;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Platform.Features;
using Medix.Web.Areas.Admin.Models;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Route("admin")]
public sealed class AccountController(PlatformAdminSignInHandler signIn, IUiLocalizer localizer) : Controller
{
    [HttpGet("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(string? returnUrl = null)
    {
        var auth = await HttpContext.AuthenticateAsync(MedixAuth.AdminCookieScheme);
        if (auth.Succeeded)
        {
            return RedirectToLocal(returnUrl);
        }

        return View(new AdminLoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(AdminLoginViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await signIn.AuthenticateAsync(new PlatformAdminLoginRequest(model.UserName, model.Password), ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, localizer.TranslateError(result.Error!.Code, result.Error.Message));
            model.Password = string.Empty;
            return View(model);
        }

        var identity = new ClaimsIdentity(
            result.Value!.Claims,
            MedixAuth.AdminCookieScheme,
            MedixClaims.UserName,
            roleType: null);

        await HttpContext.SignInAsync(
            MedixAuth.AdminCookieScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = model.RememberMe });

        return RedirectToLocal(model.ReturnUrl);
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(MedixAuth.AdminCookieScheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet("denied")]
    [AllowAnonymous]
    public IActionResult Denied() => View();

    private IActionResult RedirectToLocal(string? returnUrl) =>
        Url.IsLocalUrl(returnUrl) && returnUrl.StartsWith("/admin", StringComparison.OrdinalIgnoreCase)
            ? LocalRedirect(returnUrl)
            : RedirectToAction("Index", "Dashboard", new { area = "Admin" });
}
