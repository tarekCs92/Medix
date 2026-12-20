using Medix.Infrastructure.Auth;
using Medix.Modules.Catalog.Contracts;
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
    ICatalogLookup catalogLookup) : Controller
{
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
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        return View(new PurchaseInvoiceFormViewModel());
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Create(PurchaseInvoiceFormViewModel model, CancellationToken ct)
    {
        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        var req = ToRequest(model);
        if (req.Lines.Count == 0)
        {
            ModelState.AddModelError(string.Empty, "لازم تضيف صنف واحد على الأقل للفاتورة");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await createInvoice.Handle(req, ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View(model);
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

        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        return View(new PurchaseInvoiceFormViewModel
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
            Lines = inv.Lines.Select(l => new PurchaseInvoiceLineVm
            {
                ProductId = l.ProductId,
                ProductName = $"{l.ProductNameAr} ({l.ProductCode})",
                UnitId = l.UnitId,
                UnitName = l.UnitName,
                UnitFactor = l.UnitFactor,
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
        });
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Edit(Guid id, PurchaseInvoiceFormViewModel model, CancellationToken ct)
    {
        model.Id = id;
        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        var req = ToRequest(model);
        if (req.Lines.Count == 0)
        {
            ModelState.AddModelError(string.Empty, "لازم تضيف صنف واحد على الأقل للفاتورة");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await updateInvoice.Handle(id, req, ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View(model);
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
        Json(await catalogLookup.QuickSearchAsync(q, 10, ct));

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
            .ToList());
}
