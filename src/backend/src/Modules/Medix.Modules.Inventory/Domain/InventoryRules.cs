namespace Medix.Modules.Inventory.Domain;

public static class ExpiryStatus
{
    public const string Expired = "expired";
    public const string NearExpiry = "near_expiry";
    public const string Ok = "ok";
    public const string None = "none";

    public static readonly string[] All = [Expired, NearExpiry, Ok, None];
}

public static class InventoryRules
{
    /// <summary>Classifies a batch expiry date relative to <paramref name="today"/> and branch <paramref name="nearExpiryDays"/>.</summary>
    public static (string Status, int? DaysToExpiry) ClassifyExpiry(
        DateOnly? expiryDate,
        DateOnly today,
        int nearExpiryDays)
    {
        if (expiryDate is null)
        {
            return (ExpiryStatus.None, null);
        }

        int days = expiryDate.Value.DayNumber - today.DayNumber;
        if (days < 0)
        {
            return (ExpiryStatus.Expired, days);
        }

        if (days <= Math.Max(1, nearExpiryDays))
        {
            return (ExpiryStatus.NearExpiry, days);
        }

        return (ExpiryStatus.Ok, days);
    }
}
