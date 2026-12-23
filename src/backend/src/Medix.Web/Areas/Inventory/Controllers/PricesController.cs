using Medix.Infrastructure.Auth;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Inventory.Controllers;

[Area("Inventory")]
[HasPermission(Permissions.InventoryAdjust)]
public sealed class PricesController(
    ListPriceReviewHandler listPrices,
    ChangePricesHandler changePrices,
    ListPriceChangesHandler history,
    ListCategoriesHandler listCategories,
    IUserDirectory users,
    IUiLocalizer localizer) : Controller
{
    private const int PageSize = 100;

    public async Task<IActionResult> Index(string? search, Guid? categoryId, bool onlyDifferent = false, int page = 1, CancellationToken ct = default)
    {
        ViewBag.Search = search;
        ViewBag.CategoryId = categoryId;
        ViewBag.OnlyDifferent = onlyDifferent;
        ViewBag.Categories = await listCategories.Handle(ct);
        return View(await listPrices.Handle(search, categoryId, onlyDifferent, page, PageSize, ct));
    }

    [HttpPost]
    public async Task<IActionResult> Change([FromBody] ChangePricesRequest? request, CancellationToken ct)
    {
        if (request?.Lines is null || request.Lines.Count == 0 || request.Reason?.Length > 300
            || request.Lines.Any(l => l.NewPrice is < 0.01m or > 1_000_000m))
        {
            return BadRequest(new { error = localizer.Pick("راجع الأسعار الجديدة.", "Check the new prices.") });
        }

        var result = await changePrices.Handle(request, ct);
        if (!result.IsSuccess)
        {
            return BadRequest(new { error = result.Error!.Message });
        }

        TempData["Success"] = localizer.Pick($"الأسعار اتعدلت برقم {result.Value}.", $"Prices changed: {result.Value}.");
        return Json(new { number = result.Value });
    }

    public async Task<IActionResult> History(int page = 1, CancellationToken ct = default)
    {
        var list = await history.Handle(page, 30, ct);
        ViewBag.Users = await users.GetUserFullNamesAsync(list.Items.Where(i => i.ChangedBy.HasValue).Select(i => i.ChangedBy!.Value).Distinct().ToList(), ct);
        return View(list);
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var result = await history.GetAsync(id, ct);
        return result.IsSuccess ? View(result.Value) : NotFound();
    }
}
