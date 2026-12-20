using Medix.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Medix.Web.Printing;

/// <summary>SignalR hub for WinForms Print Agents running on cashier PCs (ADR-011).</summary>
[Authorize]
public sealed class PrintHub(IPrintTerminalRegistry registry, TimeProvider clock) : Hub
{
    public Task RegisterTerminal(string terminalName, Guid? branchId, string[]? printers)
    {
        if (string.IsNullOrWhiteSpace(terminalName))
        {
            throw new HubException("Terminal name is required.");
        }

        if (!Guid.TryParse(Context.User?.FindFirst(MedixClaims.TenantId)?.Value, out var tenantId))
        {
            throw new HubException("Tenant claim is missing.");
        }

        Guid? effectiveBranch = branchId;
        if (effectiveBranch is null
            && Guid.TryParse(Context.User?.FindFirst(MedixClaims.BranchId)?.Value, out var claimBranch))
        {
            effectiveBranch = claimBranch;
        }

        registry.Register(new ConnectedPrintTerminal(
            Context.ConnectionId,
            tenantId,
            effectiveBranch,
            terminalName.Trim(),
            printers?.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct().ToList() ?? [],
            clock.GetUtcNow()));

        return Task.CompletedTask;
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        registry.Unregister(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
