using Medix.Infrastructure.Auth;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Features;
using Medix.Modules.Treasury.Features;
using Medix.SharedKernel;
using Medix.Web.Printing;
using Medix.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Sales.Controllers;

[Area("Sales")]
[HasPermission(Permissions.SalesSell)]
public sealed class PosController(
    IBranchDirectory branches,
    GetCurrentShiftHandler getCurrentShift,
    PosProductSearchHandler searchProducts,
    CreateSaleHandler createSale,
    GetReceiptDataHandler getReceipt,
    MarkInvoicePrintedHandler markPrinted,
    ListHeldCartsHandler listHeld,
    SaveHeldCartHandler saveHeld,
    DeleteHeldCartHandler deleteHeld,
    IPrintJobDispatcher printDispatcher,
    ICustomerCreditService customers,
    DrugAlternativesService alternatives,
    ITenantContext context) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        var currentShift = await getCurrentShift.Handle(branch?.Id, ct);
        var heldCarts = await listHeld.Handle(branch?.Id, ct);
        var terminals = context.TenantId is { } tid
            ? printDispatcher.ListTerminals(tid, branch?.Id)
            : [];

        decimal maxDiscountPct = SalesCalculator.MaxAllowedDiscountPercent(
            context.IsOwner,
            context.HasPermission(Permissions.SalesDiscount),
            context.HasPermission(Permissions.SalesPriceOverride),
            branch?.Settings.MaxCashierDiscountPercent ?? 0m);

        ViewBag.Branch = branch;
        ViewBag.CurrentShift = currentShift;
        ViewBag.HeldCarts = heldCarts;
        ViewBag.Terminals = terminals;
        ViewBag.MaxDiscountPercent = maxDiscountPct;
        ViewBag.CanPriceOverride = context.HasPermission(Permissions.SalesPriceOverride);
        ViewBag.CanCredit = context.HasPermission(Permissions.CustomersCredit);
        return View();
    }

    [HttpGet]
    public async Task<IActionResult> Search(string? q, int limit = 15, CancellationToken ct = default)
    {
        var items = await searchProducts.Handle(null, q ?? "", limit, ct);
        return Json(items);
    }

    [HttpGet]
    public async Task<IActionResult> SearchCustomers(string? q, int limit = 15, CancellationToken ct = default) =>
        Json(await customers.QuickSearchAsync(q, limit, ct));

    [HttpGet]
    public async Task<IActionResult> Alternatives(string? q, Guid? productId, bool includeOnline = true, CancellationToken ct = default) =>
        Json(await alternatives.FindAsync(q, productId, includeOnline, ct));

    [HttpPost]
    public async Task<IActionResult> Checkout([FromBody] CreateSaleRequest request, CancellationToken ct)
    {
        if (request is null || request.Lines.Count == 0)
        {
            return BadRequest(new { error = "أضف صنفًا واحدًا على الأقل" });
        }

        var result = await createSale.Handle(request, ct);
        if (!result.IsSuccess)
        {
            int status = result.Error!.Type switch
            {
                ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
                ErrorType.Forbidden => StatusCodes.Status403Forbidden,
                ErrorType.NotFound => StatusCodes.Status404NotFound,
                ErrorType.Conflict => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest,
            };
            return StatusCode(status, new { code = result.Error.Code, error = result.Error.Message });
        }

        return Json(result.Value);
    }

    [HttpGet]
    public async Task<IActionResult> HeldCarts(CancellationToken ct) =>
        Json(await listHeld.Handle(null, ct));

    [HttpPost]
    public async Task<IActionResult> HoldCart([FromBody] SaveHeldCartRequest request, CancellationToken ct)
    {
        var result = await saveHeld.Handle(request, ct);
        return result.IsSuccess
            ? Json(result.Value)
            : BadRequest(new { error = result.Error!.Message });
    }

    [HttpPost]
    public async Task<IActionResult> DeleteHeldCart(Guid id, CancellationToken ct)
    {
        var result = await deleteHeld.Handle(id, ct);
        return result.IsSuccess ? NoContent() : BadRequest(new { error = result.Error!.Message });
    }

    [HttpGet]
    public async Task<IActionResult> Terminals(CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        var list = context.TenantId is { } tid
            ? printDispatcher.ListTerminals(tid, branch?.Id)
            : [];
        return Json(list);
    }

    [HttpPost]
    public async Task<IActionResult> PrintToAgent([FromBody] PrintInvoiceToAgentRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tid)
        {
            return Unauthorized();
        }

        var receiptResult = await getReceipt.Handle(request.InvoiceId, ct);
        if (!receiptResult.IsSuccess)
        {
            return NotFound(new { error = receiptResult.Error!.Message });
        }

        var branch = await branches.ResolveBranchAsync(null, ct);
        var dispatch = await printDispatcher.DispatchReceiptAsync(
            tid, branch?.Id, request.TerminalName, request.PrinterName, receiptResult.Value!, ct);

        if (!dispatch.IsSuccess)
        {
            return StatusCode(StatusCodes.Status404NotFound, new { error = dispatch.Error!.Message });
        }

        await markPrinted.Handle(request.InvoiceId, ct);
        return NoContent();
    }

    [HttpPost]
    public async Task<IActionResult> OpenDrawer([FromBody] OpenDrawerRequest request, CancellationToken ct)
    {
        if (context.TenantId is not { } tid)
        {
            return Unauthorized();
        }

        var branch = await branches.ResolveBranchAsync(null, ct);
        var dispatch = await printDispatcher.DispatchOpenDrawerAsync(
            tid, branch?.Id, request.TerminalName, request.PrinterName, ct);

        return dispatch.IsSuccess
            ? NoContent()
            : StatusCode(StatusCodes.Status404NotFound, new { error = dispatch.Error!.Message });
    }

    [HttpGet]
    public async Task<IActionResult> Receipt(Guid id, bool autoprint = false, CancellationToken ct = default)
    {
        var result = await getReceipt.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound(result.Error!.Message);
        }

        if (autoprint)
        {
            await markPrinted.Handle(id, ct);
        }

        ViewBag.AutoPrint = autoprint;
        return View(result.Value);
    }
}

public sealed record PrintInvoiceToAgentRequest(Guid InvoiceId, string TerminalName, string? PrinterName);
