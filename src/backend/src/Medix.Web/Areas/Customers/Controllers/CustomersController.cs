using Medix.Infrastructure.Auth;
using Medix.Modules.Customers.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Customers.Controllers;

[Area("Customers")]
[HasPermission(Permissions.CustomersManage)]
public sealed class CustomersController(
    ListCustomersHandler listCustomers,
    GetCustomerHandler getCustomer,
    CreateCustomerHandler createCustomer,
    UpdateCustomerHandler updateCustomer,
    GetCustomerStatementHandler getStatement,
    ListCustomerPaymentsHandler listPayments,
    CreateCustomerPaymentHandler createPayment,
    LoyaltyStatementHandler loyaltyStatement,
    AdjustLoyaltyHandler adjustLoyalty,
    IUiLocalizer localizer) : Controller
{
    public async Task<IActionResult> Index(string? search, CancellationToken ct)
    {
        ViewBag.Search = search;
        return View(await listCustomers.Handle(search, false, ct));
    }

    [HttpGet]
    public IActionResult Create() => View();

    [HttpPost]
    public async Task<IActionResult> Create(
        string? code,
        string name,
        string? phone,
        string? phone2,
        string? address,
        bool allowCredit,
        decimal? creditLimit,
        decimal openingBalance,
        string? notes,
        CancellationToken ct)
    {
        var result = await createCustomer.Handle(
            new CreateCustomerRequest(code, name, phone, phone2, address, allowCredit, creditLimit, openingBalance, notes),
            ct);

        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
            return View();
        }

        TempData["Success"] = localizer.Pick("تمت إضافة العميل بنجاح.", "Customer created.");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var result = await getCustomer.Handle(id, ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
            return RedirectToAction(nameof(Index));
        }

        return View(result.Value);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(
        Guid id,
        string name,
        string? phone,
        string? phone2,
        string? address,
        bool allowCredit,
        decimal? creditLimit,
        string? notes,
        bool isActive,
        CancellationToken ct)
    {
        var result = await updateCustomer.Handle(
            id,
            new UpdateCustomerRequest(name, phone, phone2, address, allowCredit, creditLimit, notes, isActive),
            ct);

        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
            var current = await getCustomer.Handle(id, ct);
            return current.IsSuccess ? View(current.Value) : RedirectToAction(nameof(Index));
        }

        TempData["Success"] = localizer.Pick("تم تحديث بيانات العميل.", "Customer updated.");
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Statement(Guid id, CancellationToken ct)
    {
        var result = await getStatement.Handle(id, ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
            return RedirectToAction(nameof(Index));
        }

        return View(result.Value);
    }

    public async Task<IActionResult> Loyalty(Guid id, CancellationToken ct)
    {
        var result = await loyaltyStatement.Handle(id, ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
            return RedirectToAction(nameof(Index));
        }

        return View(result.Value);
    }

    [HttpPost]
    public async Task<IActionResult> AdjustLoyalty(Guid id, int points, string? note, CancellationToken ct)
    {
        var result = await adjustLoyalty.Handle(id, new AdjustLoyaltyRequest(points, note), ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick("تم تعديل النقاط", "Points updated")
            : result.Error!.Message;
        return RedirectToAction(nameof(Loyalty), new { id });
    }

    public async Task<IActionResult> Payments(Guid? customerId, int page = 1, CancellationToken ct = default)
    {
        ViewBag.CustomerId = customerId;
        ViewBag.Customers = await listCustomers.Handle(null, true, ct);
        return View(await listPayments.Handle(customerId, page, 50, ct));
    }

    [HttpPost]
    public async Task<IActionResult> CollectPayment(
        Guid customerId,
        decimal amount,
        string method,
        string? notes,
        CancellationToken ct)
    {
        var result = await createPayment.Handle(
            new CreateCustomerPaymentRequest(null, customerId, amount, method, notes),
            ct);

        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick($"تم تسجيل التحصيل رقم {result.Value!.Number}.", $"Collected payment {result.Value!.Number}.")
            : result.Error!.Message;

        return RedirectToAction(nameof(Payments), new { customerId });
    }
}
