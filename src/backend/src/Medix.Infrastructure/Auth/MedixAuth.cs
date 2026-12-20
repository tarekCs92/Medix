using Microsoft.AspNetCore.Http;

namespace Medix.Infrastructure.Auth;

public static class MedixAuth
{
    /// <summary>Default scheme: forwards to the UI cookie, Admin cookie, or JWT bearer (/api).</summary>
    public const string Scheme = "Medix";

    /// <summary>Separate cookie scheme for platform admins (/admin/*), Cloud mode only.</summary>
    public const string AdminCookieScheme = "Medix.Admin";

    public static bool IsApiRequest(HttpRequest request) =>
        request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);

    public static bool IsHubRequest(HttpRequest request) =>
        request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase);

    public static bool IsAdminPath(HttpRequest request) =>
        request.Path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase);

    public static bool IsPlatformApiPath(HttpRequest request) =>
        request.Path.StartsWithSegments("/api/platform", StringComparison.OrdinalIgnoreCase);
}
