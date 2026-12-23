using System.Security.Claims;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Identity.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Medix.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Medix.Web.Controllers;

[Route("account")]
public sealed class AccountController(
    SignInHandler signIn,
    SetPinHandler setPin,
    MeHandler me,
    IOptions<MedixOptions> options,
    IEdgeRuntimeState edgeState,
    IUiLocalizer localizer) : Controller
{
    private const string LastTenantCookie = "medix.tenant";

    private bool AskTenantCode => options.Value.Mode != AppMode.Edge;
    private bool NeedsActivation => options.Value.Mode == AppMode.Edge && !edgeState.IsActivated && options.Value.EdgeTenantId is null;

    [HttpGet("login")]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToLocal(returnUrl);
        }

        string? lastTenant = Request.Cookies[LastTenantCookie];
        string? defaultTenant = options.Value.DefaultTenantCode;

        return View(new LoginViewModel
        {
            ReturnUrl = returnUrl,
            AskTenantCode = AskTenantCode,
            DefaultTenantCode = defaultTenant,
            TenantCode = string.IsNullOrWhiteSpace(lastTenant) ? defaultTenant : lastTenant,
            NeedsEdgeActivation = NeedsActivation,
        });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken ct)
    {
        model.AskTenantCode = AskTenantCode;
        model.DefaultTenantCode = options.Value.DefaultTenantCode;
        model.NeedsEdgeActivation = NeedsActivation;
        string? effectiveTenantCode = string.IsNullOrWhiteSpace(model.TenantCode)
            ? options.Value.DefaultTenantCode
            : model.TenantCode;

        if (model.AskTenantCode && string.IsNullOrWhiteSpace(effectiveTenantCode))
        {
            ModelState.AddModelError(nameof(model.TenantCode), localizer.Pick("اكتب كود الصيدلية", "Enter the pharmacy code"));
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await signIn.AuthenticateAsync(
            new LoginRequest(effectiveTenantCode?.Trim(), model.UserName, model.Password), ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, localizer.TranslateError(result.Error!.Code, result.Error.Message));
            model.Password = string.Empty;
            return View(model);
        }

        var identity = new ClaimsIdentity(
            result.Value!.Claims,
            CookieAuthenticationDefaults.AuthenticationScheme,
            MedixClaims.UserName,
            roleType: null);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = model.RememberMe });

        if (model.AskTenantCode)
        {
            Response.Cookies.Append(LastTenantCookie, result.Value.Profile.TenantCode, new CookieOptions
            {
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                Expires = DateTimeOffset.UtcNow.AddYears(1),
            });
        }

        return RedirectToLocal(model.ReturnUrl);
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    /// <summary>The user's own approval PIN, so nobody else has to know it.</summary>
    [HttpGet("pin")]
    [Authorize]
    public IActionResult Pin() => View();

    [HttpPost("pin")]
    [Authorize]
    public async Task<IActionResult> Pin(string? pin, string? confirm, CancellationToken ct)
    {
        var profile = await me.Handle(ct);
        if (!profile.IsSuccess)
        {
            return RedirectToAction(nameof(Login));
        }

        if (string.IsNullOrWhiteSpace(pin) || pin != confirm)
        {
            TempData["Error"] = localizer.Pick("الرقمين مش زي بعض", "The two PINs do not match");
            return RedirectToAction(nameof(Pin));
        }

        var result = await setPin.Handle(profile.Value!.Id, new SetPinRequest(pin), ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick("تم حفظ رقم الـ PIN", "PIN saved")
            : result.Error!.Message;
        return RedirectToAction(nameof(Pin));
    }

    [HttpGet("denied")]
    public IActionResult Denied() => View();

    private IActionResult RedirectToLocal(string? returnUrl) =>
        Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Home");
}
