using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Catalog.Infrastructure;
using Medix.Modules.Identity.Features;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniExcelLibs;

namespace Medix.IntegrationTests;

public partial class CatalogTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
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
    public async Task Categories_products_master_copy_arabic_search_and_excel_import_work_end_to_end()
    {
        var ct = TestContext.Current.CancellationToken;
        await factory.CreateUserAsync("cat-ph", "owner", "Pass@1234", isOwner: true);
        var login = await LoginAsAsync("cat-ph", "owner", "Pass@1234");
        string token = login.AccessToken;

        // 1. Create category.
        var catRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/categories", token,
                new CreateCategoryRequest("مسكنات", "Analgesics", null, 1)),
            ct);
        Assert.Equal(HttpStatusCode.OK, catRes.StatusCode);
        var category = (await catRes.Content.ReadFromJsonAsync<CategoryDto>(ct))!;

        // 2. Search master drugs and copy Panadol into pharmacy catalog.
        var masterList = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/catalog/master-drugs?search=بانادول", token), ct))
            .Content.ReadFromJsonAsync<List<MasterDrugSearchResultDto>>(ct);
        var panadol = masterList!.First(m => m.Code == "MED-001");
        Assert.False(panadol.AlreadyInCatalog);

        var addMasterRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products/from-master", token,
                new AddFromMasterRequest(panadol.Id, null, category.Id, 0m, 10)),
            ct);
        Assert.Equal(HttpStatusCode.OK, addMasterRes.StatusCode);
        var copied = (await addMasterRes.Content.ReadFromJsonAsync<ProductDetailDto>(ct))!;
        Assert.Equal(panadol.Id, copied.MasterDrugId);
        Assert.Equal(3, copied.Units.Count);
        Assert.Single(copied.Barcodes);

        // Duplicate copy is blocked.
        var dupRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products/from-master", token,
                new AddFromMasterRequest(panadol.Id)),
            ct);
        Assert.Equal(HttpStatusCode.Conflict, dupRes.StatusCode);

        // 3. Exact barcode lookup returns product + unit.
        var lookupRes = await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/catalog/products/barcode/{copied.Barcodes[0].Barcode}", token), ct);
        Assert.Equal(HttpStatusCode.OK, lookupRes.StatusCode);
        var lookup = (await lookupRes.Content.ReadFromJsonAsync<BarcodeLookupDto>(ct))!;
        Assert.Equal(copied.Id, lookup.ProductId);
        Assert.Equal(24, lookup.UnitFactor);

        // 4. Arabic normalized search (without hamza/tashkeel).
        var searchRes = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/catalog/products?search=اكسترا", token), ct))
            .Content.ReadFromJsonAsync<PagedResult<ProductListItemDto>>(ct);
        Assert.Contains(searchRes!.Items, p => p.Id == copied.Id);

        // 5. Manual product creation with multi-unit + barcode + update.
        var manualRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", token, new CreateProductRequest(
                "MAN-01",
                "كريم طبي يدوي",
                "Manual Medical Cream",
                "Panthenol",
                "Local",
                category.Id,
                ProductTypes.Cosmetic,
                false,
                true,
                14m,
                5,
                1,
                1,
                true,
                [new ProductUnitInput("علبة", 1, true)],
                [new ProductBarcodeInput("6228888000011", 1)])),
            ct);
        Assert.Equal(HttpStatusCode.OK, manualRes.StatusCode);
        var manual = (await manualRes.Content.ReadFromJsonAsync<ProductDetailDto>(ct))!;
        Assert.Equal(14m, manual.TaxRate);

        // 6. Bulk pharmacy Excel import (creates new category + product).
        var rows = new[]
        {
            new
            {
                code = "IMP-01",
                name_ar = "فيتامين د مستورد",
                name_en = "Vitamin D3",
                generic_name = "Cholecalciferol",
                manufacturer = "Pharco",
                category_name = "فيتامينات مستوردة",
                product_type = "supplement",
                tax_rate = 0m,
                strip_count = 3,
                strip_units = 10,
                barcode = "6227777000011",
            },
        };
        using var ms = new MemoryStream();
        ms.SaveAs(rows, excelType: ExcelType.XLSX);

        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(ms.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(content, "file", "products.xlsx");

        var importReq = new HttpRequestMessage(HttpMethod.Post, "/api/catalog/products/import") { Content = form };
        importReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var importRes = await _client.SendAsync(importReq, ct);
        Assert.Equal(HttpStatusCode.OK, importRes.StatusCode);
        var importSummary = (await importRes.Content.ReadFromJsonAsync<ImportResultDto>(ct))!;
        Assert.Equal(1, importSummary.Created);
        Assert.Empty(importSummary.Errors);
    }

    [Fact]
    public async Task Catalog_data_is_strictly_isolated_between_tenants()
    {
        var ct = TestContext.Current.CancellationToken;
        var (tenantA, _) = await factory.CreateUserAsync("cat-iso-a", "ownera", "Pass@A123", isOwner: true);
        var (tenantB, _) = await factory.CreateUserAsync("cat-iso-b", "ownerb", "Pass@B123", isOwner: true);

        var loginA = await LoginAsAsync("cat-iso-a", "ownera", "Pass@A123");
        var loginB = await LoginAsAsync("cat-iso-b", "ownerb", "Pass@B123");

        var prodARes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", loginA.AccessToken, new CreateProductRequest(
                "ISO-01", "صنف أ", "Product A", null, null, null, ProductTypes.Drug,
                false, true, 0m, 0, 1, 1, true,
                [new ProductUnitInput("علبة", 1, true)],
                [new ProductBarcodeInput("6220000111222", 1)])),
            ct);
        var prodA = (await prodARes.Content.ReadFromJsonAsync<ProductDetailDto>(ct))!;

        // Tenant B can't see A's product, get it by ID, or look up its barcode.
        var listB = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/catalog/products", loginB.AccessToken), ct))
            .Content.ReadFromJsonAsync<PagedResult<ProductListItemDto>>(ct);
        Assert.DoesNotContain(listB!.Items, p => p.Id == prodA.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(Authed(HttpMethod.Get, $"/api/catalog/products/{prodA.Id}", loginB.AccessToken), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(Authed(HttpMethod.Get, "/api/catalog/products/barcode/6220000111222", loginB.AccessToken), ct)).StatusCode);

        // Tenant B CAN create a product with the exact same barcode & code independently.
        var prodBRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", loginB.AccessToken, new CreateProductRequest(
                "ISO-01", "صنف ب", "Product B", null, null, null, ProductTypes.Drug,
                false, true, 0m, 0, 1, 1, true,
                [new ProductUnitInput("علبة", 1, true)],
                [new ProductBarcodeInput("6220000111222", 1)])),
            ct);
        Assert.Equal(HttpStatusCode.OK, prodBRes.StatusCode);

        // DbContext global query filters isolate rows cleanly.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        Assert.Empty(await db.Products.ToListAsync(ct));
        Assert.Empty(await db.ProductBarcodes.ToListAsync(ct));

        using (TenantScope.Begin(tenantA))
        {
            Assert.Contains(await db.Products.Select(p => p.Id).ToListAsync(ct), id => id == prodA.Id);
        }

        using (TenantScope.Begin(tenantB))
        {
            Assert.DoesNotContain(await db.Products.Select(p => p.Id).ToListAsync(ct), id => id == prodA.Id);
        }
    }

    [Fact]
    public async Task Catalog_permissions_and_razor_ui_work()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await LoginAsAsync(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);

        // Create view-only role.
        var roleRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/roles", owner.AccessToken,
                new CreateRoleRequest("Catalog Reader", null, [Permissions.CatalogView])),
            ct);
        var role = (await roleRes.Content.ReadFromJsonAsync<RoleDto>(ct))!;

        await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/users", owner.AccessToken,
                new CreateUserRequest("catviewer", "عرض فقط", null, "ViewPass@123", false, null, [role.Id], [])),
            ct);
        var viewer = await LoginAsAsync(MedixApiFactory.SeedTenant, "catviewer", "ViewPass@123");

        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Authed(HttpMethod.Get, "/api/catalog/products", viewer.AccessToken), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(Authed(HttpMethod.Post, "/api/catalog/categories", viewer.AccessToken,
            new CreateCategoryRequest("ممنوع", null, null)), ct)).StatusCode);

        // Razor UI renders Products list for owner.
        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        string html = await browser.GetStringAsync("/account/login", ct);
        string csrf = TokenInput().Match(html).Groups[1].Value;
        await browser.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = csrf,
            ["TenantCode"] = MedixApiFactory.SeedTenant,
            ["UserName"] = MedixApiFactory.SeedUser,
            ["Password"] = MedixApiFactory.SeedPassword,
        }), ct);

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Catalog/Products", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Catalog/Products/FromMaster", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Catalog/Categories", ct)).StatusCode);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
