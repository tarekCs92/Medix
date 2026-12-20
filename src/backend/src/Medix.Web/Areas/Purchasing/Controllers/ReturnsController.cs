using Medix.Infrastructure.Auth;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Purchasing.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Purchasing.Controllers;

[Area("Purchasing")]
public sealed class ReturnsController(
    ListPurchaseReturnsHandler listReturns,
    GetPurchaseReturnHandler getReturn,
    CreatePurchaseReturnHandler createReturn,
    PostPurchaseReturnHandler postReturn,
    CancelPurchaseReturnHandler cancelReturn,
    ListSuppliersHandler listSuppliers,
    ListStockByBatchHandler listStock,
    ICatalogLookup catalog,
    IUiLocalizer localizer) : Controller
{
    [HasPermission(Permissions.PurchasingView)]
    public async Task<IActionResult> Index(Guid? supplierId, string? status, int page = 1, CancellationToken ct = default)
    {
        ViewBag.SupplierId = supplierId;
        ViewBag.Status = status;
        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        return View(await listReturns.Handle(supplierId, status, page, 50, ct));
    }

    [HasPermission(Permissions.PurchasingView)]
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
    [HasPermission(Permissions.PurchasingReturn)]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        return View();
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingReturn)]
    public async Task<IActionResult> SearchBatches(string? q, CancellationToken ct)
    {
        var page = await listStock.Handle(null, q, true, null, true, 1, 20, ct);
        var prodIds = page.Items.Select(i => i.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(prodIds, ct);

        return Json(page.Items.Select(b =>
        {
            products.TryGetValue(b.ProductId, out var p);
            return new
            {
                b.BatchId,
                b.ProductId,
                b.BatchNo,
                expiryDate = b.ExpiryDate?.ToString("yyyy-MM-dd"),
                b.QtyBase,
                b.UnitCostBase,
                productNameAr = p?.NameAr ?? b.ProductNameAr,
                productNameEn = p?.NameEn ?? b.ProductNameEn,
                units = p?.Units.Select(u => new { u.Id, u.Name, u.Factor }).ToList() ?? [],
            };
        }));
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingReturn)]
    public async Task<IActionResult> Create([FromBody] CreatePurchaseReturnRequest request, CancellationToken ct)
    {
        var result = await createReturn.Handle(request, ct);
        if (!result.IsSuccess)
        {
            return BadRequest(new { error = result.Error!.Message });
        }

        return Json(new
        {
            id = result.Value!.Id,
            redirectUrl = Url.Action(nameof(Details), new { id = result.Value.Id }),
        });
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingReturn)]
    public async Task<IActionResult> Post(Guid id, CancellationToken ct)
    {
        var result = await postReturn.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick($"تم ترحيل مرتجع الشراء {result.Value!.Number}.", $"Posted purchase return {result.Value!.Number}.")
            : result.Error!.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingReturn)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        var result = await cancelReturn.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick("تم إلغاء المسودة.", "Draft cancelled.")
            : result.Error!.Message;
        return RedirectToAction(nameof(Details), new { id });
    }
}
