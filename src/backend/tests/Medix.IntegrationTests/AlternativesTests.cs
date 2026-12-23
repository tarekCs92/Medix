using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Identity.Features;
using Medix.Modules.Inventory.Features;
using Medix.SharedKernel;
using Medix.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using MiniExcelLibs;

namespace Medix.IntegrationTests;

public partial class AlternativesTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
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
    public async Task Alternatives_distinguish_exact_generics_from_therapeutic_alternatives_and_respect_isolation()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await LoginAsAsync(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);
        string token = owner.AccessToken;

        // 1. Source drug (out of stock): Augmentin ALT
        var pAug = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", token, new CreateProductRequest(
                "ALT-AUG", "أوجمنتين بديل", "Augmentin ALT", "Amoxicillin + Clavulanic Acid", "GSK", null,
                ProductTypes.Drug, true, true, 0m, 5, 10, 10, true,
                [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)],
                [], "Antibiotic")),
            ct)).Content.ReadFromJsonAsync<ProductDetailDto>(ct);

        // 2. Exact generic (in stock 15 base): Hibiotic ALT
        var pHib = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", token, new CreateProductRequest(
                "ALT-HIB", "هايبوتك بديل", "Hibiotic ALT", "Clavulanate + Amoxycillin", "Amoun", null,
                ProductTypes.Drug, true, true, 0m, 5, 10, 10, true,
                [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)],
                [], "Antibiotic")),
            ct)).Content.ReadFromJsonAsync<ProductDetailDto>(ct);

        // 3. Therapeutic alternative (different active, same class, in stock 10 base): Zithromax ALT
        var pZit = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", token, new CreateProductRequest(
                "ALT-ZIT", "زيثروماكس بديل", "Zithromax ALT", "Azithromycin", "Pfizer", null,
                ProductTypes.Drug, true, true, 0m, 5, 1, 1, true,
                [new ProductUnitInput("علبة", 1, true)],
                [], "Antibiotic")),
            ct)).Content.ReadFromJsonAsync<ProductDetailDto>(ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using (var ms = new MemoryStream())
        {
            ms.SaveAs(new[]
            {
                new { product_code = pHib!.Code, batch_no = "H-OK", expiry_date = today.AddDays(180).ToString("yyyy-MM-dd"), qty_packs = 1, qty_base = 15, sell_price = 170m, unit_cost_base = 13m },
                new { product_code = pHib.Code, batch_no = "H-EXP", expiry_date = today.AddDays(-5).ToString("yyyy-MM-dd"), qty_packs = 1, qty_base = 50, sell_price = 170m, unit_cost_base = 13m },
                new { product_code = pZit!.Code, batch_no = "Z-OK", expiry_date = today.AddDays(180).ToString("yyyy-MM-dd"), qty_packs = 10, qty_base = 10, sell_price = 160m, unit_cost_base = 120m },
            }, excelType: ExcelType.XLSX);

            using var form = new MultipartFormDataContent();
            var content = new ByteArrayContent(ms.ToArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
            form.Add(content, "file", "alt-opening.xlsx");

            var impReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/opening-stock/import") { Content = form };
            impReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(impReq, ct)).StatusCode);
        }

        // Log in Razor UI client BEFORE searching so cold-start state shows no drugs.
        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        string loginHtml = await browser.GetStringAsync("/account/login", ct);
        string csrf = TokenInput().Match(loginHtml).Groups[1].Value;
        await browser.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = csrf,
            ["TenantCode"] = MedixApiFactory.SeedTenant,
            ["UserName"] = MedixApiFactory.SeedUser,
            ["Password"] = MedixApiFactory.SeedPassword,
        }), ct);

        var coldRes = await browser.GetAsync("/Catalog/Alternatives", ct);
        Assert.Equal(HttpStatusCode.OK, coldRes.StatusCode);
        string coldHtml = await coldRes.Content.ReadAsStringAsync(ct);
        Assert.Contains("dir=\"rtl\"", coldHtml);
        Assert.Contains("ابحث عن أي دواء لعرض المثائل والبدائل المتاحة", coldHtml);
        Assert.DoesNotContain("أوجمنتين بديل", coldHtml);
        Assert.DoesNotContain("هايبوتك بديل", coldHtml);
        Assert.DoesNotContain("زيثروماكس بديل", coldHtml);
        Assert.DoesNotContain("cdn.", coldHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", coldHtml, StringComparison.OrdinalIgnoreCase);

        // Lookup alternatives for Augmentin ALT (offline mode: includeOnline=false) -> search count = 1
        var altRes = await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/catalog/alternatives?q={pAug!.Code}&includeOnline=false", token), ct);
        Assert.Equal(HttpStatusCode.OK, altRes.StatusCode);
        var alt = (await altRes.Content.ReadFromJsonAsync<DrugAlternativesResponse>(ct))!;

        Assert.Equal(pAug.Id, alt.SourceProductId);
        Assert.Equal(0, alt.SourceStockBase);

        var exact = Assert.Single(alt.ExactGenerics, x => x.InPharmacyCatalog);
        Assert.Equal(pHib.Id, exact.ProductId);
        Assert.Equal(15, exact.TotalSellableBase); // expired batch excluded!

        var therapeutic = Assert.Single(alt.TherapeuticAlternatives, x => x.InPharmacyCatalog);
        Assert.Equal(pZit.Id, therapeutic.ProductId);
        Assert.Equal(10, therapeutic.TotalSellableBase);

        // Tenant B cannot see Tenant A's catalog products as alternatives.
        await factory.CreateUserAsync("alt-tenant-b", "ownerb", "Pass@B123", isOwner: true);
        var loginB = await LoginAsAsync("alt-tenant-b", "ownerb", "Pass@B123");
        var altB = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/catalog/alternatives?q=Amoxicillin%20%2B%20Clavulanic%20Acid&includeOnline=false", loginB.AccessToken), ct))
            .Content.ReadFromJsonAsync<DrugAlternativesResponse>(ct);
        Assert.DoesNotContain(altB!.ExactGenerics, x => x.ProductId == pHib.Id);

        // Second search for pAug via UI -> search count = 2
        var pageRes = await browser.GetAsync($"/Catalog/Alternatives?q={pAug.Code}&includeOnline=false", ct);
        Assert.Equal(HttpStatusCode.OK, pageRes.StatusCode);
        string html = await pageRes.Content.ReadAsStringAsync(ct);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("هايبوتك بديل", html);
        Assert.Contains("زيثروماكس بديل", html);
        Assert.DoesNotContain("cdn.", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);

        // Search pHib once via UI -> search count = 1 (leave pZit unsearched = 0)
        var hibPageRes = await browser.GetAsync($"/Catalog/Alternatives?productId={pHib.Id}&includeOnline=false", ct);
        Assert.Equal(HttpStatusCode.OK, hibPageRes.StatusCode);

        // Landing view now shows ONLY searched drugs ordered descending by search count.
        var popularRes = await browser.GetAsync("/Catalog/Alternatives", ct);
        Assert.Equal(HttpStatusCode.OK, popularRes.StatusCode);
        string popularHtml = await popularRes.Content.ReadAsStringAsync(ct);
        Assert.Contains("dir=\"rtl\"", popularHtml);
        Assert.Contains("الأكثر بحثاً", popularHtml);
        Assert.Contains("أوجمنتين بديل", popularHtml);
        Assert.Contains("هايبوتك بديل", popularHtml);
        Assert.DoesNotContain("زيثروماكس بديل", popularHtml);
        Assert.True(
            popularHtml.IndexOf("أوجمنتين بديل", StringComparison.Ordinal) < popularHtml.IndexOf("هايبوتك بديل", StringComparison.Ordinal),
            "Expected higher-search-count drug to appear before lower-search-count drug.");
        Assert.DoesNotContain("cdn.", popularHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", popularHtml, StringComparison.OrdinalIgnoreCase);

        var suggestRes = await browser.GetAsync("/Catalog/Alternatives/Suggest?q=ALT-HIB", ct);
        Assert.Equal(HttpStatusCode.OK, suggestRes.StatusCode);
        string suggestJson = await suggestRes.Content.ReadAsStringAsync(ct);
        Assert.Contains("ALT-HIB", suggestJson);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
