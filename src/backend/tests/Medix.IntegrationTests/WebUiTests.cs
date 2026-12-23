using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Medix.IntegrationTests;

/// <summary>The Razor pharmacy UI: cookie sign-in, redirects, antiforgery, and keeping /api bearer-only.</summary>
public partial class WebUiTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
{
    private HttpClient NewBrowser() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task<string> AntiforgeryTokenAsync(HttpClient browser, string path)
    {
        string html = await browser.GetStringAsync(path, TestContext.Current.CancellationToken);
        var match = TokenInput().Match(html);
        Assert.True(match.Success, "login form has no antiforgery token");
        return match.Groups[1].Value;
    }

    private static Task<HttpResponseMessage> PostLoginAsync(HttpClient browser, string token, string tenant, string user, string password) =>
        browser.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["TenantCode"] = tenant,
            ["UserName"] = user,
            ["Password"] = password,
        }), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Home_redirects_anonymous_users_to_login()
    {
        var response = await NewBrowser().GetAsync("/", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/account/login", response.Headers.Location!.PathAndQuery, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_page_is_arabic_rtl_and_uses_local_assets()
    {
        string html = await NewBrowser().GetStringAsync("/account/login", TestContext.Current.CancellationToken);

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("كود الصيدلية", html);
        Assert.Contains("/lib/admin-lte/css/adminlte.rtl.min.css", html);
        Assert.DoesNotContain("cdn.", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Owner_signs_in_with_cookie_and_sees_home()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = NewBrowser();
        string token = await AntiforgeryTokenAsync(browser, "/account/login");

        var login = await PostLoginAsync(browser, token, MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith("medix.auth=", StringComparison.Ordinal));

        var home = await browser.GetAsync("/", ct);
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        string html = await home.Content.ReadAsStringAsync(ct);
        Assert.Contains("صيدلية ألفا", html);
    }

    [Fact]
    public async Task Wrong_password_shows_arabic_error_and_no_cookie()
    {
        var browser = NewBrowser();
        string token = await AntiforgeryTokenAsync(browser, "/account/login");

        var login = await PostLoginAsync(browser, token, MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, "wrong-password");

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains("بيانات الدخول غير صحيحة", await login.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(login.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.Any(c => c.StartsWith("medix.auth=", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Login_post_without_antiforgery_token_is_rejected()
    {
        var browser = NewBrowser();

        var login = await browser.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["TenantCode"] = MedixApiFactory.SeedTenant,
            ["UserName"] = MedixApiFactory.SeedUser,
            ["Password"] = MedixApiFactory.SeedPassword,
        }), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, login.StatusCode);
    }

    [Fact]
    public async Task Ui_cookie_does_not_open_the_api()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = NewBrowser();
        string token = await AntiforgeryTokenAsync(browser, "/account/login");
        await PostLoginAsync(browser, token, MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);

        var me = await browser.GetAsync("/api/identity/me", ct);

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Return_url_to_another_site_is_ignored()
    {
        var browser = NewBrowser();
        string token = await AntiforgeryTokenAsync(browser, "/account/login");

        var login = await browser.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["TenantCode"] = MedixApiFactory.SeedTenant,
            ["UserName"] = MedixApiFactory.SeedUser,
            ["Password"] = MedixApiFactory.SeedPassword,
            ["ReturnUrl"] = "https://evil.example/",
        }), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/", login.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Language_switcher_toggles_between_arabic_rtl_and_english_ltr()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = NewBrowser();

        // Default is Arabic RTL with local RTL CSS.
        string defaultHtml = await browser.GetStringAsync("/account/login", ct);
        Assert.Contains("dir=\"rtl\"", defaultHtml);
        Assert.Contains("/lib/admin-lte/css/adminlte.rtl.min.css", defaultHtml);

        // Switch to English LTR.
        string csrf = TokenInput().Match(defaultHtml).Groups[1].Value;
        var switchEn = await browser.PostAsync("/language/set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = csrf,
            ["culture"] = "en-US",
            ["returnUrl"] = "/account/login",
        }), ct);
        Assert.Equal(HttpStatusCode.Redirect, switchEn.StatusCode);

        string enHtml = await browser.GetStringAsync("/account/login", ct);
        Assert.Contains("dir=\"ltr\"", enHtml);
        Assert.Contains("/lib/admin-lte/css/adminlte.min.css", enHtml);
        Assert.Contains("Pharmacy Code", enHtml);
        Assert.Contains("Sign in", enHtml);
        Assert.DoesNotContain("cdn.", enHtml, StringComparison.OrdinalIgnoreCase);

        // Switch back to Arabic RTL.
        string enCsrf = TokenInput().Match(enHtml).Groups[1].Value;
        var switchAr = await browser.PostAsync("/language/set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = enCsrf,
            ["culture"] = "ar-EG",
            ["returnUrl"] = "/account/login",
        }), ct);
        Assert.Equal(HttpStatusCode.Redirect, switchAr.StatusCode);

        string arHtml = await browser.GetStringAsync("/account/login", ct);
        Assert.Contains("dir=\"rtl\"", arHtml);
        Assert.Contains("كود الصيدلية", arHtml);
    }

    [Fact]
    public async Task Login_uses_default_tenant_code_from_config_when_omitted()
    {
        var ct = TestContext.Current.CancellationToken;
        using var customFactory = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Medix:DefaultTenantCode", MedixApiFactory.SeedTenant));
        var browser = customFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

        string loginHtml = await browser.GetStringAsync("/account/login", ct);
        Assert.Contains($"value=\"{MedixApiFactory.SeedTenant}\"", loginHtml);
        string token = TokenInput().Match(loginHtml).Groups[1].Value;

        var login = await browser.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["TenantCode"] = "",
            ["UserName"] = MedixApiFactory.SeedUser,
            ["Password"] = MedixApiFactory.SeedPassword,
        }), ct);

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith("medix.auth=", StringComparison.Ordinal));
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
