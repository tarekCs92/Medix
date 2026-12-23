using Medix.Infrastructure.Auth;
using Medix.Modules.Catalog.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Catalog.Models;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Catalog.Controllers;

[Area("Catalog")]
public sealed class CategoriesController(
    ListCategoriesHandler listCategories,
    GetCategoryHandler getCategory,
    CreateCategoryHandler createCategory,
    UpdateCategoryHandler updateCategory,
    DeleteCategoryHandler deleteCategory) : Controller
{
    [HasPermission(Permissions.CatalogView)]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(await listCategories.Handle(ct));

    [HttpGet]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        ViewBag.Categories = await listCategories.Handle(ct);
        return View("Form", new CategoryFormViewModel());
    }

    [HttpPost]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> Create(CategoryFormViewModel model, CancellationToken ct)
    {
        ViewBag.Categories = await listCategories.Handle(ct);
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        var result = await createCategory.Handle(
            new CreateCategoryRequest(model.NameAr, model.NameEn, model.ParentId, model.Sort), ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View("Form", model);
        }

        TempData["Success"] = "تمت إضافة التصنيف بنجاح.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var result = await getCategory.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        ViewBag.Categories = (await listCategories.Handle(ct)).Where(c => c.Id != id).ToList();
        var c = result.Value!;
        return View("Form", new CategoryFormViewModel
        {
            Id = c.Id,
            NameAr = c.NameAr,
            NameEn = c.NameEn,
            ParentId = c.ParentId,
            Sort = c.Sort,
        });
    }

    [HttpPost]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> Edit(Guid id, CategoryFormViewModel model, CancellationToken ct)
    {
        model.Id = id;
        ViewBag.Categories = (await listCategories.Handle(ct)).Where(c => c.Id != id).ToList();
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        var result = await updateCategory.Handle(
            id, new UpdateCategoryRequest(model.NameAr, model.NameEn, model.ParentId, model.Sort), ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View("Form", model);
        }

        TempData["Success"] = "تم تحديث التصنيف بنجاح.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await deleteCategory.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] =
            result.IsSuccess ? "تم حذف التصنيف." : result.Error!.Message;
        return RedirectToAction(nameof(Index));
    }
}
