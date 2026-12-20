using Medix.Infrastructure.Auth;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Sales.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Sales.Controllers;

[Area("Sales")]
[HasPermission(Permissions.SalesReturn)]
public sealed class ReturnsController(
    ListSalesReturnsHandler listReturns,
    GetSalesReturnHandler getReturn,
    GetInvoiceReturnableLinesHandler getReturnable,
    CreateSalesReturnHandler createReturn,
    ICustomerCreditService customers,
    ICatalogLookup catalog,
    ITenantContext context,
    IUiLocalizer localizer) : Controller
{
    public async Task<IActionResult> Index(string? search, int page = 1, CancellationToken ct = default)
    {
        ViewBag.Search = search;
        return View(await listReturns.Handle(null, search, page, 50, ct));
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var result = await getReturn.Handle(id, ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
            return RedirectToAction(nameof(Index));
        }

        return View(result.Value);
    }

    [HttpGet]
    public async Task<IActionResult> Create(Guid? invoiceId, CancellationToken ct)
    {
        ReturnableInvoiceDto? invoice = null;
        if (invoiceId is { } id && id != Guid.Empty)
        {
            var res = await getReturnable.Handle(id, ct);
            if (res.IsSuccess)
            {
                invoice = res.Value;
            }
            else
            {
                TempData["Error"] = res.Error!.Message;
            }
        }

        ViewBag.Invoice = invoice;
        ViewBag.Customers = await customers.QuickSearchAsync(null, 50, ct);
        ViewBag.CanReturnNoInvoice = context.HasPermission(Permissions.SalesReturnNoInvoice);
        return View();
    }

    [HttpGet]
    public async Task<IActionResult> SearchProducts(string? q, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return Json(Array.Empty<object>());
        }

        var items = await catalog.QuickSearchAsync(q.Trim(), 12, ct);
        return Json(items.Select(p => new
        {
            p.Id,
            p.Code,
            p.NameAr,
            p.NameEn,
            p.OfficialPrice,
            Units = p.Units.Select(u => new { u.Id, u.Name, u.Factor }).ToList(),
        }));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateSalesReturnRequest request, CancellationToken ct)
    {
        var result = await createReturn.Handle(request, ct);
        if (!result.IsSuccess)
        {
            int status = result.Error!.Type switch
            {
                ErrorType.Forbidden => StatusCodes.Status403Forbidden,
                ErrorType.NotFound => StatusCodes.Status404NotFound,
                ErrorType.Conflict => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest,
            };
            return StatusCode(status, new { error = result.Error.Message });
        }

        return Json(new
        {
            id = result.Value!.Id,
            number = result.Value.Number,
            message = localizer.Pick($"تم تسجيل مرتجع البيع {result.Value.Number}", $"Created sales return {result.Value.Number}"),
            redirectUrl = Url.Action(nameof(Details), new { id = result.Value.Id }),
        });
    }
}
