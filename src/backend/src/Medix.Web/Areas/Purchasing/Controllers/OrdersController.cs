using Medix.Infrastructure.Auth;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Purchasing.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Purchasing.Controllers;

public sealed record OrderFromShortagesLine(Guid ProductId, Guid UnitId, decimal Qty);

public sealed record OrderFromShortagesRequest(Guid SupplierId, IReadOnlyList<OrderFromShortagesLine> Lines);

[Area("Purchasing")]
public sealed class OrdersController(
    ListPurchaseOrdersHandler listOrders,
    GetPurchaseOrderHandler getOrder,
    SavePurchaseOrderHandler saveOrder,
    SetPurchaseOrderStatusHandler setStatus,
    GetSupplierPricesHandler supplierPrices,
    ListSuppliersHandler listSuppliers,
    MarkShortagesOrderedHandler markOrdered,
    ICatalogLookup catalog,
    IUiLocalizer localizer) : Controller
{
    [HasPermission(Permissions.PurchasingView)]
    public async Task<IActionResult> Index(Guid? supplierId, string? status = "open", string? search = null, int page = 1, CancellationToken ct = default)
    {
        ViewBag.SupplierId = supplierId;
        ViewBag.Status = status;
        ViewBag.Search = search;
        ViewBag.Suppliers = await listSuppliers.Handle(null, null, ct);
        return View(await listOrders.Handle(supplierId, status, search, page, 30, ct));
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingView)]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var result = await getOrder.Handle(id, ct);
        return result.IsSuccess ? View(result.Value) : NotFound();
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        return View("Form", null);
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var result = await getOrder.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        if (!result.Value!.IsEditable)
        {
            return RedirectToAction(nameof(Details), new { id });
        }

        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        return View("Form", result.Value);
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Save(Guid? id, [FromBody] SavePurchaseOrderRequest? request, CancellationToken ct) =>
        await SaveAsync(id, request, ct);

    /// <summary>The picked lines of the shortages screen become an order, priced from this supplier's last invoice.</summary>
    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> FromShortages([FromBody] OrderFromShortagesRequest? request, CancellationToken ct)
    {
        if (request?.Lines is null)
        {
            return BadRequest(new { error = localizer.Pick("راجع البيانات.", "Check the data.") });
        }

        var ids = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var last = (await supplierPrices.Handle(ids, ct)).Where(p => p.SupplierId == request.SupplierId).ToDictionary(p => p.ProductId);
        var products = await catalog.GetProductsByIdsAsync(ids, ct);
        var lines = request.Lines.Select(l =>
        {
            decimal cost = 0m;
            if (products.TryGetValue(l.ProductId, out var p) && p.Units.FirstOrDefault(u => u.Id == l.UnitId) is { } unit)
            {
                decimal perPriceUnit = last.TryGetValue(l.ProductId, out var price) ? price.NetCost : p.OfficialPrice ?? 0m;
                cost = perPriceUnit * unit.Factor / Math.Max(1, p.PriceUnitFactor);
            }

            return new PurchaseOrderLineInput(l.ProductId, l.UnitId, l.Qty, decimal.Round(cost, 4));
        }).ToList();

        var response = await SaveAsync(null, new SavePurchaseOrderRequest(null, request.SupplierId, null, null, lines), ct);
        if (response is JsonResult)
        {
            await markOrdered.Handle(ids, ct);
        }

        return response;
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> SetStatus(Guid id, string status, CancellationToken ct)
    {
        var result = await setStatus.Handle(id, status, ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingView)]
    public async Task<IActionResult> Excel(Guid id, CancellationToken ct)
    {
        var result = await getOrder.Handle(id, ct);
        return result.IsSuccess
            ? File(
                PurchaseOrderSheet.BuildXlsx(result.Value!),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"{result.Value!.Number}.xlsx")
            : NotFound();
    }

    private async Task<IActionResult> SaveAsync(Guid? id, SavePurchaseOrderRequest? request, CancellationToken ct)
    {
        if (request is null)
        {
            return BadRequest(new { error = localizer.Pick("راجع البيانات.", "Check the data.") });
        }

        var problem = new SavePurchaseOrderValidator().Validate(request);
        if (!problem.IsValid)
        {
            return BadRequest(new { error = problem.Errors[0].ErrorMessage });
        }

        var result = await saveOrder.Handle(id, request, ct);
        return result.IsSuccess
            ? Json(new { result.Value!.Id, result.Value.Number, redirectUrl = Url.Action(nameof(Details), new { id = result.Value.Id }) })
            : BadRequest(new { error = result.Error!.Message });
    }
}
