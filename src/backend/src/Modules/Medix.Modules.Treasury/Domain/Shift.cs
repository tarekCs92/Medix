using Medix.SharedKernel;

namespace Medix.Modules.Treasury.Domain;

/// <summary>Cashier shift per branch (treasury.shifts). One open shift per user per branch. Sync class: branch.</summary>
public sealed class Shift : BranchEntity
{
    public required string Number { get; set; }
    public Guid UserId { get; set; }
    public string? TerminalName { get; set; }
    public DateTimeOffset OpenedAt { get; set; }
    public decimal OpeningCash { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedBy { get; set; }
    public decimal? ExpectedCash { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal? Difference { get; set; }
    public string Status { get; set; } = ShiftStatuses.Open;
    public string? Notes { get; set; }
}

public static class ShiftStatuses
{
    public const string Open = "open";
    public const string Closed = "closed";

    public static readonly string[] All = [Open, Closed];
}
