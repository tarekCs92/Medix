using System.Collections.Concurrent;

namespace Medix.Web.Printing;

public sealed record ConnectedPrintTerminal(
    string ConnectionId,
    Guid TenantId,
    Guid? BranchId,
    string TerminalName,
    IReadOnlyList<string> Printers,
    DateTimeOffset ConnectedAt);

public interface IPrintTerminalRegistry
{
    void Register(ConnectedPrintTerminal terminal);
    void Unregister(string connectionId);
    IReadOnlyList<ConnectedPrintTerminal> List(Guid tenantId, Guid? branchId);
    ConnectedPrintTerminal? FindByName(Guid tenantId, Guid? branchId, string terminalName);
}

public sealed class PrintTerminalRegistry : IPrintTerminalRegistry
{
    private readonly ConcurrentDictionary<string, ConnectedPrintTerminal> _terminals = new(StringComparer.Ordinal);

    public void Register(ConnectedPrintTerminal terminal)
    {
        // Drop any stale connection for the same tenant + terminal name.
        foreach (var existing in _terminals.Values.Where(t =>
                     t.TenantId == terminal.TenantId
                     && t.BranchId == terminal.BranchId
                     && string.Equals(t.TerminalName, terminal.TerminalName, StringComparison.OrdinalIgnoreCase)
                     && t.ConnectionId != terminal.ConnectionId))
        {
            _terminals.TryRemove(existing.ConnectionId, out _);
        }

        _terminals[terminal.ConnectionId] = terminal;
    }

    public void Unregister(string connectionId) => _terminals.TryRemove(connectionId, out _);

    public IReadOnlyList<ConnectedPrintTerminal> List(Guid tenantId, Guid? branchId) =>
        _terminals.Values
            .Where(t => t.TenantId == tenantId && (branchId is null || t.BranchId == null || t.BranchId == branchId))
            .OrderBy(t => t.TerminalName, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public ConnectedPrintTerminal? FindByName(Guid tenantId, Guid? branchId, string terminalName) =>
        _terminals.Values.FirstOrDefault(t =>
            t.TenantId == tenantId
            && (branchId is null || t.BranchId == null || t.BranchId == branchId)
            && string.Equals(t.TerminalName, terminalName, StringComparison.OrdinalIgnoreCase));
}
