using Medix.Infrastructure.Auth;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Inventory.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Inventory.Models;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Inventory.Controllers;

[Area("Inventory")]
public sealed class CountsController(
    ListStockCountsHandler listCounts,
    GetStockCountHandler getCount,
    StartStockCountHandler startCount,
    UpdateStockCountLinesHandler updateLines,
    PostStockCountHandler postCount,
    CancelStockCountHandler cancelCount,
    ListCategoriesHandler listCategories,
    ListShelvesHandler listShelves,
    IUiLocalizer localizer) : Controller
{
    [HasPermission(Permissions.InventoryView)]
    public async Task<IActionResult> Index(string? status, int page = 1, CancellationToken ct = default)
    {
        ViewBag.Status = status;
        return View(await listCounts.Handle(status, page, 30, ct));
    }

    [HttpGet]
    [HasPermission(Permissions.InventoryView)]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var result = await getCount.Handle(id, ct);
        return result.IsSuccess ? View(result.Value) : NotFound();
    }

    [HttpGet]
    [HasPermission(Permissions.InventoryCount)]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        ViewBag.Categories = await listCategories.Handle(ct);
        ViewBag.Shelves = await listShelves.Handle(null, ct);
        return View(new StartStockCountViewModel());
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryCount)]
    public async Task<IActionResult> Create(StartStockCountViewModel model, CancellationToken ct)
    {
        ViewBag.Categories = await listCategories.Handle(ct);
        ViewBag.Shelves = await listShelves.Handle(null, ct);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await startCount.Handle(
            new StartStockCountRequest(null, model.Scope, model.CategoryId, null, model.Notes, model.Shelf),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View(model);
        }

        TempData["Success"] = localizer.Pick("تم بدء جلسة الجرد.", "Stock count session started.");
        return RedirectToAction(nameof(Details), new { id = result.Value!.Id });
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryCount)]
    public async Task<IActionResult> SaveLines(Guid id, List<CountLineUpdateInput> lines, CancellationToken ct)
    {
        var result = await updateLines.Handle(id, new UpdateStockCountLinesRequest(lines ?? []), ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick("تم حفظ الكميات المعدودة.", "Counted quantities saved.")
            : result.Error!.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryCount)]
    public async Task<IActionResult> Post(Guid id, CancellationToken ct)
    {
        var result = await postCount.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick($"تم ترحيل الجرد برقم {result.Value!.Number}.", $"Stock count posted: {result.Value!.Number}.")
            : result.Error!.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryCount)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        var result = await cancelCount.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick("تم إلغاء الجرد.", "Stock count cancelled.")
            : result.Error!.Message;
        return RedirectToAction(nameof(Details), new { id });
    }
}
