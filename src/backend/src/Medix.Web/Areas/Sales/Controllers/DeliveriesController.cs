using Medix.Infrastructure.Auth;
using Medix.Modules.Sales.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Sales.Controllers;

[Area("Sales")]
[HasPermission(Permissions.SalesSell)]
public sealed class DeliveriesController(
    ListDeliveriesHandler list,
    DispatchDeliveryHandler dispatch,
    CollectDeliveryHandler collect,
    RefuseDeliveryHandler refuse,
    ITenantContext context,
    TimeProvider clock,
    IUiLocalizer localizer) : Controller
{
    public async Task<IActionResult> Index(bool closed, DateOnly? day, CancellationToken ct)
    {
        var date = day ?? CairoTime.Today(clock.GetUtcNow());
        ViewBag.Closed = closed;
        ViewBag.Day = date;
        ViewBag.Couriers = await list.RecentCouriersAsync(ct);
        ViewBag.CanReturn = context.HasPermission(Permissions.SalesReturn);
        return View(await list.Handle(!closed, date, date, ct));
    }

    [HttpPost]
    public async Task<IActionResult> Dispatch(Guid id, string? courierName, CancellationToken ct)
    {
        var result = await dispatch.Handle(id, new DispatchDeliveryRequest(courierName ?? ""), ct);
        return Done(result.Error, localizer.Pick("الطلب خرج مع المندوب", "Out with the courier"));
    }

    [HttpPost]
    public async Task<IActionResult> Collect(Guid id, string? method, decimal? expectedAmount, CancellationToken ct)
    {
        var result = await collect.Handle(id, new CollectDeliveryRequest(method, expectedAmount), ct);
        return Done(result.Error, result.IsSuccess && result.Value > 0m
            ? localizer.Pick($"الطلب اتسلّم ودخل الوردية {result.Value:0.00}", $"Delivered, {result.Value:0.00} added to the shift")
            : localizer.Pick("الطلب اتسلّم", "Delivered"));
    }

    [HttpPost]
    public async Task<IActionResult> Refuse(Guid id, string? reason, CancellationToken ct)
    {
        var result = await refuse.Handle(id, new RefuseDeliveryRequest(reason), ct);
        return Done(result.Error, localizer.Pick("الأصناف رجعت للمخزون بمرتجع ", "Goods are back in stock, return ") + (result.IsSuccess ? result.Value!.Number : ""));
    }

    private IActionResult Done(Error? error, string success)
    {
        TempData[error is null ? "Success" : "Error"] = error?.Message ?? success;
        return RedirectToAction(nameof(Index));
    }
}
