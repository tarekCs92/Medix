using Medix.Infrastructure.Auth;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Sales.Features;
using Medix.Modules.Treasury.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Sales.Controllers;

[Area("Sales")]
[HasPermission(Permissions.SalesReturn)]
public sealed class ReturnsController(
    ListSalesReturnsHandler listReturns,
    GetSalesReturnHandler getReturn,
    GetInvoiceReturnableLinesHandler getReturnable,
    CreateSalesReturnHandler createReturn,
    ListSalesInvoicesHandler listInvoices,
    PosProductSearchHandler searchProducts,
    IInventoryPoster inventory,
    IBranchDirectory branches,
    GetCurrentShiftHandler getCurrentShift,
    IManagerApproval approvals,
    ITenantContext context,
    IUiLocalizer localizer) : Controller
{
    public async Task<IActionResult> Index(string? search, int page = 1, CancellationToken ct = default)
    {
        ViewBag.Search = search;
        return View(await listReturns.Handle(null, search, page, 50, ct));
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var result = await getReturn.Handle(id, ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
            return RedirectToAction(nameof(Index));
        }

        return View(result.Value);
    }

    [HttpGet]
    public async Task<IActionResult> Create(Guid? invoiceId, string? q, CancellationToken ct)
    {
        ViewBag.InvoiceId = invoiceId;
        ViewBag.Query = q;
        ViewBag.HasOpenShift = await getCurrentShift.Handle(null, ct) is not null;
        var branch = await branches.ResolveBranchAsync(null, ct);
        var approvers = branch is null ? [] : await approvals.ListApproversAsync(branch.Id, ct);
        ViewBag.Approvers = approvers;
        ViewBag.MakesExceptions = context.HasPermission(Permissions.SalesReturnNoInvoice);
        ViewBag.CanReturnNoInvoice = ViewBag.MakesExceptions || approvers.Count > 0;
        ViewBag.CanSell = context.HasPermission(Permissions.SalesSell);
        return View();
    }

    /// <summary>Invoices of this branch by number, customer, phone, or item; the latest ones when nothing is typed.</summary>
    [HttpGet]
    public async Task<IActionResult> FindInvoices(string? q, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        var page = await listInvoices.Handle(branch?.Id, null, q, 1, 12, ct);
        return Json(page.Items.Select(i => new
        {
            i.Id,
            i.Number,
            At = CairoTime.ToCairo(i.IssuedAt).ToString("yyyy-MM-dd HH:mm"),
            i.Total,
            i.ReturnedTotal,
            i.CustomerName,
            i.ItemNames,
            i.LineCount,
        }));
    }

    [HttpGet]
    public async Task<IActionResult> Returnable(Guid id, CancellationToken ct)
    {
        var result = await getReturnable.Handle(id, ct);
        return result.IsSuccess ? Json(result.Value) : NotFound(new { error = result.Error!.Message });
    }

    /// <summary>Items for a return without an invoice, with the batches the branch received lately (sold out ones too).</summary>
    [HttpGet]
    public async Task<IActionResult> SearchProducts(string? q, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null)
        {
            return Json(Array.Empty<object>());
        }

        var items = await searchProducts.Handle(branch.Id, q ?? "", 12, ct);
        var recent = await inventory.ListRecentBatchesAsync(branch.Id, items.Select(i => i.ProductId).ToList(), 8, ct);
        return Json(items.Select(p => new
        {
            p.ProductId,
            p.Code,
            p.NameAr,
            p.NameEn,
            p.DefaultUnitId,
            p.MatchedUnitId,
            p.IsExactMatch,
            p.Units,
            RecentBatches = recent.GetValueOrDefault(p.ProductId, []),
        }));
    }

    [HttpGet]
    public async Task<IActionResult> Receipt(Guid id, bool embed = false, CancellationToken ct = default)
    {
        var result = await getReturn.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound(result.Error!.Message);
        }

        if (embed)
        {
            // Printed through a hidden frame of our own origin; every other page stays DENY.
            Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
        }

        ViewBag.Branch = await branches.FindByIdAsync(result.Value!.BranchId, ct);
        return View(result.Value);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateSalesReturnRequest request, CancellationToken ct)
    {
        var result = await createReturn.Handle(request, ct);
        if (!result.IsSuccess)
        {
            int status = result.Error!.Type switch
            {
                ErrorType.Forbidden => StatusCodes.Status403Forbidden,
                ErrorType.NotFound => StatusCodes.Status404NotFound,
                ErrorType.Conflict => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest,
            };
            return StatusCode(status, new { code = result.Error.Code, error = result.Error.Message });
        }

        return Json(new
        {
            id = result.Value!.Id,
            number = result.Value.Number,
            total = result.Value.Total,
            message = localizer.Pick($"تم تسجيل مرتجع البيع {result.Value.Number}", $"Created sales return {result.Value.Number}"),
            redirectUrl = Url.Action(nameof(Details), new { id = result.Value.Id }),
        });
    }
}
