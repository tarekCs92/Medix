namespace Medix.SharedKernel;

/// <summary>Helpers for converting UTC timestamps to/from Africa/Cairo local business dates.</summary>
public static class CairoTime
{
    private static readonly TimeZoneInfo Zone = ResolveCairoTimeZone();

    public static DateTimeOffset ToCairo(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, Zone);

    public static DateOnly Today(DateTimeOffset utcNow) => DateOnly.FromDateTime(ToCairo(utcNow).DateTime);

    public static (DateTimeOffset StartUtc, DateTimeOffset EndUtcExclusive) ToUtcRange(
        DateOnly fromCairo,
        DateOnly toCairo)
    {
        if (fromCairo > toCairo)
        {
            (fromCairo, toCairo) = (toCairo, fromCairo);
        }

        var startLocal = fromCairo.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var endLocal = toCairo.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        var startUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(startLocal, Zone), TimeSpan.Zero);
        var endUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(endLocal, Zone), TimeSpan.Zero);
        return (startUtc, endUtc);
    }

    private static TimeZoneInfo ResolveCairoTimeZone()
    {
        foreach (string id in new[] { "Africa/Cairo", "Egypt Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone("Africa/Cairo", TimeSpan.FromHours(2), "Cairo Standard Time", "Cairo");
    }
}
