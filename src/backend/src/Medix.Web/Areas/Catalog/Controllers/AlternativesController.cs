using Medix.Infrastructure.Auth;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Catalog.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Medix.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Catalog.Controllers;

[Area("Catalog")]
public sealed class AlternativesController(
    DrugAlternativesService alternatives,
    ICatalogLookup catalog,
    AddProductFromMasterHandler addFromMaster,
    IUiLocalizer localizer) : Controller
{
    [HasPermission(Permissions.CatalogView)]
    public async Task<IActionResult> Index(
        string? q,
        Guid? productId,
        bool includeOnline = true,
        CancellationToken ct = default)
    {
        ViewBag.Query = q;
        ViewBag.ProductId = productId;
        ViewBag.IncludeOnline = includeOnline;
        bool hasQuery = !string.IsNullOrWhiteSpace(q) || productId.HasValue;
        ViewBag.MostSearched = hasQuery ? null : await alternatives.GetMostSearchedOverviewAsync(20, ct);
        var model = await alternatives.FindAsync(q, productId, includeOnline, ct);
        return View(model);
    }

    [HttpGet]
    [HasPermission(Permissions.CatalogView)]
    public async Task<IActionResult> Suggest(string? q, int limit = 10, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return Json(Array.Empty<object>());
        }

        var hits = await catalog.QuickSearchAsync(q.Trim(), Math.Clamp(limit, 1, 20), ct);
        if (hits.Count == 0)
        {
            return Json(Array.Empty<object>());
        }

        var details = await catalog.GetProductsByIdsAsync(hits.Select(h => h.Id).ToList(), ct);
        return Json(hits.Select(h => new
        {
            id = h.Id,
            code = h.Code,
            nameAr = h.NameAr,
            nameEn = h.NameEn,
            genericName = details.TryGetValue(h.Id, out var d) ? d.GenericName : null,
        }));
    }

    [HttpPost]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> AddMaster(Guid masterDrugId, string? q, CancellationToken ct)
    {
        var result = await addFromMaster.Handle(new AddFromMasterRequest(masterDrugId), ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick("تمت إضافة الصنف إلى دليل الصيدلية.", "Drug added to pharmacy catalog.")
            : result.Error!.Message;
        return RedirectToAction(nameof(Index), new { q });
    }
}
