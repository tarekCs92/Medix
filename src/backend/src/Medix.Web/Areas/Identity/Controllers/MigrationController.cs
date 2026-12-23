using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Excel;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Customers.Features;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Purchasing.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Identity.Controllers;

[Area("Identity")]
[Authorize]
public sealed class MigrationController(
    ImportProductsHandler importProducts,
    ImportSuppliersHandler importSuppliers,
    ImportCustomersHandler importCustomers,
    ImportOpeningStockHandler importOpeningStock,
    IUiLocalizer localizer) : Controller
{
    private const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private bool HasPerm(string perm) =>
        User.HasClaim(MedixClaims.IsOwner, "true") || User.HasClaim(MedixClaims.Permission, perm);

    [HttpGet]
    public IActionResult Index()
    {
        bool anyAllowed = HasPerm(Permissions.CatalogManage)
                          || HasPerm(Permissions.PurchasingPost)
                          || HasPerm(Permissions.CustomersManage)
                          || HasPerm(Permissions.InventoryAdjust);
        if (!anyAllowed)
        {
            return Forbid();
        }

        return View();
    }

    [HttpGet]
    [HasPermission(Permissions.CatalogManage)]
    public IActionResult ProductsTemplate() =>
        File(ProductTemplateGenerator.BuildXlsx(), XlsxContentType, "medix-products-template.xlsx");

    [HttpPost]
    [HasPermission(Permissions.CatalogManage)]
    [RequestSizeLimit(ExcelRowReader.MaxImportBytes)]
    public async Task<IActionResult> ImportProducts(IFormFile? file, CancellationToken ct) =>
        await RunImportAsync("products", file, (s, n) => importProducts.Handle(s, n, ct));

    [HttpGet]
    [HasPermission(Permissions.PurchasingPost)]
    public IActionResult SuppliersTemplate() =>
        File(SupplierTemplateGenerator.BuildXlsx(), XlsxContentType, "medix-suppliers-template.xlsx");

    [HttpPost]
    [HasPermission(Permissions.PurchasingPost)]
    [RequestSizeLimit(ExcelRowReader.MaxImportBytes)]
    public async Task<IActionResult> ImportSuppliers(IFormFile? file, CancellationToken ct) =>
        await RunImportAsync("suppliers", file, (s, n) => importSuppliers.Handle(s, n, ct));

    [HttpGet]
    [HasPermission(Permissions.CustomersManage)]
    public IActionResult CustomersTemplate() =>
        File(CustomerTemplateGenerator.BuildXlsx(), XlsxContentType, "medix-customers-template.xlsx");

    [HttpPost]
    [HasPermission(Permissions.CustomersManage)]
    [RequestSizeLimit(ExcelRowReader.MaxImportBytes)]
    public async Task<IActionResult> ImportCustomers(IFormFile? file, CancellationToken ct) =>
        await RunImportAsync("customers", file, (s, n) => importCustomers.Handle(s, n, ct));

    [HttpGet]
    [HasPermission(Permissions.InventoryAdjust)]
    public IActionResult OpeningStockTemplate() =>
        File(OpeningStockTemplateGenerator.BuildXlsx(), XlsxContentType, "medix-opening-stock-template.xlsx");

    [HttpPost]
    [HasPermission(Permissions.InventoryAdjust)]
    [RequestSizeLimit(ExcelRowReader.MaxImportBytes)]
    public async Task<IActionResult> ImportOpeningStock(IFormFile? file, CancellationToken ct) =>
        await RunImportAsync("opening", file, (s, n) => importOpeningStock.Handle(null, s, n, ct));

    private async Task<IActionResult> RunImportAsync(
        string section,
        IFormFile? file,
        Func<Stream, string, Task<Result<ImportResultDto>>> handler)
    {
        if (file is null || file.Length == 0)
        {
            ViewBag.ImportSection = section;
            ViewBag.ImportError = localizer.Pick("اختر ملف Excel (.xlsx) أو CSV أولًا.", "Choose an Excel (.xlsx) or CSV file first.");
            return View(nameof(Index));
        }

        await using var stream = file.OpenReadStream();
        var result = await handler(stream, file.FileName);
        ViewBag.ImportSection = section;
        if (!result.IsSuccess)
        {
            ViewBag.ImportError = result.Error!.Message;
            return View(nameof(Index));
        }

        ViewBag.ImportResult = result.Value;
        return View(nameof(Index));
    }
}
