using Medix.Infrastructure.Auth;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Customers.Features;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Features;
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
    CreateCustomerHandler createCustomer,
    AddShortageNoteHandler addShortage,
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
        ViewBag.CanReturn = context.HasPermission(Permissions.SalesReturn);
        ViewBag.CanAddCustomer = context.HasPermission(Permissions.CustomersManage);
        ViewBag.UserId = context.UserId;
        return View();
    }

    [HttpGet]
    public async Task<IActionResult> Search(string? q, int limit = 15, CancellationToken ct = default)
    {
        var items = await searchProducts.Handle(null, q ?? "", limit, ct);
        return Json(items);
    }

    /// <summary>Fresh price and stock for the products already in the cart.</summary>
    [HttpPost]
    public async Task<IActionResult> Refresh([FromBody] IReadOnlyList<Guid> productIds, CancellationToken ct) =>
        Json(await searchProducts.GetByIdsAsync(null, productIds ?? [], ct));

    [HttpPost]
    public async Task<IActionResult> AddShortage([FromBody] AddShortageNoteRequest request, CancellationToken ct)
    {
        var result = await addShortage.Handle(request, ct);
        return result.IsSuccess
            ? Json(new { count = result.Value })
            : BadRequest(new { code = result.Error!.Code, error = result.Error.Message });
    }

    /// <summary>Name and phone only; credit terms stay on the customer screen.</summary>
    [HttpPost]
    [HasPermission(Permissions.CustomersManage)]
    public async Task<IActionResult> AddCustomer([FromBody] QuickCustomerRequest request, CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { error = "اكتب اسم العميل" });
        }

        if (request.Name.Trim().Length > 120 || request.Phone?.Trim().Length > 32)
        {
            return BadRequest(new { error = "الاسم أو رقم الموبايل أطول من المسموح" });
        }

        var result = await createCustomer.Handle(
            new CreateCustomerRequest(null, request.Name, request.Phone, null, null, false, null, 0m, null, true), ct);
        return result.IsSuccess
            ? Json(new { result.Value!.Id, result.Value.Name, result.Value.Phone, allowCredit = false, currentBalance = 0m })
            : BadRequest(new { code = result.Error!.Code, error = result.Error.Message });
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
    public async Task<IActionResult> Receipt(Guid id, bool autoprint = false, bool embed = false, CancellationToken ct = default)
    {
        if (embed)
        {
            // The sell screen prints through a hidden frame of its own origin; every other page stays DENY.
            Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
        }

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

public sealed record QuickCustomerRequest(string Name, string? Phone);

public sealed record PrintInvoiceToAgentRequest(Guid InvoiceId, string TerminalName, string? PrinterName);
