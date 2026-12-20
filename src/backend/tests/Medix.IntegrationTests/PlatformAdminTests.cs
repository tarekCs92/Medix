using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Modules.Identity.Features;
using Medix.Modules.Platform.Features;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Medix.IntegrationTests;

public partial class PlatformAdminTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<PlatformAdminLoginResponse> AdminLoginAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var res = await _client.PostAsJsonAsync(
            "/api/platform/login",
            new PlatformAdminLoginRequest(MedixApiFactory.SeedPlatformAdmin, MedixApiFactory.SeedPlatformAdminPassword),
            ct);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<PlatformAdminLoginResponse>(ct))!;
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
    public async Task Pharmacy_user_cannot_access_platform_api_or_admin_ui()
    {
        var ct = TestContext.Current.CancellationToken;
        var loginRes = await _client.PostAsJsonAsync(
            "/api/identity/login",
            new LoginRequest(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword),
            ct);
        var owner = (await loginRes.Content.ReadFromJsonAsync<LoginResponse>(ct))!;

        var apiRes = await _client.SendAsync(Authed(HttpMethod.Get, "/api/platform/tenants", owner.AccessToken), ct);
        Assert.Equal(HttpStatusCode.Forbidden, apiRes.StatusCode);

        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var adminRes = await browser.GetAsync("/admin/Dashboard", ct);
        Assert.Equal(HttpStatusCode.Redirect, adminRes.StatusCode);
        Assert.StartsWith("/admin/login", adminRes.Headers.Location!.PathAndQuery, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Admin_can_create_plan_tenant_and_enforce_max_branches()
    {
        var ct = TestContext.Current.CancellationToken;
        var admin = await AdminLoginAsync();

        // Create a 1-branch plan.
        var planRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/platform/plans", admin.AccessToken,
                new CreatePlanRequest("mini-one", "باقة فرع واحد", "Mini One", 1, "{}", 250m, true)),
            ct);
        Assert.Equal(HttpStatusCode.OK, planRes.StatusCode);
        var plan = (await planRes.Content.ReadFromJsonAsync<PlanDto>(ct))!;

        // Create tenant with that plan + owner user (provisions main branch B01).
        var tenantRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/platform/tenants", admin.AccessToken,
                new CreateTenantRequest(
                    "limited-ph", "صيدلية محدودة", null, null, null, null, null, null,
                    "active", plan.Id, 1, 14, "owner1", "المالك", "Owner@1234")),
            ct);
        Assert.Equal(HttpStatusCode.OK, tenantRes.StatusCode);

        // Log in as the newly provisioned owner.
        var ownerRes = await _client.PostAsJsonAsync(
            "/api/identity/login",
            new LoginRequest("limited-ph", "owner1", "Owner@1234"),
            ct);
        Assert.Equal(HttpStatusCode.OK, ownerRes.StatusCode);
        var owner = (await ownerRes.Content.ReadFromJsonAsync<LoginResponse>(ct))!;

        // Second branch is rejected by max_branches = 1.
        var branchRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/branches", owner.AccessToken,
                new CreateBranchRequest("B02", "فرع تاني", null, null, null, null)),
            ct);
        Assert.Equal(HttpStatusCode.Conflict, branchRes.StatusCode);
    }

    [Fact]
    public async Task Admin_cookie_login_works_for_admin_area()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

        string html = await browser.GetStringAsync("/admin/login", ct);
        string csrf = TokenInput().Match(html).Groups[1].Value;

        var login = await browser.PostAsync("/admin/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = csrf,
            ["UserName"] = MedixApiFactory.SeedPlatformAdmin,
            ["Password"] = MedixApiFactory.SeedPlatformAdminPassword,
        }), ct);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith("medix.admin=", StringComparison.Ordinal));

        var dash = await browser.GetAsync("/admin/Dashboard", ct);
        Assert.Equal(HttpStatusCode.OK, dash.StatusCode);
        Assert.Contains("لوحة تحكم المنصة", await dash.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task Edge_mode_hides_admin_and_platform_api()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var edge = MedixApiFactory.CreateEdge(Guid.NewGuid());
        await edge.InitializeAsync();
        var client = edge.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/admin/login", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/platform/plans", ct)).StatusCode);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
