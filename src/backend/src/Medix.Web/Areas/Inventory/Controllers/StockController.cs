using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Excel;
using Medix.Modules.Inventory.Features;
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
    ImportOpeningStockHandler importOpening,
    IUiLocalizer localizer) : Controller
{
    [HasPermission(Permissions.InventoryView)]
    public async Task<IActionResult> Index(
        string? search,
        string? expiryStatus,
        bool onlyInStock = true,
        int page = 1,
        CancellationToken ct = default)
    {
        ViewBag.Search = search;
        ViewBag.ExpiryStatus = expiryStatus;
        ViewBag.OnlyInStock = onlyInStock;
        return View(await listStock.Handle(null, search, onlyInStock, expiryStatus, true, page, 50, ct));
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
    public async Task<IActionResult> Shortages(bool includeAllZeroStock = false, CancellationToken ct = default)
    {
        ViewBag.IncludeAllZeroStock = includeAllZeroStock;
        return View(await reorderReport.Handle(null, includeAllZeroStock, ct));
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
