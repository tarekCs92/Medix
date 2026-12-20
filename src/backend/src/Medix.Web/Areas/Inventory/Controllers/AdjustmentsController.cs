using Medix.Infrastructure.Auth;
using Medix.Modules.Inventory.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Inventory.Models;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Inventory.Controllers;

[Area("Inventory")]
public sealed class AdjustmentsController(
    ListAdjustmentsHandler listAdjustments,
    GetAdjustmentHandler getAdjustment,
    CreateAdjustmentHandler createAdjustment,
    PostAdjustmentHandler postAdjustment,
    CancelAdjustmentHandler cancelAdjustment,
    ListStockByBatchHandler listStock,
    IUiLocalizer localizer) : Controller
{
    [HasPermission(Permissions.InventoryView)]
    public async Task<IActionResult> Index(string? reason, string? status, int page = 1, CancellationToken ct = default)
    {
        ViewBag.Reason = reason;
        ViewBag.Status = status;
        return View(await listAdjustments.Handle(reason, status, page, 30, ct));
    }

    [HttpGet]
    [HasPermission(Permissions.InventoryView)]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var result = await getAdjustment.Handle(id, ct);
        return result.IsSuccess ? View(result.Value) : NotFound();
    }

    [HttpGet]
    [HasPermission(Permissions.InventoryAdjust)]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        ViewBag.Batches = (await listStock.Handle(null, null, false, null, true, 1, 200, ct)).Items;
        return View(new CreateAdjustmentViewModel());
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryAdjust)]
    public async Task<IActionResult> Create(CreateAdjustmentViewModel model, CancellationToken ct)
    {
        ViewBag.Batches = (await listStock.Handle(null, null, false, null, true, 1, 200, ct)).Items;
        if (model.QtyBase == 0)
        {
            ModelState.AddModelError(nameof(model.QtyBase), localizer.Pick("الكمية مينفعش تكون صفر", "Quantity cannot be zero"));
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await createAdjustment.Handle(
            new CreateAdjustmentRequest(null, model.Reason, model.Notes, [new AdjustmentLineInput(model.BatchId, model.QtyBase)]),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View(model);
        }

        TempData["Success"] = localizer.Pick("تم حفظ مسودة التسوية.", "Adjustment draft saved.");
        return RedirectToAction(nameof(Details), new { id = result.Value!.Id });
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryAdjust)]
    public async Task<IActionResult> Post(Guid id, CancellationToken ct)
    {
        var result = await postAdjustment.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick($"تم ترحيل التسوية برقم {result.Value!.Number}.", $"Adjustment posted: {result.Value!.Number}.")
            : result.Error!.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryAdjust)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        var result = await cancelAdjustment.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick("تم إلغاء المسودة.", "Draft cancelled.")
            : result.Error!.Message;
        return RedirectToAction(nameof(Details), new { id });
    }
}
