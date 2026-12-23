using Medix.Infrastructure.Auth;
using Medix.Modules.Purchasing.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Purchasing.Models;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Purchasing.Controllers;

[Area("Purchasing")]
public sealed class SuppliersController(
    ListSuppliersHandler listSuppliers,
    GetSupplierHandler getSupplier,
    GetSupplierStatementHandler getStatement,
    CreateSupplierHandler createSupplier,
    UpdateSupplierHandler updateSupplier) : Controller
{
    [HasPermission(Permissions.PurchasingView)]
    public async Task<IActionResult> Index(string? search, CancellationToken ct)
    {
        ViewBag.Search = search;
        return View(await listSuppliers.Handle(search, null, ct));
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingPost)]
    public IActionResult Create() => View("Form", new SupplierFormViewModel());

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Create(SupplierFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        var result = await createSupplier.Handle(
            new CreateSupplierRequest(
                model.Name, model.Phone, model.Address, model.ContactPerson,
                model.TaxRegNo, model.PaymentTermsDays, model.Notes, model.OpeningBalance),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View("Form", model);
        }

        TempData["Success"] = "تمت إضافة الموزع بنجاح.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var result = await getSupplier.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        var s = result.Value!;
        return View("Form", new SupplierFormViewModel
        {
            Id = s.Id,
            Name = s.Name,
            Phone = s.Phone,
            Address = s.Address,
            ContactPerson = s.ContactPerson,
            TaxRegNo = s.TaxRegNo,
            PaymentTermsDays = s.PaymentTermsDays,
            Notes = s.Notes,
            IsActive = s.IsActive,
        });
    }

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    public async Task<IActionResult> Edit(Guid id, SupplierFormViewModel model, CancellationToken ct)
    {
        model.Id = id;
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        var result = await updateSupplier.Handle(
            id,
            new UpdateSupplierRequest(
                model.Name, model.Phone, model.Address, model.ContactPerson,
                model.TaxRegNo, model.PaymentTermsDays, model.Notes, model.IsActive),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View("Form", model);
        }

        TempData["Success"] = "تم تحديث بيانات الموزع.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [HasPermission(Permissions.PurchasingView)]
    public async Task<IActionResult> Statement(Guid id, CancellationToken ct)
    {
        var result = await getStatement.Handle(id, ct);
        return result.IsSuccess ? View(result.Value) : NotFound();
    }
}
