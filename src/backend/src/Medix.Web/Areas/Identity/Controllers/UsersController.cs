using Medix.Infrastructure.Auth;
using Medix.Modules.Identity.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Identity.Models;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Identity.Controllers;

[Area("Identity")]
[HasPermission(Permissions.UsersManage)]
public sealed class UsersController(
    ListUsersHandler listUsers,
    GetUserHandler getUser,
    CreateUserHandler createUser,
    UpdateUserHandler updateUser,
    ResetPasswordHandler resetPassword,
    SetPinHandler setPin,
    ListRolesHandler listRoles,
    ListBranchesHandler listBranches) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(await listUsers.Handle(ct));

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        await PopulateLookupsAsync(ct);
        return View(new CreateUserViewModel());
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateUserViewModel model, CancellationToken ct)
    {
        await PopulateLookupsAsync(ct);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await createUser.Handle(
            new CreateUserRequest(
                model.UserName, model.FullName, model.Phone, model.Password,
                model.IsOwner, model.DefaultBranchId, model.RoleIds, model.BranchIds),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View(model);
        }

        TempData["Success"] = "تم إنشاء المستخدم بنجاح.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var result = await getUser.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        await PopulateLookupsAsync(ct);
        var u = result.Value!;
        return View(new EditUserViewModel
        {
            Id = u.Id,
            UserName = u.UserName,
            FullName = u.FullName,
            Phone = u.Phone,
            IsOwner = u.IsOwner,
            IsActive = u.IsActive,
            HasPin = u.HasPin,
            DefaultBranchId = u.DefaultBranchId,
            RoleIds = [.. u.RoleIds],
            BranchIds = [.. u.BranchIds],
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, EditUserViewModel model, CancellationToken ct)
    {
        model.Id = id;
        await PopulateLookupsAsync(ct);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await updateUser.Handle(
            id,
            new UpdateUserRequest(
                model.FullName, model.Phone, model.IsOwner, model.IsActive,
                model.DefaultBranchId, model.RoleIds, model.BranchIds),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View(model);
        }

        TempData["Success"] = "تم حفظ بيانات المستخدم.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> ResetPassword(Guid id, string newPassword, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
        {
            TempData["Error"] = "كلمة المرور لازم تكون 8 حروف على الأقل.";
            return RedirectToAction(nameof(Edit), new { id });
        }

        var result = await resetPassword.Handle(id, new ResetPasswordRequest(newPassword), ct);
        TempData[result.IsSuccess ? "Success" : "Error"] =
            result.IsSuccess ? "تم تغيير كلمة المرور وإلغاء الجلسات القديمة." : result.Error!.Message;
        return RedirectToAction(nameof(Edit), new { id });
    }

    /// <summary>An empty PIN removes it.</summary>
    [HttpPost]
    public async Task<IActionResult> SetPin(Guid id, string? pin, CancellationToken ct)
    {
        var result = await setPin.Handle(id, new SetPinRequest(pin), ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? string.IsNullOrWhiteSpace(pin) ? "تم إلغاء رقم الـ PIN." : "تم حفظ رقم الـ PIN."
            : result.Error!.Message;
        return RedirectToAction(nameof(Edit), new { id });
    }

    private async Task PopulateLookupsAsync(CancellationToken ct)
    {
        ViewBag.Roles = await listRoles.Handle(ct);
        ViewBag.Branches = await listBranches.Handle(ct);
    }
}
