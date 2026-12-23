using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Excel;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Purchasing.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Inventory.Controllers;

[Area("Inventory")]
public sealed class StockController(
    ListStockByBatchHandler listStock,
    ToggleBatchBlockHandler toggleBlock,
    RebuildStockBalancesHandler rebuildBalances,
    GetExpiryAlertsHandler expiryAlerts,
    GetReorderReportHandler reorderReport,
    ListShortageNotesHandler listNotes,
    AddShortageNoteHandler addNote,
    SetShortageNoteStatusHandler setNoteStatus,
    ImportOpeningStockHandler importOpening,
    ListShelvesHandler listShelves,
    SetShelfHandler setShelf,
    ListSuppliersHandler listSuppliers,
    GetOnOrderHandler onOrder,
    IUiLocalizer localizer) : Controller
{
    [HasPermission(Permissions.InventoryView)]
    public async Task<IActionResult> Index(
        string? search,
        string? expiryStatus,
        bool onlyInStock = true,
        string? shelf = null,
        int page = 1,
        CancellationToken ct = default)
    {
        ViewBag.Search = search;
        ViewBag.ExpiryStatus = expiryStatus;
        ViewBag.OnlyInStock = onlyInStock;
        ViewBag.Shelf = shelf;
        ViewBag.Shelves = await listShelves.Handle(null, ct);
        return View(await listStock.Handle(null, search, onlyInStock, expiryStatus, true, page, 50, ct, shelf));
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryAdjust)]
    public async Task<IActionResult> SetShelf([FromBody] SetShelfRequest? request, CancellationToken ct)
    {
        if (request?.ProductIds is null || request.ProductIds.Count is 0 or > 1000 || request.Shelf?.Length > 40)
        {
            return BadRequest(new { error = localizer.Pick("اسم الرف لحد 40 حرف.", "A shelf name has up to 40 characters.") });
        }

        var result = await setShelf.Handle(request, ct);
        return result.IsSuccess ? Json(new { shelf = result.Value }) : BadRequest(new { error = result.Error!.Message });
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryAdjust)]
    public async Task<IActionResult> ToggleBlock(Guid id, string? returnUrl, CancellationToken ct)
    {
        var result = await toggleBlock.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? (result.Value
                ? localizer.Pick("تم حظر التشغيلة بنجاح.", "Batch blocked.")
                : localizer.Pick("تم إلغاء حظر التشغيلة.", "Batch unblocked."))
            : result.Error!.Message;

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryAdjust)]
    public async Task<IActionResult> RebuildBalances(CancellationToken ct)
    {
        var result = await rebuildBalances.Handle(null, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick(
                $"تمت إعادة الحساب: فحص {result.Value!.CheckedBatches} تشغيلة، إصلاح {result.Value.FixedBatches}.",
                $"Rebuild done: checked {result.Value!.CheckedBatches} batches, fixed {result.Value.FixedBatches}.")
            : result.Error!.Message;
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.InventoryView)]
    public async Task<IActionResult> ExpiryAlerts(CancellationToken ct) =>
        View(await expiryAlerts.Handle(null, ct));

    [HasPermission(Permissions.InventoryView)]
    public async Task<IActionResult> Shortages(
        bool includeAllZeroStock = false,
        int coverDays = GetReorderReportHandler.DefaultCoverDays,
        bool showDone = false,
        CancellationToken ct = default)
    {
        ViewBag.IncludeAllZeroStock = includeAllZeroStock;
        ViewBag.CoverDays = Math.Clamp(coverDays, 1, 90);
        ViewBag.ShowDone = showDone;
        ViewBag.Notes = await listNotes.Handle(null, showDone, ct);
        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        ViewBag.OnOrder = await onOrder.Handle(null, ct);
        return View(await reorderReport.Handle(null, includeAllZeroStock, ct, coverDays));
    }

    [HttpGet]
    [HasPermission(Permissions.InventoryView)]
    public async Task<IActionResult> ShortagesExcel(
        bool includeAllZeroStock = false,
        int coverDays = GetReorderReportHandler.DefaultCoverDays,
        CancellationToken ct = default)
    {
        var items = await reorderReport.Handle(null, includeAllZeroStock, ct, coverDays);
        return File(
            ReorderSheetGenerator.BuildXlsx(items),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"medix-reorder-{CairoTime.Today(DateTimeOffset.UtcNow):yyyy-MM-dd}.xlsx");
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryView)]
    public async Task<IActionResult> AddShortageNote(string itemName, string? customerName, string? customerPhone, CancellationToken ct)
    {
        var result = string.IsNullOrWhiteSpace(itemName) || itemName.Trim().Length > 200 || customerName?.Trim().Length > 120 || customerPhone?.Trim().Length > 32
            ? Error.Validation("inventory.shortage_invalid", localizer.Pick("اكتب اسم الصنف، وراجع طول البيانات.", "Enter the item name and check the lengths."))
            : await addNote.Handle(new AddShortageNoteRequest(null, itemName, customerName, customerPhone), ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
        }

        return RedirectToAction(nameof(Shortages), null, "notebook");
    }

    [HttpPost]
    [HasPermission(Permissions.InventoryView)]
    public async Task<IActionResult> SetShortageStatus(Guid id, string status, CancellationToken ct)
    {
        var result = await setNoteStatus.Handle(id, status, ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
        }

        return RedirectToAction(nameof(Shortages), null, "notebook");
    }

    [HttpGet]
    [HasPermission(Permissions.InventoryAdjust)]
    public IActionResult OpeningImport() => View();

    [HttpPost]
    [HasPermission(Permissions.InventoryAdjust)]
    [RequestSizeLimit(ExcelRowReader.MaxImportBytes)]
    public async Task<IActionResult> OpeningImport(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            ViewBag.Error = localizer.Pick("اختر ملف Excel (.xlsx) أو CSV.", "Select an Excel (.xlsx) or CSV file.");
            return View();
        }

        await using var stream = file.OpenReadStream();
        var result = await importOpening.Handle(null, stream, file.FileName, ct);
        if (!result.IsSuccess)
        {
            ViewBag.Error = result.Error!.Message;
            return View();
        }

        ViewBag.ImportResult = result.Value;
        return View();
    }

    [HttpGet]
    [HasPermission(Permissions.InventoryAdjust)]
    public IActionResult DownloadTemplate() =>
        File(
            OpeningStockTemplateGenerator.BuildXlsx(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "medix-opening-stock-template.xlsx");
}
