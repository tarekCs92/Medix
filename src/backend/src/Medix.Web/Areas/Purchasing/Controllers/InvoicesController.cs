using Medix.Infrastructure.Auth;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Purchasing.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Purchasing.Models;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Purchasing.Controllers;

[Area("Purchasing")]
public sealed class InvoicesController(
    ListPurchaseInvoicesHandler listInvoices,
    GetPurchaseInvoiceHandler getInvoice,
    CreatePurchaseInvoiceHandler createInvoice,
    UpdatePurchaseInvoiceHandler updateInvoice,
    PostPurchaseInvoiceHandler postInvoice,
    CancelPurchaseInvoiceHandler cancelInvoice,
    ListSuppliersHandler listSuppliers,
    GetPurchaseOrderHandler getOrder,
    GetSupplierPricesHandler supplierPrices,
    IInventoryPoster inventory,
    IBranchDirectory branches,
    ICatalogLookup catalogLookup) : Controller
{
    public const string CashOutsideShiftWarning =
        "مفيش وردية مفتوحة باسمك، فالمبلغ الكاش اتسجل على الموزع بس مش ظاهر في أي درج. لو اتدفع من الدرج، سجّله مصروف في الوردية.";

    [HasPermission(Permissions.PurchasingView)]
    public async Task<IActionResult> Index(Guid? supplierId, string? status, string? search, int page = 1, CancellationToken ct = default)
    {
        ViewBag.SupplierId = supplierId;
        ViewBag.Status = status;
        ViewBag.Search = search;
        ViewBag.Suppliers = await listSuppliers.Handle(null, null, ct);
        return View(await listInvoices.Handle(supplierId, status, search, page, 30, ct));
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingView)]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var result = await getInvoice.Handle(id, ct);
        return result.IsSuccess ? View(result.Value) : NotFound();
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Create(Guid? orderId, CancellationToken ct)
    {
        var model = new PurchaseInvoiceFormViewModel { InvoiceDate = CairoTime.Today(DateTimeOffset.UtcNow) };
        if (orderId is { } id)
        {
            var order = await getOrder.Handle(id, ct);
            if (!order.IsSuccess)
            {
                return NotFound();
            }

            await FillFromOrderAsync(model, order.Value!, ct);
        }

        return await FormAsync(model, ct);
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Create(PurchaseInvoiceFormViewModel model, CancellationToken ct)
    {
        var req = ToRequest(model);
        foreach (var failure in new SavePurchaseInvoiceValidator().Validate(req).Errors.DistinctBy(e => e.ErrorMessage).Take(5))
        {
            ModelState.AddModelError(string.Empty, failure.ErrorMessage);
        }

        if (!ModelState.IsValid)
        {
            return await FormAsync(model, ct);
        }

        var result = await createInvoice.Handle(req, ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return await FormAsync(model, ct);
        }

        if (string.Equals(model.SubmitAction, "post", StringComparison.OrdinalIgnoreCase))
        {
            var posted = await postInvoice.Handle(result.Value!.Id, ct);
            if (!posted.IsSuccess)
            {
                TempData["Error"] = $"الفاتورة اتحفظت كمسودة لكن فشل الترحيل: {posted.Error!.Message}";
                return RedirectToAction(nameof(Details), new { id = result.Value.Id });
            }

            TempData["Success"] = $"تم حفظ وترحيل الفاتورة برقم {posted.Value!.Number}.";
            WarnCashOutsideShift(posted.Value);
            return RedirectToAction(nameof(Details), new { id = posted.Value.Id });
        }

        TempData["Success"] = "تم حفظ فاتورة الشراء كمسودة.";
        return RedirectToAction(nameof(Details), new { id = result.Value!.Id });
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var result = await getInvoice.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        var inv = result.Value!;
        if (inv.Status != Medix.Modules.Purchasing.Domain.PurchaseInvoiceStatus.Draft)
        {
            TempData["Error"] = "الفاتورة المرحّلة أو الملغاة غير قابلة للتعديل.";
            return RedirectToAction(nameof(Details), new { id });
        }

        return await FormAsync(new PurchaseInvoiceFormViewModel
        {
            Id = inv.Id,
            Number = inv.Number,
            SupplierId = inv.SupplierId,
            SupplierInvoiceNo = inv.SupplierInvoiceNo,
            InvoiceDate = inv.InvoiceDate,
            DueDate = inv.DueDate,
            PaymentType = inv.PaymentType,
            InvoiceDiscount = inv.InvoiceDiscount,
            PaidAmount = inv.PaidAmount,
            Notes = inv.Notes,
            PurchaseOrderId = inv.PurchaseOrderId,
            Lines = inv.Lines.Select(l => new PurchaseInvoiceLineVm
            {
                ProductId = l.ProductId,
                ProductName = $"{l.ProductNameAr} ({l.ProductCode})",
                UnitId = l.UnitId,
                Qty = l.Qty,
                BonusQty = l.BonusQty,
                UnitCost = l.UnitCost,
                DiscountPct = l.DiscountPct,
                DiscountAmount = l.DiscountAmount,
                TaxRate = l.TaxRate,
                BatchNo = l.BatchNo,
                ExpiryDate = l.ExpiryDate,
                SellPrice = l.SellPrice,
            }).ToList(),
        }, ct);
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Edit(Guid id, PurchaseInvoiceFormViewModel model, CancellationToken ct)
    {
        model.Id = id;
        var req = ToRequest(model);
        foreach (var failure in new SavePurchaseInvoiceValidator().Validate(req).Errors.DistinctBy(e => e.ErrorMessage).Take(5))
        {
            ModelState.AddModelError(string.Empty, failure.ErrorMessage);
        }

        if (!ModelState.IsValid)
        {
            return await FormAsync(model, ct);
        }

        var result = await updateInvoice.Handle(id, req, ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return await FormAsync(model, ct);
        }

        if (string.Equals(model.SubmitAction, "post", StringComparison.OrdinalIgnoreCase))
        {
            var posted = await postInvoice.Handle(id, ct);
            if (!posted.IsSuccess)
            {
                TempData["Error"] = $"التعديلات اتحفظت لكن فشل الترحيل: {posted.Error!.Message}";
                return RedirectToAction(nameof(Details), new { id });
            }

            TempData["Success"] = $"تم تحديث وترحيل الفاتورة برقم {posted.Value!.Number}.";
            WarnCashOutsideShift(posted.Value);
            return RedirectToAction(nameof(Details), new { id });
        }

        TempData["Success"] = "تم تحديث المسودة.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Post(Guid id, CancellationToken ct)
    {
        var result = await postInvoice.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] =
            result.IsSuccess ? $"تم ترحيل الفاتورة برقم {result.Value!.Number}." : result.Error!.Message;
        if (result.IsSuccess)
        {
            WarnCashOutsideShift(result.Value!);
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        var result = await cancelInvoice.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] =
            result.IsSuccess ? "تم إلغاء المسودة." : result.Error!.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingView)]
    public async Task<IActionResult> LookupProduct(string q, CancellationToken ct) =>
        Json(string.IsNullOrWhiteSpace(q) ? [] : await catalogLookup.QuickSearchAsync(q, 10, ct));

    /// <summary>Last sell price in stock and the last purchase from every supplier.</summary>
    [HttpGet]
    [HasPermission(Permissions.PurchasingView)]
    public async Task<IActionResult> ProductPrices(Guid productId, CancellationToken ct) => Json(new
    {
        lastSellPrice = (await LastSellPricesAsync([productId], ct)).TryGetValue(productId, out decimal price) ? price : (decimal?)null,
        suppliers = await supplierPrices.Handle([productId], ct),
    });

    private void WarnCashOutsideShift(PurchaseInvoiceDetailDto invoice)
    {
        if (invoice.CashOutsideShift)
        {
            TempData["Error"] = CashOutsideShiftWarning;
        }
    }

    /// <summary>The form with what only the server knows: product names, units, and the linked order.</summary>
    private async Task<IActionResult> FormAsync(PurchaseInvoiceFormViewModel model, CancellationToken ct)
    {
        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        model.Lines = (model.Lines ?? []).Where(l => l.ProductId != Guid.Empty).ToList();
        var products = await catalogLookup.GetProductsByIdsAsync(model.Lines.Select(l => l.ProductId).Distinct().ToList(), ct);
        foreach (var line in model.Lines)
        {
            if (products.TryGetValue(line.ProductId, out var p))
            {
                line.ProductName = $"{p.NameAr} ({p.Code})";
                line.Units = p.Units;
                line.PriceUnitFactor = p.PriceUnitFactor;
                line.TrackExpiry = p.TrackExpiry;
            }
        }

        if (model.PurchaseOrderId is { } orderId && model.PurchaseOrderNumber is null)
        {
            var order = await getOrder.Handle(orderId, ct);
            model.PurchaseOrderNumber = order.Value?.Number;
        }

        return View("Form", model);
    }

    private async Task FillFromOrderAsync(PurchaseInvoiceFormViewModel model, PurchaseOrderDetailDto order, CancellationToken ct)
    {
        model.SupplierId = order.SupplierId;
        model.PurchaseOrderId = order.Id;
        model.PurchaseOrderNumber = order.Number;

        var ids = order.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await catalogLookup.GetProductsByIdsAsync(ids, ct);
        var sellPrices = await LastSellPricesAsync(ids, ct);
        var last = (await supplierPrices.Handle(ids, ct)).Where(p => p.SupplierId == order.SupplierId).ToDictionary(p => p.ProductId);
        foreach (var line in order.Lines.Where(l => l.RemainingQty > 0m && products.ContainsKey(l.ProductId)))
        {
            var p = products[line.ProductId];
            decimal toLineUnit = (decimal)line.UnitFactor / Math.Max(1, p.PriceUnitFactor);
            last.TryGetValue(p.Id, out var price);
            model.Lines.Add(new PurchaseInvoiceLineVm
            {
                ProductId = p.Id,
                UnitId = line.UnitId,
                Qty = line.RemainingQty,
                UnitCost = decimal.Round((price?.UnitCost ?? p.OfficialPrice) * toLineUnit ?? line.UnitCost, 4),
                DiscountPct = price?.DiscountPct ?? 0m,
                TaxRate = p.TaxRate,
                BatchNo = "-",
                SellPrice = p.OfficialPrice ?? sellPrices.GetValueOrDefault(p.Id),
            });
        }
    }

    private async Task<Dictionary<Guid, decimal>> LastSellPricesAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        return branch is null
            ? []
            : (await inventory.ListRecentBatchesAsync(branch.Id, productIds, 1, ct))
                .Where(b => b.Value.Count > 0).ToDictionary(b => b.Key, b => b.Value[0].SellPrice);
    }

    private static SavePurchaseInvoiceRequest ToRequest(PurchaseInvoiceFormViewModel model) => new(
        null,
        model.SupplierId,
        model.SupplierInvoiceNo,
        model.InvoiceDate,
        model.DueDate,
        model.PaymentType,
        model.InvoiceDiscount,
        model.PaidAmount,
        model.Notes,
        (model.Lines ?? [])
            .Where(l => l.ProductId != Guid.Empty && l.UnitId != Guid.Empty)
            .Select(l => new PurchaseInvoiceLineInput(
                l.ProductId, l.UnitId, l.Qty, l.BonusQty, l.UnitCost,
                l.DiscountPct, l.DiscountAmount, l.TaxRate, l.BatchNo, l.ExpiryDate, l.SellPrice))
            .ToList(),
        model.PurchaseOrderId);
}
