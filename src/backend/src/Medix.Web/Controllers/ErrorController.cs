using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Controllers;

[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("error")]
public sealed class ErrorController : Controller
{
    [Route("{statusCode:int?}")]
    public IActionResult Index(int? statusCode = null)
    {
        int code = statusCode ?? StatusCodes.Status500InternalServerError;
        Response.StatusCode = code;
        return View(code);
    }
}
