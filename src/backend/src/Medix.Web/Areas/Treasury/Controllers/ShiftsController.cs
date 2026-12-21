using Medix.Infrastructure.Auth;
using Medix.Modules.Treasury.Features;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Treasury.Controllers;

[Area("Treasury")]
[HasPermission(Permissions.TreasuryShift)]
public sealed class ShiftsController(
    GetCurrentShiftHandler getCurrent,
    ListShiftsHandler listShifts,
    GetShiftDetailsHandler getDetails,
    OpenShiftHandler openShift,
    CloseShiftHandler closeShift,
    RecordManualCashMovementHandler addMovement,
    IUiLocalizer localizer) : Controller
{
    public async Task<IActionResult> Index(string? status, int page = 1, CancellationToken ct = default)
    {
        ViewBag.CurrentShift = await getCurrent.Handle(null, ct);
        ViewBag.Status = status;
        return View(await listShifts.Handle(null, status, page, 30, ct));
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var result = await getDetails.Handle(id, ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
            return RedirectToAction(nameof(Index));
        }

        return View(result.Value);
    }

    [HttpPost]
    public async Task<IActionResult> Open(decimal openingCash, string? terminalName, string? notes, string? returnUrl, CancellationToken ct)
    {
        var result = await openShift.Handle(new OpenShiftRequest(null, openingCash, terminalName, notes), ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick($"تم فتح الوردية رقم {result.Value!.Number}.", $"Shift {result.Value!.Number} opened.")
            : result.Error!.Message;

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Close(Guid id, decimal countedCash, string? notes, CancellationToken ct)
    {
        var result = await closeShift.Handle(id, new CloseShiftRequest(countedCash, notes), ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick($"تم إغلاق الوردية. الفرق: {result.Value!.Difference:0.00}", $"Shift closed. Difference: {result.Value!.Difference:0.00}")
            : result.Error!.Message;

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> AddMovement(Guid id, string type, decimal amount, string? note, CancellationToken ct)
    {
        var result = await addMovement.Handle(id, new RecordManualCashMovementRequest(type, amount, note), ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? localizer.Pick("تم تسجيل حركة الخزنة.", "Cash movement recorded.")
            : result.Error!.Message;

        return RedirectToAction(nameof(Details), new { id });
    }
}
