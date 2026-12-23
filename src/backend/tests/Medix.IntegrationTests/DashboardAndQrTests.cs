using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Medix.IntegrationTests;

public sealed partial class DashboardAndQrTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
{
    [Fact]
    public async Task Home_shows_branch_qr_and_pharmacy_stats_and_admin_shows_global_stats()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true,
        });

        // 1. Public anonymous branch QR landing page works without login.
        var qrPageRes = await browser.GetAsync("/p/alpha/B01", ct);
        Assert.Equal(HttpStatusCode.OK, qrPageRes.StatusCode);
        string qrPageHtml = await qrPageRes.Content.ReadAsStringAsync(ct);
        Assert.Contains("صيدلية ألفا", qrPageHtml);
        Assert.Contains("B01", qrPageHtml);
        Assert.DoesNotContain("cdn.", qrPageHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", qrPageHtml, StringComparison.OrdinalIgnoreCase);

        // Unknown pharmacy/branch returns 404.
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/p/unknown/B99", ct)).StatusCode);

        // 2. Pharmacy user login -> Home (/) shows inline SVG QR code & always-populated pharmacy snapshot stats.
        string loginHtml = await browser.GetStringAsync("/account/login", ct);
        string afToken = TokenInput().Match(loginHtml).Groups[1].Value;
        var postLogin = await browser.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = afToken,
            ["TenantCode"] = MedixApiFactory.SeedTenant,
            ["UserName"] = MedixApiFactory.SeedUser,
            ["Password"] = MedixApiFactory.SeedPassword,
        }), ct);
        Assert.Equal(HttpStatusCode.OK, postLogin.StatusCode);

        string homeHtml = await browser.GetStringAsync("/", ct);
        Assert.Contains("dir=\"rtl\"", homeHtml);
        Assert.Contains("medix-qr-svg", homeHtml);
        Assert.Contains("/p/alpha/B01", homeHtml);
        Assert.Contains("ملخص الصيدلية", homeHtml);
        Assert.Contains("الأصناف النشطة", homeHtml);
        Assert.DoesNotContain("cdn.", homeHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", homeHtml, StringComparison.OrdinalIgnoreCase);

        // 3. Platform Admin login -> /Admin shows global system-wide stats & recent pharmacies table.
        string adminLoginHtml = await browser.GetStringAsync("/admin/login", ct);
        string adminToken = TokenInput().Match(adminLoginHtml).Groups[1].Value;
        var postAdminLogin = await browser.PostAsync("/admin/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = adminToken,
            ["UserName"] = MedixApiFactory.SeedPlatformAdmin,
            ["Password"] = MedixApiFactory.SeedPlatformAdminPassword,
        }), ct);
        Assert.Equal(HttpStatusCode.OK, postAdminLogin.StatusCode);

        string adminDashHtml = await browser.GetStringAsync("/Admin", ct);
        Assert.Contains("dir=\"rtl\"", adminDashHtml);
        Assert.Contains("إجمالي الصيدليات", adminDashHtml);
        Assert.Contains("الفروع وأجهزة Edge", adminDashHtml);
        Assert.Contains("قاعدة الأدوية المركزية", adminDashHtml);
        Assert.Contains("أحدث الصيدليات المسجلة", adminDashHtml);
        Assert.Contains("alpha", adminDashHtml);
        Assert.DoesNotContain("cdn.", adminDashHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", adminDashHtml, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
