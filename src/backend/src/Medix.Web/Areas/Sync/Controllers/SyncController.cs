using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Features;
using Medix.Modules.Sync.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Sync.Models;
using Medix.Web.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Medix.Web.Areas.Sync.Controllers;

[Area("Sync")]
[Authorize]
public sealed class SyncController(
    GetSyncStatusHandler getStatus,
    ListOutboxHandler listOutbox,
    RetryOutboxHandler retryOutbox,
    ListConflictsHandler listConflicts,
    ReviewConflictHandler reviewConflict,
    ListNodesHandler listNodes,
    CreateNodeActivationHandler createActivation,
    RevokeNodeHandler revokeNode,
    IBranchDirectory branchDirectory,
    EdgeSyncCoordinator coordinator,
    DatabaseBackupService backupService,
    EdgeUpdateService updateService,
    IEdgeRuntimeState edgeState,
    IOptions<MedixOptions> medixOptions,
    IUiLocalizer localizer) : Controller
{
    private bool IsEdge => medixOptions.Value.Mode == AppMode.Edge;
    private bool CanManage => User.HasClaim(MedixClaims.IsOwner, "true")
                              || User.HasClaim(MedixClaims.Permission, Permissions.SettingsManage);

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var status = await getStatus.Handle(ct);
        if (IsEdge && !status.IsActivated)
        {
            return RedirectToAction(nameof(Activate));
        }

        IReadOnlyList<OutboxItemDto> outbox = [];
        IReadOnlyList<EdgeNodeDto> nodes = [];
        IReadOnlyList<BranchSummary> branches = [];
        IReadOnlyList<SyncConflictDto> conflicts = [];

        if (IsEdge)
        {
            outbox = await listOutbox.Handle(100, ct);
        }
        else if (CanManage)
        {
            nodes = await listNodes.Handle(ct);
            branches = await branchDirectory.ListActiveAsync(ct);
        }

        if (CanManage)
        {
            conflicts = await listConflicts.Handle(false, ct);
        }

        NodeActivationCreatedDto? created = null;
        if (TempData["CreatedActivationCode"] is string code && TempData["CreatedActivationBranch"] is string brName)
        {
            created = new NodeActivationCreatedDto(
                Guid.Empty,
                Guid.Empty,
                TempData["CreatedActivationBranchCode"]?.ToString() ?? "",
                brName,
                TempData["CreatedActivationNode"]?.ToString() ?? "",
                code,
                DateTimeOffset.TryParse(TempData["CreatedActivationExpires"]?.ToString(), out var exp) ? exp : DateTimeOffset.UtcNow.AddHours(24));
        }

        return View(new SyncIndexViewModel
        {
            Status = status,
            Outbox = outbox,
            Nodes = nodes,
            Branches = branches,
            Conflicts = conflicts,
            CanManageSettings = CanManage,
            CreatedActivation = created,
            BackupStatus = CanManage ? backupService.GetStatus() : null,
            UpdateStatus = CanManage && IsEdge ? await updateService.GetStatusAsync(ct) : null,
        });
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Activate(CancellationToken ct)
    {
        if (!IsEdge)
        {
            return RedirectToAction(nameof(Index));
        }

        await edgeState.EnsureLoadedAsync(ct);
        if (edgeState.IsActivated && User.Identity?.IsAuthenticated != true)
        {
            return RedirectToAction("Login", "Account", new { area = "" });
        }

        if (edgeState.IsActivated && !CanManage)
        {
            return Forbid();
        }

        return View(new ActivateEdgeViewModel
        {
            IsAuthenticated = User.Identity?.IsAuthenticated == true,
            AlreadyActivated = edgeState.IsActivated,
        });
    }

    [HttpPost]
    [AllowAnonymous]
    public async Task<IActionResult> Activate(ActivateEdgeViewModel model, CancellationToken ct)
    {
        if (!IsEdge)
        {
            return RedirectToAction(nameof(Index));
        }

        await edgeState.EnsureLoadedAsync(ct);
        model.IsAuthenticated = User.Identity?.IsAuthenticated == true;
        model.AlreadyActivated = edgeState.IsActivated;

        if (edgeState.IsActivated && User.Identity?.IsAuthenticated != true)
        {
            return RedirectToAction("Login", "Account", new { area = "" });
        }

        if (edgeState.IsActivated && !CanManage)
        {
            return Forbid();
        }

        var result = await coordinator.ActivateAndBootstrapAsync(model.CloudUrl, model.ActivationCode, model.NodeName, ct);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return View(model);
        }

        TempData["Success"] = localizer.Pick(
            "تم تفعيل الجهاز وتحميل بيانات الفرع بنجاح. يمكنك تسجيل الدخول الآن.",
            "Branch Edge node activated and bootstrapped successfully. You can sign in now.");

        return model.IsAuthenticated
            ? RedirectToAction(nameof(Index))
            : RedirectToAction("Login", "Account", new { area = "" });
    }

    [HttpGet]
    public async Task<IActionResult> StatusJson(CancellationToken ct) =>
        Json(await getStatus.Handle(ct));

    [HttpPost]
    public async Task<IActionResult> SyncNow(CancellationToken ct)
    {
        if (!IsEdge)
        {
            return NotFound();
        }

        var summary = await coordinator.RunSyncCycleAsync(ct);
        if (summary.Succeeded && string.IsNullOrWhiteSpace(summary.Error))
        {
            TempData["Success"] = localizer.Pick(
                $"تمت المزامنة: إرسال {summary.PushedCount}، استلام {summary.PulledCount}",
                $"Sync completed: pushed {summary.PushedCount}, pulled {summary.PulledCount}");
        }
        else
        {
            TempData["Error"] = summary.Error ?? localizer.Pick("تعذر الاتصال بالسحابة", "Cloud unreachable");
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [HasPermission(Permissions.SettingsManage)]
    public async Task<IActionResult> CreateActivation(Guid branchId, string name, CancellationToken ct)
    {
        if (IsEdge)
        {
            return NotFound();
        }

        var result = await createActivation.Handle(new CreateNodeActivationRequest(branchId, name), ct);
        if (!result.IsSuccess)
        {
            TempData["Error"] = result.Error!.Message;
            return RedirectToAction(nameof(Index));
        }

        var created = result.Value!;
        TempData["CreatedActivationCode"] = created.ActivationCode;
        TempData["CreatedActivationBranch"] = created.BranchName;
        TempData["CreatedActivationBranchCode"] = created.BranchCode;
        TempData["CreatedActivationNode"] = created.Name;
        TempData["CreatedActivationExpires"] = created.ExpiresAt.ToString("O");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [HasPermission(Permissions.SettingsManage)]
    public async Task<IActionResult> RevokeNode(Guid id, CancellationToken ct)
    {
        if (IsEdge)
        {
            return NotFound();
        }

        var result = await revokeNode.Handle(id, ct);
        if (result.IsSuccess)
        {
            TempData["Success"] = localizer.Pick("تم إيقاف الجهاز بنجاح", "Edge node revoked");
        }
        else
        {
            TempData["Error"] = result.Error!.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [HasPermission(Permissions.SettingsManage)]
    public async Task<IActionResult> RetryOutbox(long seq, CancellationToken ct)
    {
        if (!IsEdge)
        {
            return NotFound();
        }

        var result = await retryOutbox.Handle(seq, ct);
        if (result.IsSuccess)
        {
            TempData["Success"] = localizer.Pick("تمت إعادة الرسالة لقائمة الانتظار", "Message requeued for sync");
        }
        else
        {
            TempData["Error"] = result.Error!.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [HasPermission(Permissions.SettingsManage)]
    public async Task<IActionResult> ReviewConflict(Guid id, CancellationToken ct)
    {
        var result = await reviewConflict.Handle(id, ct);
        if (result.IsSuccess)
        {
            TempData["Success"] = localizer.Pick("تم تعليم التعارض كمراجع", "Conflict marked as reviewed");
        }
        else
        {
            TempData["Error"] = result.Error!.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [HasPermission(Permissions.SettingsManage)]
    public async Task<IActionResult> RunBackup(CancellationToken ct)
    {
        var result = await backupService.RunBackupAsync(ct);
        if (result.IsSuccess)
        {
            var file = result.Value!;
            TempData["Success"] = localizer.Pick(
                $"تم إنشاء النسخة الاحتياطية بنجاح: {file.FileName}",
                $"Backup created successfully: {file.FileName}");
        }
        else
        {
            TempData["Error"] = result.Error!.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [HasPermission(Permissions.SettingsManage)]
    public async Task<IActionResult> CheckUpdate(CancellationToken ct)
    {
        if (!IsEdge)
        {
            return NotFound();
        }

        var result = await updateService.CheckAndStageAsync(ct);
        if (result.IsSuccess)
        {
            TempData["Success"] = result.Value!.Message ?? localizer.Pick("تم فحص التحديثات بنجاح", "Update check completed");
        }
        else
        {
            TempData["Error"] = result.Error!.Message;
        }

        return RedirectToAction(nameof(Index));
    }
}
