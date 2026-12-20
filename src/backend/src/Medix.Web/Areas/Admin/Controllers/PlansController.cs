using Medix.Infrastructure.Auth;
using Medix.Modules.Platform.Features;
using Medix.Web.Areas.Admin.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Policy = MedixPolicies.PlatformAdmin, AuthenticationSchemes = MedixAuth.AdminCookieScheme)]
public sealed class PlansController(
    ListPlansHandler listPlans,
    GetPlanHandler getPlan,
    CreatePlanHandler createPlan,
    UpdatePlanHandler updatePlan) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(await listPlans.Handle(ct));

    [HttpGet]
    public IActionResult Create() => View(new PlanFormViewModel());

    [HttpPost]
    public async Task<IActionResult> Create(PlanFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await createPlan.Handle(
            new CreatePlanRequest(model.Code, model.NameAr, model.NameEn, model.MaxBranches, model.Features, model.MonthlyPricePerBranch, model.IsActive),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View(model);
        }

        TempData["Success"] = "تمت إضافة الباقة بنجاح.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var result = await getPlan.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        var p = result.Value!;
        return View(new PlanFormViewModel
        {
            Id = p.Id,
            Code = p.Code,
            NameAr = p.NameAr,
            NameEn = p.NameEn,
            MaxBranches = p.MaxBranches,
            MonthlyPricePerBranch = p.MonthlyPricePerBranch,
            Features = p.Features,
            IsActive = p.IsActive,
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, PlanFormViewModel model, CancellationToken ct)
    {
        model.Id = id;
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await updatePlan.Handle(
            id,
            new UpdatePlanRequest(model.NameAr, model.NameEn, model.MaxBranches, model.Features, model.MonthlyPricePerBranch, model.IsActive),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View(model);
        }

        TempData["Success"] = "تم تحديث الباقة بنجاح.";
        return RedirectToAction(nameof(Index));
    }
}
