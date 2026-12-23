using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Excel;
using Medix.Modules.Purchasing.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Purchasing.Controllers;

/// <summary>Supplier invoice from Excel: read the file, match its lines, save a draft invoice. Nothing is posted here.</summary>
[Area("Purchasing")]
[HasPermission(Permissions.PurchasingPost)]
public sealed class ImportController(
    ReadSupplierFileHandler readFile,
    MatchSupplierFileHandler matchFile,
    CreateImportedInvoiceHandler createInvoice,
    ListPurchaseOrdersHandler listOrders,
    ListSuppliersHandler listSuppliers,
    IUiLocalizer localizer) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        ViewBag.Suppliers = await listSuppliers.Handle(null, true, ct);
        return View();
    }

    [HttpGet]
    public async Task<IActionResult> OpenOrders(Guid supplierId, CancellationToken ct) =>
        Json((await listOrders.Handle(supplierId, "open", null, 1, 50, ct)).Items);

    [HttpPost]
    [RequestSizeLimit(ExcelRowReader.MaxImportBytes)]
    public async Task<IActionResult> Read(Guid supplierId, IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { error = localizer.Pick("اختر ملف Excel (.xlsx) أو CSV.", "Select an Excel (.xlsx) or CSV file.") });
        }

        await using var stream = file.OpenReadStream();
        return ToJson(await readFile.Handle(supplierId, stream, file.FileName, ct));
    }

    [HttpPost]
    public async Task<IActionResult> Match([FromBody] MatchSupplierFileRequest? request, CancellationToken ct) =>
        request is null ? Invalid() : ToJson(await matchFile.Handle(request, ct));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateImportedInvoiceRequest? request, CancellationToken ct)
    {
        if (request is null)
        {
            return Invalid();
        }

        var result = await createInvoice.Handle(request, ct);
        if (!result.IsSuccess)
        {
            return BadRequest(new { error = result.Error!.Message });
        }

        TempData["Success"] = localizer.Pick(
            "الفاتورة اتحفظت كمسودة. راجعها على الورق وبعدين رحّلها.",
            "Saved as a draft. Check it against the paper, then post it.");
        return Json(new { redirectUrl = Url.Action("Details", "Invoices", new { id = result.Value!.Id }) });
    }

    private IActionResult Invalid() => BadRequest(new { error = localizer.Pick("راجع البيانات.", "Check the data.") });

    private IActionResult ToJson<T>(Result<T> result) =>
        result.IsSuccess ? Json(result.Value) : BadRequest(new { error = result.Error!.Message });
}
