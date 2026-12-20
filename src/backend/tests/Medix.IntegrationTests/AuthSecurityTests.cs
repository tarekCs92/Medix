using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Modules.Identity.Features;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Medix.IntegrationTests;

public partial class AuthSecurityTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<LoginResponse> LoginAsAsync(string tenant, string user, string password)
    {
        var ct = TestContext.Current.CancellationToken;
        var res = await _client.PostAsJsonAsync("/api/identity/login", new LoginRequest(tenant, user, password), ct);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<LoginResponse>(ct))!;
    }

    private static HttpRequestMessage Authed(HttpMethod method, string url, string token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        return req;
    }

    [Fact]
    public async Task Refresh_token_rotates_and_reuse_revokes_all_user_tokens()
    {
        var ct = TestContext.Current.CancellationToken;
        await factory.CreateUserAsync("refresh-ph", "cashier1", "Pass@1234", isOwner: true);

        var first = await LoginAsAsync("refresh-ph", "cashier1", "Pass@1234");
        Assert.False(string.IsNullOrWhiteSpace(first.RefreshToken));

        var refreshRes = await _client.PostAsJsonAsync(
            "/api/identity/refresh",
            new RefreshTokenRequest(first.RefreshToken),
            ct);
        Assert.Equal(HttpStatusCode.OK, refreshRes.StatusCode);
        var second = (await refreshRes.Content.ReadFromJsonAsync<LoginResponse>(ct))!;
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);

        // Reusing the already-rotated token triggers theft protection and revokes second as well.
        var reuseRes = await _client.PostAsJsonAsync(
            "/api/identity/refresh",
            new RefreshTokenRequest(first.RefreshToken),
            ct);
        Assert.Equal(HttpStatusCode.Unauthorized, reuseRes.StatusCode);

        var afterReuseRes = await _client.PostAsJsonAsync(
            "/api/identity/refresh",
            new RefreshTokenRequest(second.RefreshToken),
            ct);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuseRes.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_refresh_token()
    {
        var ct = TestContext.Current.CancellationToken;
        await factory.CreateUserAsync("logout-ph", "staff1", "Pass@1234");
        var login = await LoginAsAsync("logout-ph", "staff1", "Pass@1234");

        var logoutRes = await _client.PostAsJsonAsync(
            "/api/identity/logout",
            new RevokeTokenRequest(login.RefreshToken),
            ct);
        Assert.Equal(HttpStatusCode.NoContent, logoutRes.StatusCode);

        var refreshRes = await _client.PostAsJsonAsync(
            "/api/identity/refresh",
            new RefreshTokenRequest(login.RefreshToken),
            ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshRes.StatusCode);
    }

    [Fact]
    public async Task Resetting_password_invalidates_existing_jwt_and_cookie()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, userId) = await factory.CreateUserAsync("stamp-ph", "emp", "OldPass@123");
        await factory.CreateUserAsync("stamp-ph", "owner2", "Owner@1234", isOwner: true);

        var empLogin = await LoginAsAsync("stamp-ph", "emp", "OldPass@123");
        var ownerLogin = await LoginAsAsync("stamp-ph", "owner2", "Owner@1234");

        // Sign emp into the Razor UI cookie too.
        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        string html = await browser.GetStringAsync("/account/login", ct);
        string csrf = TokenInput().Match(html).Groups[1].Value;
        await browser.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = csrf,
            ["TenantCode"] = "stamp-ph",
            ["UserName"] = "emp",
            ["Password"] = "OldPass@123",
        }), ct);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/", ct)).StatusCode);

        // Reset emp's password.
        var resetRes = await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/identity/users/{userId}/reset-password", ownerLogin.AccessToken, new ResetPasswordRequest("NewPass@123")),
            ct);
        Assert.Equal(HttpStatusCode.NoContent, resetRes.StatusCode);

        // Old JWT is immediately rejected.
        var meRes = await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/me", empLogin.AccessToken), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, meRes.StatusCode);

        // Old cookie is immediately rejected and redirected to login.
        var homeRes = await browser.GetAsync("/", ct);
        Assert.Equal(HttpStatusCode.Redirect, homeRes.StatusCode);
        Assert.StartsWith("/account/login", homeRes.Headers.Location!.PathAndQuery, StringComparison.OrdinalIgnoreCase);

        // Old refresh token is revoked.
        var refreshRes = await _client.PostAsJsonAsync("/api/identity/refresh", new RefreshTokenRequest(empLogin.RefreshToken), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshRes.StatusCode);
    }

    [Fact]
    public async Task Permission_policies_and_role_update_stamp_rotation()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await LoginAsAsync(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);

        // Create a role with users.manage only.
        var roleRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/roles", owner.AccessToken,
                new CreateRoleRequest("HR Role", "إدارة المستخدمين", [Permissions.UsersManage])),
            ct);
        Assert.Equal(HttpStatusCode.OK, roleRes.StatusCode);
        var role = (await roleRes.Content.ReadFromJsonAsync<RoleDto>(ct))!;

        var userRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/users", owner.AccessToken,
                new CreateUserRequest("hruser", "موظف موارد", null, "HrPass@123", false, null, [role.Id], [])),
            ct);
        Assert.Equal(HttpStatusCode.OK, userRes.StatusCode);

        var hrLogin = await LoginAsAsync(MedixApiFactory.SeedTenant, "hruser", "HrPass@123");

        // Has users.manage => 200.
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/users", hrLogin.AccessToken), ct)).StatusCode);
        // Lacks settings.manage => 403.
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/branches", hrLogin.AccessToken), ct)).StatusCode);

        // Updating role permissions rotates security stamp for assigned users.
        var updateRoleRes = await _client.SendAsync(
            Authed(HttpMethod.Put, $"/api/identity/roles/{role.Id}", owner.AccessToken,
                new UpdateRoleRequest("HR Role", "تم التعديل", [Permissions.CatalogView])),
            ct);
        Assert.Equal(HttpStatusCode.OK, updateRoleRes.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/users", hrLogin.AccessToken), ct)).StatusCode);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
