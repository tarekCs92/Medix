using Medix.Infrastructure.Auth;
using Medix.Modules.Purchasing.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Purchasing.Models;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Purchasing.Controllers;

[Area("Purchasing")]
public sealed class PaymentsController(
    ListSupplierPaymentsHandler listPayments,
    CreateSupplierPaymentHandler createPayment,
    ListSuppliersHandler listSuppliers) : Controller
{
    [HasPermission(Permissions.PurchasingView)]
    public async Task<IActionResult> Index(Guid? supplierId, int page = 1, CancellationToken ct = default)
    {
        ViewBag.SupplierId = supplierId;
        ViewBag.Suppliers = await listSuppliers.Handle(null, null, ct);
        return View(await listPayments.Handle(supplierId, page, 30, ct));
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Create(Guid? supplierId, CancellationToken ct)
    {
        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        return View(new SupplierPaymentFormViewModel { SupplierId = supplierId ?? Guid.Empty });
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Create(SupplierPaymentFormViewModel model, CancellationToken ct)
    {
        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await createPayment.Handle(
            new CreateSupplierPaymentRequest(null, model.SupplierId, model.Amount, model.Method, model.Reference, model.Notes),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View(model);
        }

        TempData["Success"] = $"تم تسجيل السداد برقم {result.Value!.Number}.";
        if (result.Value.CashOutsideShift)
        {
            TempData["Error"] = InvoicesController.CashOutsideShiftWarning;
        }

        return RedirectToAction(nameof(Index));
    }
}
