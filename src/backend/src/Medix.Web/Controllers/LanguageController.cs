using Medix.Web.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Controllers;

[Route("language")]
[AllowAnonymous]
public sealed class LanguageController : Controller
{
    [HttpPost("set")]
    public IActionResult Set(string culture, string? returnUrl = null)
    {
        string selected = MedixCulture.Normalize(culture);
        Response.Cookies.Append(
            MedixCulture.CookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(selected)),
            new CookieOptions
            {
                Expires = DateTimeOffset.UtcNow.AddYears(1),
                SameSite = SameSiteMode.Lax,
                HttpOnly = false,
                IsEssential = true,
                Secure = Request.IsHttps,
            });

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : Redirect("/");
    }
}
