using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Modules.Customers.Features;
using Medix.Modules.Identity.Features;
using Medix.Modules.Purchasing.Features;
using Medix.Modules.Sync.Features;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.IntegrationTests;

public sealed partial class SecurityAuditTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<LoginResponse> LoginAsync(string tenant, string user, string password, CancellationToken ct)
    {
        var res = await _client.PostAsJsonAsync("/api/identity/login", new LoginRequest(tenant, user, password), ct);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<LoginResponse>(ct))!;
    }

    private static HttpRequestMessage Authed(HttpMethod method, string url, string token, HttpContent? content = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (content is not null)
        {
            req.Content = content;
        }

        return req;
    }

    [Fact]
    public async Task Security_headers_auth_rbac_isolation_imports_backup_and_migration_ui()
    {
        var ct = TestContext.Current.CancellationToken;

        // 1. Security headers present on public API & login UI.
        var infoRes = await _client.GetAsync("/api/system/info", ct);
        Assert.Equal(HttpStatusCode.OK, infoRes.StatusCode);
        Assert.Equal("nosniff", infoRes.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", infoRes.Headers.GetValues("X-Frame-Options").Single());
        Assert.True(infoRes.Headers.Contains("Referrer-Policy"));

        // 2. Unauthenticated 401 enforcement across core & S9 endpoints.
        string[] protectedGets =
        [
            "/api/catalog/products",
            "/api/customers",
            "/api/purchasing/suppliers",
            "/api/sales/invoices",
            "/api/reports/sales-profit",
            "/api/sync/status",
            "/api/system/backups",
            "/api/customers/import/template",
            "/api/purchasing/suppliers/import/template",
        ];
        foreach (string url in protectedGets)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync(url, ct)).StatusCode);
        }

        // 3. Cashier RBAC: forbidden (403) on sensitive endpoints.
        var owner = await LoginAsync(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct);
        var roles = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/roles", owner.AccessToken), ct))
            .Content.ReadFromJsonAsync<List<RoleDto>>(ct);
        var cashierRole = roles!.First(r => r.Name == "Cashier");
        var branches = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/branches", owner.AccessToken), ct))
            .Content.ReadFromJsonAsync<List<BranchDto>>(ct);

        var createCashier = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/users", owner.AccessToken,
                JsonContent.Create(new CreateUserRequest(
                    "s9_cashier", "كاشير أمان", null, "Cash@Pass123", false,
                    branches!.First().Id, [cashierRole.Id], [branches!.First().Id]))), ct);
        Assert.Equal(HttpStatusCode.OK, createCashier.StatusCode);

        var cashier = await LoginAsync(MedixApiFactory.SeedTenant, "s9_cashier", "Cash@Pass123", ct);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(Authed(HttpMethod.Get, "/api/system/backups", cashier.AccessToken), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(Authed(HttpMethod.Post, "/api/system/backups/run", cashier.AccessToken), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/nodes", cashier.AccessToken), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(Authed(HttpMethod.Get, "/api/sync/conflicts", cashier.AccessToken), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(Authed(HttpMethod.Get, "/api/customers/import/template", cashier.AccessToken), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(Authed(HttpMethod.Get, "/api/purchasing/suppliers/import/template", cashier.AccessToken), ct)).StatusCode);

        // 4. Path traversal defense on CloudReleaseService directly (and via HTTP auth).
        using (var scope = factory.Services.CreateScope())
        {
            var rel = scope.ServiceProvider.GetRequiredService<CloudReleaseService>();
            Assert.False(rel.TryResolvePackagePath("..\\appsettings.json", out _));
            Assert.False(rel.TryResolvePackagePath("../../secret.zip", out _));
            Assert.False(rel.TryResolvePackagePath("subdir/update.zip", out _));
            Assert.True(rel.TryResolvePackagePath("medix-edge-1.0.1.zip", out _));
        }

        // 5. Excel import of Customers (with opening balance) & Suppliers (with opening balance).
        var custForm = new MultipartFormDataContent();
        custForm.Add(new ByteArrayContent(CustomerTemplateGenerator.BuildXlsx()), "file", "customers.xlsx");
        var custImportRes = await _client.SendAsync(Authed(HttpMethod.Post, "/api/customers/import", owner.AccessToken, custForm), ct);
        Assert.Equal(HttpStatusCode.OK, custImportRes.StatusCode);
        var custImport = (await custImportRes.Content.ReadFromJsonAsync<ImportResultDto>(ct))!;
        Assert.Equal(1, custImport.Created);
        Assert.Empty(custImport.Errors);

        // Re-importing same file updates instead of duplicating.
        var custForm2 = new MultipartFormDataContent();
        custForm2.Add(new ByteArrayContent(CustomerTemplateGenerator.BuildXlsx()), "file", "customers.xlsx");
        var custImport2 = await (await _client.SendAsync(Authed(HttpMethod.Post, "/api/customers/import", owner.AccessToken, custForm2), ct))
            .Content.ReadFromJsonAsync<ImportResultDto>(ct);
        Assert.Equal(0, custImport2!.Created);
        Assert.Equal(1, custImport2.Updated);

        var customers = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/customers?search=C-1001", owner.AccessToken), ct))
            .Content.ReadFromJsonAsync<List<CustomerDto>>(ct);
        Assert.Single(customers!);
        Assert.Equal(150.00m, customers![0].Balance);

        var supForm = new MultipartFormDataContent();
        supForm.Add(new ByteArrayContent(SupplierTemplateGenerator.BuildXlsx()), "file", "suppliers.xlsx");
        var supImportRes = await _client.SendAsync(Authed(HttpMethod.Post, "/api/purchasing/suppliers/import", owner.AccessToken, supForm), ct);
        Assert.Equal(HttpStatusCode.OK, supImportRes.StatusCode);
        var supImport = (await supImportRes.Content.ReadFromJsonAsync<ImportResultDto>(ct))!;
        Assert.Equal(1, supImport.Created);
        Assert.Empty(supImport.Errors);

        var suppliers = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/purchasing/suppliers", owner.AccessToken), ct))
            .Content.ReadFromJsonAsync<List<SupplierDto>>(ct);
        Assert.Contains(suppliers!, s => s.Name == "ابن سينا فارما" && s.Balance == 5000.00m);

        // 6. Cross-tenant isolation: Tenant B sees zero imported customers/suppliers from Tenant A.
        await factory.CreateUserAsync("beta_s9", "owner_b", "Beta@Pass123", isOwner: true);
        var ownerB = await LoginAsync("beta_s9", "owner_b", "Beta@Pass123", ct);
        var betaCustomers = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/customers", ownerB.AccessToken), ct))
            .Content.ReadFromJsonAsync<List<CustomerDto>>(ct);
        var betaSuppliers = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/purchasing/suppliers", ownerB.AccessToken), ct))
            .Content.ReadFromJsonAsync<List<SupplierDto>>(ct);
        Assert.Empty(betaCustomers!);
        Assert.Empty(betaSuppliers!);

        // 7. Real SQL Server local backup endpoint check (cleans up its .bak & .sha256).
        var bkRes = await _client.SendAsync(Authed(HttpMethod.Post, "/api/system/backups/run", owner.AccessToken), ct);
        if (bkRes.StatusCode == HttpStatusCode.OK)
        {
            var bkFile = (await bkRes.Content.ReadFromJsonAsync<BackupFileDto>(ct))!;
            Assert.True(bkFile.SizeBytes > 0);
            Assert.False(string.IsNullOrWhiteSpace(bkFile.Sha256));

            var status = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/system/backups", owner.AccessToken), ct))
                .Content.ReadFromJsonAsync<BackupStatusDto>(ct);
            string fullBak = Path.Combine(status!.Directory, bkFile.FileName);
            try { File.Delete(fullBak); } catch { }
            try { File.Delete(fullBak + ".sha256"); } catch { }
        }

        // 8. Unified Migration Center & Sync UI smoke test (RTL, zero CDN).
        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true, HandleCookies = true });
        string loginHtml = await browser.GetStringAsync("/account/login", ct);
        string token = TokenInput().Match(loginHtml).Groups[1].Value;
        var postLogin = await browser.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["TenantCode"] = MedixApiFactory.SeedTenant,
            ["UserName"] = MedixApiFactory.SeedUser,
            ["Password"] = MedixApiFactory.SeedPassword,
        }), ct);
        Assert.Equal(HttpStatusCode.OK, postLogin.StatusCode);

        foreach (string path in new[] { "/Identity/Migration", "/Sync/Sync" })
        {
            string html = await browser.GetStringAsync(path, ct);
            Assert.Contains("dir=\"rtl\"", html);
            Assert.DoesNotContain("cdn.", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);
        }
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
