namespace Medix.Modules.Sync.Domain;

public static class VersionComparer
{
    public static bool IsOutdated(string? currentVersion, string? minSupportedVersion)
    {
        if (string.IsNullOrWhiteSpace(minSupportedVersion))
        {
            return false;
        }

        if (!TryParseNormalized(minSupportedVersion, out var min))
        {
            return false;
        }

        if (!TryParseNormalized(currentVersion, out var current))
        {
            return true;
        }

        return current < min;
    }

    private static bool TryParseNormalized(string? raw, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string cleaned = raw.Trim().Split('-', '+')[0];
        if (!Version.TryParse(cleaned, out var parsed))
        {
            return false;
        }

        version = new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build),
            Math.Max(0, parsed.Revision));
        return true;
    }
}
