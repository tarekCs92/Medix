using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Identity.Features;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Inventory.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniExcelLibs;

namespace Medix.IntegrationTests;

public partial class InventoryTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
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
    public async Task Opening_import_expiry_alerts_shortages_counts_adjustments_and_rebuild_work_end_to_end()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await LoginAsAsync(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);
        string token = owner.AccessToken;

        // Create two products: one stocked with reorder level 50, one zero-stock with reorder level 20.
        var p1 = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", token, new CreateProductRequest(
                "INV-01", "صنف جرد", "Count Product", "Active1", null, null,
                ProductTypes.Drug, false, true, 0m, 50, 10, 10, true,
                [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)],
                [])),
            ct)).Content.ReadFromJsonAsync<ProductDetailDto>(ct);

        var p2 = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", token, new CreateProductRequest(
                "INV-02", "صنف ناقص", "Shortage Product", "Active2", null, null,
                ProductTypes.Drug, false, true, 0m, 20, 1, 1, true,
                [new ProductUnitInput("علبة", 1, true)],
                [])),
            ct)).Content.ReadFromJsonAsync<ProductDetailDto>(ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = new[]
        {
            new
            {
                product_code = p1!.Code,
                batch_no = "OP-EXP",
                expiry_date = today.AddDays(-5).ToString("yyyy-MM-dd"),
                qty_packs = 1,
                qty_base = 10,
                sell_price = 100m,
                unit_cost_base = 8m,
            },
            new
            {
                product_code = p1.Code,
                batch_no = "OP-NEAR",
                expiry_date = today.AddDays(25).ToString("yyyy-MM-dd"),
                qty_packs = 2,
                qty_base = 20,
                sell_price = 100m,
                unit_cost_base = 8m,
            },
            new
            {
                product_code = "NO-SUCH-CODE",
                batch_no = "BAD",
                expiry_date = today.AddDays(100).ToString("yyyy-MM-dd"),
                qty_packs = 1,
                qty_base = 5,
                sell_price = 10m,
                unit_cost_base = 5m,
            },
        };
        using var ms = new MemoryStream();
        ms.SaveAs(rows, excelType: ExcelType.XLSX);

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(ms.ToArray());
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(fileContent, "file", "opening.xlsx");

        var impReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/opening-stock/import") { Content = form };
        impReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var impRes = await _client.SendAsync(impReq, ct);
        Assert.Equal(HttpStatusCode.OK, impRes.StatusCode);
        var impSummary = (await impRes.Content.ReadFromJsonAsync<ImportResultDto>(ct))!;
        Assert.Equal(2, impSummary.Created);
        Assert.Equal(1, impSummary.Skipped);
        Assert.Single(impSummary.Errors);

        // 1. Expiry alerts show 1 expired + 1 near-expiry.
        var alerts = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/inventory/alerts/expiry", token), ct))
            .Content.ReadFromJsonAsync<ExpiryAlertsDto>(ct);
        Assert.Contains(alerts!.Expired, b => b.BatchNo == "OP-EXP");
        Assert.Contains(alerts.NearExpiry, b => b.BatchNo == "OP-NEAR");

        // 2. Shortages report includes p1 (available 20 <= reorder 50, expired ignored) AND p2 (0 <= 20).
        var shortages = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/inventory/reports/shortages", token), ct))
            .Content.ReadFromJsonAsync<List<ReorderItemDto>>(ct);
        Assert.Contains(shortages!, s => s.ProductId == p1.Id && s.CurrentAvailableQtyBase == 20 && s.ShortageBase == 30);
        Assert.Contains(shortages!, s => s.ProductId == p2!.Id && s.CurrentAvailableQtyBase == 0 && s.ShortageBase == 20);

        // 3. Block & unblock batch.
        var nearBatch = alerts.NearExpiry.First(b => b.BatchNo == "OP-NEAR");
        var blkRes = await _client.SendAsync(Authed(HttpMethod.Post, $"/api/inventory/batches/{nearBatch.BatchId}/toggle-block", token), ct);
        Assert.True(await blkRes.Content.ReadFromJsonAsync<bool>(ct));
        var unblkRes = await _client.SendAsync(Authed(HttpMethod.Post, $"/api/inventory/batches/{nearBatch.BatchId}/toggle-block", token), ct);
        Assert.False(await unblkRes.Content.ReadFromJsonAsync<bool>(ct));

        // 4. Stock adjustment: draft -> reject negative -> post valid adjustment.
        var badAdj = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/inventory/adjustments", token,
                new CreateAdjustmentRequest(null, StockAdjustmentReason.Damaged, "test", [new AdjustmentLineInput(nearBatch.BatchId, -999)])),
            ct)).Content.ReadFromJsonAsync<AdjustmentDetailDto>(ct);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/inventory/adjustments/{badAdj!.Id}/post", token), ct)).StatusCode);

        var goodAdj = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/inventory/adjustments", token,
                new CreateAdjustmentRequest(null, StockAdjustmentReason.Damaged, "كسر", [new AdjustmentLineInput(nearBatch.BatchId, -5)])),
            ct)).Content.ReadFromJsonAsync<AdjustmentDetailDto>(ct);
        var postedAdj = await (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/inventory/adjustments/{goodAdj!.Id}/post", token), ct))
            .Content.ReadFromJsonAsync<AdjustmentDetailDto>(ct);
        Assert.Equal(StockDocumentStatus.Posted, postedAdj!.Status);
        Assert.StartsWith("B01-ADJ", postedAdj.Number);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/inventory/adjustments/{goodAdj.Id}/cancel", token), ct)).StatusCode);

        // 5. Stock count: start full -> update counted qty on OP-NEAR from 15 to 18 -> post -> balance becomes 18.
        var countDraft = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/inventory/counts", token,
                new StartStockCountRequest(null, StockCountScope.Full, null, null, "جرد شهري")),
            ct)).Content.ReadFromJsonAsync<StockCountDetailDto>(ct);
        var countLine = countDraft!.Lines.First(l => l.BatchId == nearBatch.BatchId);
        Assert.Equal(15, countLine.SystemQtyBase);

        await _client.SendAsync(
            Authed(HttpMethod.Put, $"/api/inventory/counts/{countDraft.Id}/lines", token,
                new UpdateStockCountLinesRequest([new CountLineUpdateInput(countLine.Id, 18)])),
            ct);
        var postedCount = await (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/inventory/counts/{countDraft.Id}/post", token), ct))
            .Content.ReadFromJsonAsync<StockCountDetailDto>(ct);
        Assert.Equal(StockDocumentStatus.Posted, postedCount!.Status);
        Assert.StartsWith("B01-C", postedCount.Number);

        // 6. Corrupt stock_balances directly in SQL and verify Rebuild fixes it back to 18.
        using (var scope = factory.Services.CreateScope())
        {
            var invDb = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            using (TenantScope.Begin(owner.User.TenantId))
            {
                var bal = await invDb.StockBalances.FirstAsync(sb => sb.BatchId == nearBatch.BatchId, ct);
                Assert.Equal(18, bal.QtyBase);
                bal.QtyBase = 999;
                await invDb.SaveChangesAsync(ct);
            }
        }

        var rebuild = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/inventory/balances/rebuild", token), ct))
            .Content.ReadFromJsonAsync<RebuildBalancesResultDto>(ct);
        Assert.True(rebuild!.FixedBatches >= 1);

        using (var scope = factory.Services.CreateScope())
        {
            var invDb = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            using (TenantScope.Begin(owner.User.TenantId))
            {
                var bal = await invDb.StockBalances.AsNoTracking().FirstAsync(sb => sb.BatchId == nearBatch.BatchId, ct);
                Assert.Equal(18, bal.QtyBase);
            }
        }
    }

    [Fact]
    public async Task Inventory_razor_ui_renders_all_pages_without_cdn()
    {
        var ct = TestContext.Current.CancellationToken;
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

        string[] paths =
        [
            "/Inventory/Stock",
            "/Inventory/Stock/ExpiryAlerts",
            "/Inventory/Stock/Shortages",
            "/Inventory/Counts",
            "/Inventory/Adjustments",
            "/Inventory/Stock/OpeningImport",
        ];

        foreach (string path in paths)
        {
            var res = await browser.GetAsync(path, ct);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            string html = await res.Content.ReadAsStringAsync(ct);
            Assert.DoesNotContain("cdn.", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);
        }
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
