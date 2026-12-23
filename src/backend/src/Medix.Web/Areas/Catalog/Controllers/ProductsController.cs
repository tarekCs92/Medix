using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Excel;
using Medix.Modules.Catalog.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Catalog.Models;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Catalog.Controllers;

[Area("Catalog")]
public sealed class ProductsController(
    SearchProductsHandler searchProducts,
    GetProductHandler getProduct,
    CreateProductHandler createProduct,
    UpdateProductHandler updateProduct,
    DeleteProductHandler deleteProduct,
    ListCategoriesHandler listCategories,
    SearchMasterDrugsForPharmacyHandler searchMaster,
    AddProductFromMasterHandler addFromMaster,
    ImportProductsHandler importProducts) : Controller
{
    [HasPermission(Permissions.CatalogView)]
    public async Task<IActionResult> Index(
        string? search,
        Guid? categoryId,
        string? productType,
        int page = 1,
        CancellationToken ct = default)
    {
        ViewBag.Search = search;
        ViewBag.CategoryId = categoryId;
        ViewBag.ProductType = productType;
        ViewBag.Categories = await listCategories.Handle(ct);
        return View(await searchProducts.Handle(search, categoryId, productType, null, page, 30, ct));
    }

    [HttpGet]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        ViewBag.Categories = await listCategories.Handle(ct);
        return View("Form", new ProductFormViewModel());
    }

    [HttpPost]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> Create(ProductFormViewModel model, CancellationToken ct)
    {
        ViewBag.Categories = await listCategories.Handle(ct);
        if (!ModelState.IsValid)
        {
            EnsureDefaultUnit(model);
            return View("Form", model);
        }

        var result = await createProduct.Handle(
            new CreateProductRequest(
                model.Code, model.NameAr, model.NameEn, model.GenericName, model.Manufacturer,
                model.CategoryId, model.ProductType, model.RequiresPrescription, model.TrackExpiry,
                model.TaxRate, model.ReorderLevelBase, model.PriceUnitFactor, model.DefaultSaleUnitFactor,
                model.IsActive, MapUnits(model.Units), MapBarcodes(model.Barcodes),
                IsReturnable: model.IsReturnable),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            EnsureDefaultUnit(model);
            return View("Form", model);
        }

        TempData["Success"] = "تمت إضافة الصنف بنجاح.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var result = await getProduct.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        ViewBag.Categories = await listCategories.Handle(ct);
        var p = result.Value!;
        var priceUnit = p.Units.FirstOrDefault(u => u.Id == p.PriceUnitId);
        var saleUnit = p.Units.FirstOrDefault(u => u.Id == p.DefaultSaleUnitId);

        return View("Form", new ProductFormViewModel
        {
            Id = p.Id,
            MasterDrugId = p.MasterDrugId,
            Code = p.Code,
            NameAr = p.NameAr,
            NameEn = p.NameEn,
            GenericName = p.GenericName,
            Manufacturer = p.Manufacturer,
            CategoryId = p.CategoryId,
            ProductType = p.ProductType,
            RequiresPrescription = p.RequiresPrescription,
            TrackExpiry = p.TrackExpiry,
            IsReturnable = p.IsReturnable,
            TaxRate = p.TaxRate,
            ReorderLevelBase = p.ReorderLevelBase,
            PriceUnitFactor = priceUnit?.Factor,
            DefaultSaleUnitFactor = saleUnit?.Factor,
            IsActive = p.IsActive,
            Units = p.Units.Select(u => new ProductUnitFormVm
            {
                Name = u.Name,
                Factor = u.Factor,
                IsSellable = u.IsSellable,
                IsPurchasable = u.IsPurchasable,
            }).ToList(),
            Barcodes = p.Barcodes.Select(b => new ProductBarcodeFormVm
            {
                Barcode = b.Barcode,
                UnitFactor = b.UnitFactor,
            }).ToList(),
        });
    }

    [HttpPost]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> Edit(Guid id, ProductFormViewModel model, CancellationToken ct)
    {
        model.Id = id;
        ViewBag.Categories = await listCategories.Handle(ct);
        if (!ModelState.IsValid)
        {
            EnsureDefaultUnit(model);
            return View("Form", model);
        }

        var result = await updateProduct.Handle(
            id,
            new UpdateProductRequest(
                model.NameAr, model.NameEn, model.GenericName, model.Manufacturer,
                model.CategoryId, model.ProductType, model.RequiresPrescription, model.TrackExpiry,
                model.TaxRate, model.ReorderLevelBase, model.PriceUnitFactor, model.DefaultSaleUnitFactor,
                model.IsActive, MapUnits(model.Units), MapBarcodes(model.Barcodes),
                IsReturnable: model.IsReturnable),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            EnsureDefaultUnit(model);
            return View("Form", model);
        }

        TempData["Success"] = "تم حفظ تعديلات الصنف.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await deleteProduct.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] =
            result.IsSuccess ? "تم حذف الصنف." : result.Error!.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> FromMaster(string? search, CancellationToken ct)
    {
        ViewBag.Search = search;
        ViewBag.Categories = await listCategories.Handle(ct);
        return View(await searchMaster.Handle(search, null, 30, ct));
    }

    [HttpPost]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<IActionResult> AddFromMaster(Guid masterDrugId, Guid? categoryId, string? search, CancellationToken ct)
    {
        var result = await addFromMaster.Handle(new AddFromMasterRequest(masterDrugId, null, categoryId), ct);
        TempData[result.IsSuccess ? "Success" : "Error"] =
            result.IsSuccess
                ? $"تمت إضافة ({result.Value!.NameAr}) لدليل الصيدلية."
                : result.Error!.Message;
        return RedirectToAction(nameof(FromMaster), new { search });
    }

    [HttpGet]
    [HasPermission(Permissions.CatalogManage)]
    public IActionResult Import() => View();

    [HttpPost]
    [HasPermission(Permissions.CatalogManage)]
    [RequestSizeLimit(ExcelRowReader.MaxImportBytes)]
    public async Task<IActionResult> Import(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            ViewBag.Error = "اختر ملف Excel (.xlsx) أو CSV.";
            return View();
        }

        await using var stream = file.OpenReadStream();
        var result = await importProducts.Handle(stream, file.FileName, ct);
        if (!result.IsSuccess)
        {
            ViewBag.Error = result.Error!.Message;
            return View();
        }

        ViewBag.ImportResult = result.Value;
        return View();
    }

    [HttpGet]
    [HasPermission(Permissions.CatalogManage)]
    public IActionResult DownloadTemplate() =>
        File(
            ProductTemplateGenerator.BuildXlsx(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "medix-products-template.xlsx");

    private static List<ProductUnitInput> MapUnits(List<ProductUnitFormVm>? input) =>
        (input ?? [])
            .Where(u => !string.IsNullOrWhiteSpace(u.Name))
            .Select((u, idx) => new ProductUnitInput(u.Name.Trim(), u.Factor, u.Factor == 1, u.IsSellable, u.IsPurchasable, idx))
            .ToList();

    private static List<ProductBarcodeInput> MapBarcodes(List<ProductBarcodeFormVm>? input) =>
        (input ?? [])
            .Where(b => !string.IsNullOrWhiteSpace(b.Barcode))
            .Select(b => new ProductBarcodeInput(b.Barcode.Trim(), b.UnitFactor))
            .ToList();

    private static void EnsureDefaultUnit(ProductFormViewModel model)
    {
        if (model.Units.Count == 0)
        {
            model.Units.Add(new ProductUnitFormVm { Name = "علبة", Factor = 1 });
        }
    }
}
