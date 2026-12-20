using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Modules.Identity.Features;
using Medix.Modules.Platform.Contracts;
using Medix.Modules.Platform.Features;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc.Testing;
using MiniExcelLibs;

namespace Medix.IntegrationTests;

public partial class MasterDrugsTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<string> AdminTokenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var res = await _client.PostAsJsonAsync(
            "/api/platform/login",
            new PlatformAdminLoginRequest(MedixApiFactory.SeedPlatformAdmin, MedixApiFactory.SeedPlatformAdminPassword),
            ct);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<PlatformAdminLoginResponse>(ct))!.AccessToken;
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
    public async Task Admin_can_create_search_update_and_import_master_drugs_excel()
    {
        var ct = TestContext.Current.CancellationToken;
        string token = await AdminTokenAsync();

        // Create drug manually.
        var createRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/platform/master-drugs", token, new CreateMasterDrugRequest(
                "TST-100",
                "باراسيتامول تجريبي",
                "Test Paracetamol",
                "Paracetamol",
                "500mg",
                "Tablet",
                "MedixLab",
                "2 strips x 10 tabs",
                UnitTemplateHelper.BuildFromShorthand("علبة", 2, 10),
                35.50m,
                ProductTypes.Drug,
                false,
                "EDA-999",
                true,
                [new MasterDrugBarcodeInfo("6229999000100", 20)])),
            ct);
        Assert.Equal(HttpStatusCode.OK, createRes.StatusCode);
        var created = (await createRes.Content.ReadFromJsonAsync<MasterDrugDto>(ct))!;
        Assert.Equal("TST-100", created.Code);

        // Arabic normalized search + barcode search.
        var byArabic = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/platform/master-drugs?search=باراسيتامول", token), ct))
            .Content.ReadFromJsonAsync<PagedResult<MasterDrugDto>>(ct);
        Assert.Contains(byArabic!.Items, d => d.Id == created.Id);

        var byBarcode = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/platform/master-drugs?search=6229999000100", token), ct))
            .Content.ReadFromJsonAsync<PagedResult<MasterDrugDto>>(ct);
        Assert.Contains(byBarcode!.Items, d => d.Id == created.Id);

        // Template downloads as valid .xlsx.
        var templateRes = await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/platform/master-drugs/template", token), ct);
        Assert.Equal(HttpStatusCode.OK, templateRes.StatusCode);
        Assert.True((await templateRes.Content.ReadAsByteArrayAsync(ct)).Length > 100);

        // Bulk Excel import: 1 new, 1 update existing, 1 invalid row.
        var importRows = new[]
        {
            new
            {
                code = "TST-100",
                trade_name_ar = "باراسيتامول محدث",
                trade_name_en = "Test Paracetamol Updated",
                generic_name = "Paracetamol",
                official_price = 40.00m,
                strip_count = 2,
                strip_units = 10,
                barcode = "6229999000100",
            },
            new
            {
                code = "TST-200",
                trade_name_ar = "أموكسيسيلين مستورد",
                trade_name_en = "Imported Amoxicillin",
                generic_name = "Amoxicillin",
                official_price = 80.00m,
                strip_count = 2,
                strip_units = 8,
                barcode = "6229999000200",
            },
            new
            {
                code = "",
                trade_name_ar = "",
                trade_name_en = "",
                generic_name = "",
                official_price = 10m,
                strip_count = 1,
                strip_units = 1,
                barcode = "",
            },
        };
        using var ms = new MemoryStream();
        ms.SaveAs(importRows, excelType: ExcelType.XLSX);

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(ms.ToArray());
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(fileContent, "file", "drugs.xlsx");

        var importReq = new HttpRequestMessage(HttpMethod.Post, "/api/platform/master-drugs/import") { Content = form };
        importReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var importRes = await _client.SendAsync(importReq, ct);
        Assert.Equal(HttpStatusCode.OK, importRes.StatusCode);

        var summary = (await importRes.Content.ReadFromJsonAsync<ImportResultDto>(ct))!;
        Assert.Equal(1, summary.Created);
        Assert.Equal(1, summary.Updated);
        Assert.Equal(1, summary.Skipped);
        Assert.Single(summary.Errors);
    }

    [Fact]
    public async Task Pharmacy_user_cannot_manage_master_drugs()
    {
        var ct = TestContext.Current.CancellationToken;
        var loginRes = await _client.PostAsJsonAsync(
            "/api/identity/login",
            new LoginRequest(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword),
            ct);
        var owner = (await loginRes.Content.ReadFromJsonAsync<LoginResponse>(ct))!;

        var res = await _client.SendAsync(Authed(HttpMethod.Get, "/api/platform/master-drugs", owner.AccessToken), ct);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Admin_razor_ui_renders_master_drugs_page()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        string html = await browser.GetStringAsync("/admin/login", ct);
        string csrf = TokenInput().Match(html).Groups[1].Value;

        await browser.PostAsync("/admin/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = csrf,
            ["UserName"] = MedixApiFactory.SeedPlatformAdmin,
            ["Password"] = MedixApiFactory.SeedPlatformAdminPassword,
        }), ct);

        var page = await browser.GetAsync("/Admin/MasterDrugs", ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("بانادول", await page.Content.ReadAsStringAsync(ct));
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
