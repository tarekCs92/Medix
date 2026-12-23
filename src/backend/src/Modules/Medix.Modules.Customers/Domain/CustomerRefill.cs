using Medix.SharedKernel;

namespace Medix.Modules.Customers.Domain;

/// <summary>
/// A medicine the customer takes regularly and when it runs out (customers.customer_refills).
/// Belongs to the branch that serves the customer. Sync class: branch.
/// </summary>
public sealed class CustomerRefill : BranchEntity
{
    public Guid CustomerId { get; set; }
    public Guid ProductId { get; set; }
    public Guid UnitId { get; set; }
    public int UnitFactor { get; set; }
    public decimal Qty { get; set; }
    public int QtyBase { get; set; }

    /// <summary>How many days this quantity lasts.</summary>
    public int IntervalDays { get; set; } = 30;
    public DateOnly NextDueOn { get; set; }
    public DateTimeOffset? LastDispensedAt { get; set; }
    public DateTimeOffset? LastRemindedAt { get; set; }
    public string? Note { get; set; }
}

public static class RefillSchedule
{
    public const int MaxIntervalDays = 365;

    /// <summary>
    /// The day the customer runs out after buying <paramref name="soldBase"/>. More or less than the usual quantity
    /// moves the date in proportion, and buying early adds to what is still at home (one interval at most).
    /// </summary>
    public static DateOnly NextDue(
        DateOnly today, DateOnly currentDue, bool dispensedBefore, int intervalDays, int usualBase, int soldBase)
    {
        int lasts = usualBase <= 0
            ? intervalDays
            : (int)Math.Clamp(Math.Round((decimal)intervalDays * soldBase / usualBase, MidpointRounding.AwayFromZero), 1m, MaxIntervalDays);
        var latestStart = today.AddDays(intervalDays);
        var start = dispensedBefore && currentDue > today
            ? currentDue < latestStart ? currentDue : latestStart
            : today;
        return start.AddDays(lasts);
    }
}
