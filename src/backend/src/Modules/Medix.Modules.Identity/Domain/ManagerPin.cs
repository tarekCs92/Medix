namespace Medix.Modules.Identity.Domain;

/// <summary>Rules for the short code a manager types on a cashier's screen.</summary>
public static class ManagerPin
{
    public const int MinLength = 4;
    public const int MaxLength = 6;

    public static bool IsWellFormed(string? pin) =>
        pin is { Length: >= MinLength and <= MaxLength } && pin.All(char.IsAsciiDigit);

    /// <summary>1111, 1234 and 4321 are the first codes anyone tries.</summary>
    public static bool IsTooEasy(string pin)
    {
        var steps = pin.Zip(pin.Skip(1), (a, b) => b - a).Distinct().ToList();
        return steps.Count == 1 && steps[0] is 0 or 1 or -1;
    }
}
