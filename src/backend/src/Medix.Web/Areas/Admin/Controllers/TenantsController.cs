using Medix.Infrastructure.Auth;
using Medix.Modules.Platform.Features;
using Medix.Web.Areas.Admin.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Policy = MedixPolicies.PlatformAdmin, AuthenticationSchemes = MedixAuth.AdminCookieScheme)]
public sealed class TenantsController(
    ListTenantsHandler listTenants,
    GetTenantHandler getTenant,
    CreateTenantHandler createTenant,
    UpdateTenantHandler updateTenant,
    UpsertSubscriptionHandler upsertSubscription,
    ListPlansHandler listPlans) : Controller
{
    public async Task<IActionResult> Index(string? search, string? status, CancellationToken ct)
    {
        ViewBag.Search = search;
        ViewBag.Status = status;
        return View(await listTenants.Handle(search, status, ct));
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        ViewBag.Plans = await listPlans.Handle(ct);
        return View(new CreateTenantViewModel());
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateTenantViewModel model, CancellationToken ct)
    {
        ViewBag.Plans = await listPlans.Handle(ct);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await createTenant.Handle(
            new CreateTenantRequest(
                model.Slug, model.NameAr, model.NameEn, model.LegalName,
                model.TaxRegNo, model.CommercialRegNo, model.Phone, model.Email,
                model.Status, model.PlanId, model.BranchesCount, model.TrialDays,
                model.OwnerUserName, model.OwnerFullName, model.OwnerPassword),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View(model);
        }

        TempData["Success"] = "تم إنشاء الصيدلية والفرع الرئيسي بنجاح.";
        return RedirectToAction(nameof(Details), new { id = result.Value!.Id });
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var result = await getTenant.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        var t = result.Value!;
        var plans = await listPlans.Handle(ct);
        ViewBag.Plans = plans;
        ViewBag.Subscriptions = t.Subscriptions;
        ViewBag.NewSubscription = new SubscriptionFormViewModel
        {
            TenantId = t.Id,
            PlanId = t.Subscriptions.FirstOrDefault()?.PlanId ?? plans.FirstOrDefault()?.Id ?? Guid.Empty,
            BranchesCount = t.Subscriptions.FirstOrDefault()?.BranchesCount ?? 1,
        };

        return View(new EditTenantViewModel
        {
            Id = t.Id,
            Slug = t.Slug,
            NameAr = t.NameAr,
            NameEn = t.NameEn,
            LegalName = t.LegalName,
            TaxRegNo = t.TaxRegNo,
            CommercialRegNo = t.CommercialRegNo,
            Phone = t.Phone,
            Email = t.Email,
            LogoUrl = t.LogoUrl,
            Status = t.Status,
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, EditTenantViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return await Details(id, ct);
        }

        var result = await updateTenant.Handle(
            id,
            new UpdateTenantRequest(
                model.NameAr, model.NameEn, model.LegalName, model.TaxRegNo,
                model.CommercialRegNo, model.Phone, model.Email, model.LogoUrl, model.Status),
            ct);

        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
        }
        else
        {
            TempData["Success"] = "تم حفظ بيانات الصيدلية.";
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> AddSubscription(SubscriptionFormViewModel model, CancellationToken ct)
    {
        var result = await upsertSubscription.Handle(
            model.TenantId,
            new UpsertSubscriptionRequest(
                null,
                model.PlanId,
                model.Status,
                model.TrialEndsAt is { } trial ? new DateTimeOffset(DateTime.SpecifyKind(trial, DateTimeKind.Utc)) : null,
                new DateTimeOffset(DateTime.SpecifyKind(model.CurrentPeriodStart, DateTimeKind.Utc)),
                new DateTimeOffset(DateTime.SpecifyKind(model.CurrentPeriodEnd, DateTimeKind.Utc)),
                model.BranchesCount),
            ct);

        TempData[result.IsSuccess ? "Success" : "Error"] =
            result.IsSuccess ? "تم تسجيل الاشتراك بنجاح." : result.Error!.Message;

        return RedirectToAction(nameof(Details), new { id = model.TenantId });
    }
}
