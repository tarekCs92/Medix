using Medix.Infrastructure.Auth;
using Medix.Modules.Sales.Features;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Sales.Controllers;

[Area("Sales")]
[HasPermission(Permissions.SalesSell)]
public sealed class InvoicesController(
    ListSalesInvoicesHandler listInvoices,
    GetSaleInvoiceHandler getInvoice) : Controller
{
    public async Task<IActionResult> Index(string? search, Guid? shiftId, DateOnly? from, DateOnly? to, int page = 1, CancellationToken ct = default)
    {
        ViewBag.Search = search;
        ViewBag.ShiftId = shiftId;
        ViewBag.From = from;
        ViewBag.To = to;
        return View(await listInvoices.Handle(null, shiftId, search, page, 50, ct, from, to));
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var result = await getInvoice.Handle(id, ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
            return RedirectToAction(nameof(Index));
        }

        return View(result.Value);
    }
}
