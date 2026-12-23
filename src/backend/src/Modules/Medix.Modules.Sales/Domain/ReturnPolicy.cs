using Medix.SharedKernel;

namespace Medix.Modules.Sales.Domain;

/// <summary>When a return with an invoice needs a manager: it came back too late, or the item must not come back.</summary>
public static class ReturnPolicy
{
    public static int DaysSinceSale(DateTimeOffset soldAt, DateTimeOffset now) =>
        Math.Max(0, CairoTime.Today(now).DayNumber - CairoTime.Today(soldAt).DayNumber);

    /// <summary><paramref name="returnDays"/> 0 means the branch set no limit.</summary>
    public static bool IsLate(DateTimeOffset soldAt, DateTimeOffset now, int returnDays) =>
        returnDays > 0 && DaysSinceSale(soldAt, now) > returnDays;
}
