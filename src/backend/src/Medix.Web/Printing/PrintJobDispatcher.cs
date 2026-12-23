using Medix.Modules.Sales.Contracts;
using Medix.SharedKernel;
using Microsoft.AspNetCore.SignalR;

namespace Medix.Web.Printing;

public sealed record PrintTerminalDto(
    string TerminalName,
    Guid? BranchId,
    IReadOnlyList<string> Printers,
    DateTimeOffset ConnectedAt);

public sealed record ProductLabel(string PharmacyName, string ProductName, decimal? Price, string? Code, int Copies);

public interface IPrintJobDispatcher
{
    IReadOnlyList<PrintTerminalDto> ListTerminals(Guid tenantId, Guid? branchId);
    Task<Result> DispatchReceiptAsync(Guid tenantId, Guid? branchId, string terminalName, string? printerName, ReceiptDto receipt, CancellationToken ct);
    Task<Result> DispatchOpenDrawerAsync(Guid tenantId, Guid? branchId, string terminalName, string? printerName, CancellationToken ct);
    Task<Result> DispatchLabelsAsync(
        Guid tenantId, Guid? branchId, string terminalName, string? printerName, int widthMm, int heightMm, IReadOnlyList<ProductLabel> labels, CancellationToken ct);
}

public sealed class PrintJobDispatcher(
    IPrintTerminalRegistry registry,
    IHubContext<PrintHub> hub) : IPrintJobDispatcher
{
    public IReadOnlyList<PrintTerminalDto> ListTerminals(Guid tenantId, Guid? branchId) =>
        registry.List(tenantId, branchId)
            .Select(t => new PrintTerminalDto(t.TerminalName, t.BranchId, t.Printers, t.ConnectedAt))
            .ToList();

    public async Task<Result> DispatchReceiptAsync(
        Guid tenantId,
        Guid? branchId,
        string terminalName,
        string? printerName,
        ReceiptDto receipt,
        CancellationToken ct)
    {
        var terminal = registry.FindByName(tenantId, branchId, terminalName);
        if (terminal is null)
        {
            return Error.NotFound("print.terminal_offline", "برنامج الطباعة لهذا الجهاز غير متصل");
        }

        await hub.Clients.Client(terminal.ConnectionId)
            .SendAsync("PrintReceipt", new { printerName, receipt }, ct);

        return Result.Success();
    }

    public async Task<Result> DispatchLabelsAsync(
        Guid tenantId,
        Guid? branchId,
        string terminalName,
        string? printerName,
        int widthMm,
        int heightMm,
        IReadOnlyList<ProductLabel> labels,
        CancellationToken ct)
    {
        var terminal = registry.FindByName(tenantId, branchId, terminalName);
        if (terminal is null)
        {
            return Error.NotFound("print.terminal_offline", "برنامج الطباعة لهذا الجهاز غير متصل");
        }

        await hub.Clients.Client(terminal.ConnectionId)
            .SendAsync("PrintLabels", new { printerName, widthMm, heightMm, labels }, ct);

        return Result.Success();
    }

    public async Task<Result> DispatchOpenDrawerAsync(
        Guid tenantId,
        Guid? branchId,
        string terminalName,
        string? printerName,
        CancellationToken ct)
    {
        var terminal = registry.FindByName(tenantId, branchId, terminalName);
        if (terminal is null)
        {
            return Error.NotFound("print.terminal_offline", "برنامج الطباعة لهذا الجهاز غير متصل");
        }

        await hub.Clients.Client(terminal.ConnectionId)
            .SendAsync("OpenDrawer", new { printerName }, ct);

        return Result.Success();
    }
}
