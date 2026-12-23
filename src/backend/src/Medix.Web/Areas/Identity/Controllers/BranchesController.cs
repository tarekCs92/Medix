using Medix.Infrastructure.Auth;
using Medix.Modules.Identity.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Identity.Models;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Identity.Controllers;

[Area("Identity")]
[HasPermission(Permissions.SettingsManage)]
public sealed class BranchesController(
    ListBranchesHandler listBranches,
    GetBranchHandler getBranch,
    CreateBranchHandler createBranch,
    UpdateBranchHandler updateBranch) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(await listBranches.Handle(ct));

    [HttpGet]
    public IActionResult Create() => View("Form", new BranchFormViewModel());

    [HttpPost]
    public async Task<IActionResult> Create(BranchFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        var result = await createBranch.Handle(
            new CreateBranchRequest(
                model.Code, model.Name, model.Address, model.City, model.Area,
                model.Phone, model.OperationMode, model.IsMain, model.BuildSettings()),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View("Form", model);
        }

        TempData["Success"] = "تمت إضافة الفرع بنجاح.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var result = await getBranch.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        var b = result.Value!;
        var model = new BranchFormViewModel
        {
            Id = b.Id,
            Code = b.Code,
            Name = b.Name,
            Address = b.Address,
            City = b.City,
            Area = b.Area,
            Phone = b.Phone,
            OperationMode = b.OperationMode,
            IsMain = b.IsMain,
            IsActive = b.IsActive,
        };
        model.LoadSettings(b.Settings);
        return View("Form", model);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, BranchFormViewModel model, CancellationToken ct)
    {
        model.Id = id;
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        var result = await updateBranch.Handle(
            id,
            new UpdateBranchRequest(
                model.Name, model.Address, model.City, model.Area, model.Phone,
                model.OperationMode, model.IsMain, model.IsActive, model.BuildSettings()),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View("Form", model);
        }

        TempData["Success"] = "تم حفظ بيانات الفرع.";
        return RedirectToAction(nameof(Index));
    }
}
