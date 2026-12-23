using Medix.Infrastructure.Auth;
using Medix.Modules.Identity.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Identity.Models;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Identity.Controllers;

[Area("Identity")]
[HasPermission(Permissions.UsersManage)]
public sealed class RolesController(
    ListRolesHandler listRoles,
    GetRoleHandler getRole,
    CreateRoleHandler createRole,
    UpdateRoleHandler updateRole,
    DeleteRoleHandler deleteRole) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(await listRoles.Handle(ct));

    [HttpGet]
    public IActionResult Create() => View("Form", new RoleFormViewModel());

    [HttpPost]
    public async Task<IActionResult> Create(RoleFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        var result = await createRole.Handle(new CreateRoleRequest(model.Name, model.Description, model.Permissions), ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View("Form", model);
        }

        TempData["Success"] = "تم إنشاء الدور بنجاح.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var result = await getRole.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        var r = result.Value!;
        return View("Form", new RoleFormViewModel
        {
            Id = r.Id,
            Name = r.Name,
            Description = r.Description,
            IsSystem = r.IsSystem,
            Permissions = [.. r.Permissions],
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, RoleFormViewModel model, CancellationToken ct)
    {
        model.Id = id;
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        var result = await updateRole.Handle(id, new UpdateRoleRequest(model.Name, model.Description, model.Permissions), ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View("Form", model);
        }

        TempData["Success"] = "تم تحديث الدور والصلاحيات.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await deleteRole.Handle(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] =
            result.IsSuccess ? "تم حذف الدور." : result.Error!.Message;
        return RedirectToAction(nameof(Index));
    }
}
