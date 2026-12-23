namespace Medix.Modules.Inventory.Domain;

public static class ReorderReasons
{
    public const string OutOfStock = "out";
    public const string BelowLevel = "below_level";
    public const string RunsOutSoon = "runs_out";
}

public sealed record ReorderPlan(string? Reason, decimal DailyAverage, int? DaysOfCover, int SuggestedQtyBase);

/// <summary>Pure rule for what to reorder and how much, from recent sales and the product's reorder level.</summary>
public static class ReorderPlanner
{
    public const int SalesWindowDays = 30;
    public const int RunsOutWithinDays = 7;
    private const int MinHistoryDays = 7;

    public static ReorderPlan Plan(
        int availableBase,
        int reorderLevelBase,
        int netSoldBase,
        int historyDays,
        int coverDays,
        int purchaseUnitFactor)
    {
        // A product received yesterday must not look as if it sells a month's quantity in one day.
        int days = Math.Clamp(historyDays, MinHistoryDays, SalesWindowDays);
        decimal daily = Math.Max(0, netSoldBase) / (decimal)days;
        int? cover = daily > 0m ? (int)Math.Min(9999m, Math.Floor(availableBase / daily)) : null;

        string? reason = availableBase <= 0 && (daily > 0m || reorderLevelBase > 0) ? ReorderReasons.OutOfStock
            : reorderLevelBase > 0 && availableBase <= reorderLevelBase ? ReorderReasons.BelowLevel
            : cover <= RunsOutWithinDays ? ReorderReasons.RunsOutSoon
            : null;

        decimal target = Math.Max(daily * coverDays, reorderLevelBase);
        decimal missing = target - Math.Max(0, availableBase);
        int factor = Math.Max(1, purchaseUnitFactor);
        int suggested = reason is null || missing <= 0m ? 0 : (int)Math.Ceiling(missing / factor) * factor;
        return new ReorderPlan(reason, decimal.Round(daily, 2, MidpointRounding.AwayFromZero), cover, suggested);
    }
}
