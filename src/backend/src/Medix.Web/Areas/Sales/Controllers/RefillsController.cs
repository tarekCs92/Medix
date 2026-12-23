using Medix.Infrastructure.Auth;
using Medix.Modules.Customers.Features;
using Medix.Modules.Sales.Features;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Sales.Controllers;

/// <summary>Monthly medicines: who is due, remind them, and open the sale with everything in the cart.</summary>
[Area("Sales")]
[HasPermission(Permissions.SalesSell)]
public sealed class RefillsController(
    ListRefillsHandler list,
    SaveRefillsHandler save,
    MarkRemindedHandler markReminded,
    GetSaleInvoiceHandler getInvoice,
    TimeProvider clock) : Controller
{
    public async Task<IActionResult> Index(int days = PosController.RefillDaysAhead, CancellationToken ct = default)
    {
        days = Math.Clamp(days, 0, 60);
        ViewBag.Days = days;
        ViewBag.Today = CairoTime.Today(clock.GetUtcNow());
        return View(await list.DueAsync(DueBy(days), ct));
    }

    /// <param name="invoiceId">Suggests the items of this invoice on top of what is saved.</param>
    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, Guid? invoiceId, CancellationToken ct)
    {
        var result = await list.ForCustomerAsync(id, ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
            return RedirectToAction(nameof(Index));
        }

        if (invoiceId is { } source)
        {
            var invoice = await getInvoice.Handle(source, ct);
            if (invoice.IsSuccess && invoice.Value!.CustomerId == id)
            {
                ViewBag.Suggested = invoice.Value.Lines
                    .GroupBy(l => (l.ProductId, l.UnitId))
                    .Select(g => new { g.Key.ProductId, g.Key.UnitId, Qty = g.Sum(l => l.Qty) })
                    .ToList();
            }
        }

        return View(result.Value);
    }

    [HttpPost]
    public async Task<IActionResult> Save(Guid id, [FromBody] SaveRefillsRequest request, CancellationToken ct)
    {
        if (request?.Lines is null)
        {
            return BadRequest(new { error = "البيانات غير صحيحة" });
        }

        var result = await save.Handle(id, request, ct);
        return result.IsSuccess
            ? Json(new { redirectUrl = Url.Action(nameof(Index)) })
            : BadRequest(new { code = result.Error!.Code, error = result.Error.Message });
    }

    [HttpPost]
    public async Task<IActionResult> Reminded(Guid id, int days, CancellationToken ct)
    {
        var result = await markReminded.Handle(id, DueBy(Math.Clamp(days, 0, 60)), ct);
        return result.IsSuccess ? NoContent() : BadRequest(new { error = result.Error!.Message });
    }

    private DateOnly DueBy(int days) => CairoTime.Today(clock.GetUtcNow()).AddDays(days);
}
