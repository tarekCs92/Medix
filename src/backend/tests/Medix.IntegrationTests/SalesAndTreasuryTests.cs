using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Identity.Features;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Inventory.Infrastructure;
using Medix.Modules.Sales.Features;
using Medix.Modules.Treasury.Domain;
using Medix.Modules.Treasury.Features;
using Medix.Modules.Treasury.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniExcelLibs;

namespace Medix.IntegrationTests;

public partial class SalesAndTreasuryTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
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
    public async Task Pos_fefo_split_shifts_held_carts_discount_permissions_and_isolation_work_end_to_end()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await LoginAsAsync(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);
        string token = owner.AccessToken;

        // 1. Create product with Box (10) and Strip (1, base) + barcode.
        const string barcode = "6229990005551";
        var prodRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", token, new CreateProductRequest(
                "POS-01", "بنادول بوست", "Panadol POS Test", "Paracetamol", null, null,
                ProductTypes.Drug, false, true, 0m, 10, 10, 10, true,
                [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)],
                [new ProductBarcodeInput(barcode, 1)])),
            ct);
        Assert.Equal(HttpStatusCode.OK, prodRes.StatusCode);
        var product = (await prodRes.Content.ReadFromJsonAsync<ProductDetailDto>(ct))!;
        var stripUnit = product.Units.First(u => u.IsBase);

        // 2. Seed 4 batches via opening stock import: expired, blocked, near-expiry (10 base @ 100/box), later (20 base @ 120/box).
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = new[]
        {
            new { product_code = product.Code, batch_no = "POS-EXP", expiry_date = today.AddDays(-5).ToString("yyyy-MM-dd"), qty_packs = 1, qty_base = 10, sell_price = 80m, unit_cost_base = 6m },
            new { product_code = product.Code, batch_no = "POS-BLK", expiry_date = today.AddDays(15).ToString("yyyy-MM-dd"), qty_packs = 1, qty_base = 10, sell_price = 90m, unit_cost_base = 7m },
            new { product_code = product.Code, batch_no = "POS-NEAR", expiry_date = today.AddDays(25).ToString("yyyy-MM-dd"), qty_packs = 1, qty_base = 10, sell_price = 100m, unit_cost_base = 8m },
            new { product_code = product.Code, batch_no = "POS-LATER", expiry_date = today.AddDays(180).ToString("yyyy-MM-dd"), qty_packs = 2, qty_base = 20, sell_price = 120m, unit_cost_base = 9m },
        };

        using (var ms = new MemoryStream())
        {
            ms.SaveAs(rows, excelType: ExcelType.XLSX);
            using var form = new MultipartFormDataContent();
            var content = new ByteArrayContent(ms.ToArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
            form.Add(content, "file", "pos-opening.xlsx");

            var impReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/opening-stock/import") { Content = form };
            impReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var impRes = await _client.SendAsync(impReq, ct);
            Assert.Equal(HttpStatusCode.OK, impRes.StatusCode);
            var imp = (await impRes.Content.ReadFromJsonAsync<ImportResultDto>(ct))!;
            Assert.Equal(4, imp.Created);
        }

        // Block POS-BLK.
        var stockPage = await (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/inventory/stock?search={product.Code}&onlyInStock=true", token), ct))
            .Content.ReadFromJsonAsync<PagedResult<StockBatchItemDto>>(ct);
        var blkBatch = stockPage!.Items.First(b => b.BatchNo == "POS-BLK");
        var nearBatch = stockPage.Items.First(b => b.BatchNo == "POS-NEAR");
        var laterBatch = stockPage.Items.First(b => b.BatchNo == "POS-LATER");
        Assert.True(await (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/inventory/batches/{blkBatch.BatchId}/toggle-block", token), ct))
            .Content.ReadFromJsonAsync<bool>(ct));

        // 3. POS barcode search skips expired & blocked -> totalSellableBase == 30, hasNearExpiry == true.
        var searchItems = await (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/sales/pos/search?q={barcode}", token), ct))
            .Content.ReadFromJsonAsync<List<PosProductItemDto>>(ct);
        var found = Assert.Single(searchItems!);
        Assert.Equal(product.Id, found.ProductId);
        Assert.Equal(stripUnit.Id, found.MatchedUnitId);
        Assert.Equal(30, found.TotalSellableBase);
        Assert.True(found.HasNearExpiry);

        // 4. Sale without open shift fails with 409 Conflict.
        var noShiftSale = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", token, new CreateSaleRequest(
                null, null, 0m, 0m, null, null,
                [new CreateSaleLineRequest(product.Id, stripUnit.Id, 1)],
                [new CreateSalePaymentRequest(PaymentMethods.Cash, 10m)])),
            ct);
        Assert.Equal(HttpStatusCode.Conflict, noShiftSale.StatusCode);

        // 5. Open shift + verify duplicate open shift fails with 409.
        var openRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/treasury/shifts/open", token, new OpenShiftRequest(null, 500m, "POS-1", "صباحي")),
            ct);
        Assert.Equal(HttpStatusCode.OK, openRes.StatusCode);
        var shift = (await openRes.Content.ReadFromJsonAsync<ShiftSummaryDto>(ct))!;
        Assert.StartsWith("B01-SH", shift.Number);

        var dupShift = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/treasury/shifts/open", token, new OpenShiftRequest(null, 100m, "POS-1", null)),
            ct);
        Assert.Equal(HttpStatusCode.Conflict, dupShift.StatusCode);

        var curShift = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/treasury/shifts/current", token), ct))
            .Content.ReadFromJsonAsync<ShiftSummaryDto>(ct);
        Assert.Equal(shift.Id, curShift!.Id);

        // 6. Save a held cart and consume it on checkout.
        var held = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/held-carts", token, new SaveHeldCartRequest(null, "عميل منتظر", "[{\"qty\":15}]")),
            ct)).Content.ReadFromJsonAsync<HeldCartDto>(ct);
        var heldListBefore = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/sales/held-carts", token), ct))
            .Content.ReadFromJsonAsync<List<HeldCartDto>>(ct);
        Assert.Contains(heldListBefore!, h => h.Id == held!.Id);

        // 7. Post sale: 15 strips -> FEFO splits 10 @ 10.00 (POS-NEAR) + 5 @ 12.00 (POS-LATER) = 160.00 total.
        // Split payment: 100 card + 100 cash => paid 200, change 40, net cash 60.
        var saleRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", token, new CreateSaleRequest(
                null, null, 0m, 0m, "split test", held!.Id,
                [new CreateSaleLineRequest(product.Id, stripUnit.Id, 15)],
                [
                    new CreateSalePaymentRequest(PaymentMethods.Card, 100m, "AUTH-123"),
                    new CreateSalePaymentRequest(PaymentMethods.Cash, 100m),
                ])),
            ct);
        Assert.Equal(HttpStatusCode.OK, saleRes.StatusCode);
        var sale = (await saleRes.Content.ReadFromJsonAsync<SaleInvoiceDetailDto>(ct))!;
        Assert.StartsWith("B01-S", sale.Number);
        Assert.Equal(2, sale.Lines.Count);
        Assert.Equal(nearBatch.BatchId, sale.Lines[0].BatchId);
        Assert.Equal(10, sale.Lines[0].QtyBase);
        Assert.Equal(10.00m, sale.Lines[0].UnitPrice);
        Assert.Equal(laterBatch.BatchId, sale.Lines[1].BatchId);
        Assert.Equal(5, sale.Lines[1].QtyBase);
        Assert.Equal(12.00m, sale.Lines[1].UnitPrice);
        Assert.Equal(160.00m, sale.Total);
        Assert.Equal(200.00m, sale.PaidTotal);
        Assert.Equal(40.00m, sale.ChangeDue);
        Assert.NotNull(sale.Receipt);

        // Held cart was consumed.
        var heldListAfter = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/sales/held-carts", token), ct))
            .Content.ReadFromJsonAsync<List<HeldCartDto>>(ct);
        Assert.DoesNotContain(heldListAfter!, h => h.Id == held.Id);

        // 8. Verify atomic inventory movements/balances and treasury cash movements.
        using (var scope = factory.Services.CreateScope())
        {
            var invDb = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var trDb = scope.ServiceProvider.GetRequiredService<TreasuryDbContext>();
            using (TenantScope.Begin(owner.User.TenantId))
            {
                var saleMovs = await invDb.StockMovements.AsNoTracking()
                    .Where(m => m.DocType == "sale" && m.DocId == sale.Id)
                    .ToListAsync(ct);
                Assert.Equal(2, saleMovs.Count);
                Assert.Equal(-15, saleMovs.Sum(m => m.QtyBase));

                var nearBal = await invDb.StockBalances.AsNoTracking().FirstAsync(b => b.BatchId == nearBatch.BatchId, ct);
                var laterBal = await invDb.StockBalances.AsNoTracking().FirstAsync(b => b.BatchId == laterBatch.BatchId, ct);
                Assert.Equal(0, nearBal.QtyBase);
                Assert.Equal(15, laterBal.QtyBase);

                var cashMovs = await trDb.CashMovements.AsNoTracking()
                    .Where(m => m.ShiftId == shift.Id)
                    .ToListAsync(ct);
                Assert.Equal(60.00m, cashMovs.Where(m => m.Method == PaymentMethods.Cash).Sum(m => m.Amount));
                Assert.Equal(100.00m, cashMovs.Where(m => m.Method == PaymentMethods.Card).Sum(m => m.Amount));
            }
        }

        // 9. Close shift: expectedCash = 500 + 60 = 560, counted 555 => difference -5.
        var closeRes = await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/treasury/shifts/{shift.Id}/close", token, new CloseShiftRequest(555m, "عجز بسيط")),
            ct);
        Assert.Equal(HttpStatusCode.OK, closeRes.StatusCode);
        var closed = (await closeRes.Content.ReadFromJsonAsync<ShiftSummaryDto>(ct))!;
        Assert.Equal(ShiftStatuses.Closed, closed.Status);
        Assert.Equal(560.00m, closed.ExpectedCash);
        Assert.Equal(555.00m, closed.CountedCash);
        Assert.Equal(-5.00m, closed.Difference);

        // 10. Cashier without sales.discount gets 403 Forbidden on discount.
        var role = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/roles", token,
                new CreateRoleRequest("POS-NoDiscount", null, [Permissions.SalesSell, Permissions.TreasuryShift])),
            ct)).Content.ReadFromJsonAsync<RoleDto>(ct);

        await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/users", token,
                new CreateUserRequest("cashier_nd", "كاشير", null, "Cash@1234", false, null, [role!.Id], [])),
            ct);

        var cashierLogin = await LoginAsAsync(MedixApiFactory.SeedTenant, "cashier_nd", "Cash@1234");
        await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/treasury/shifts/open", cashierLogin.AccessToken, new OpenShiftRequest(null, 0m, "POS-2", null)),
            ct);

        var discDenied = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", cashierLogin.AccessToken, new CreateSaleRequest(
                null, null, 5m, 0m, null, null,
                [new CreateSaleLineRequest(product.Id, stripUnit.Id, 1)],
                [new CreateSalePaymentRequest(PaymentMethods.Cash, 20m)])),
            ct);
        Assert.Equal(HttpStatusCode.Forbidden, discDenied.StatusCode);

        // 11. Cross-tenant isolation: Tenant B cannot see Tenant A's shift, invoice, or held cart.
        var (_, _) = await factory.CreateUserAsync("pos-tenant-b", "ownerb", "Pass@B123", isOwner: true);
        var loginB = await LoginAsAsync("pos-tenant-b", "ownerb", "Pass@B123");

        var shiftsB = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/treasury/shifts", loginB.AccessToken), ct))
            .Content.ReadFromJsonAsync<PagedResult<ShiftSummaryDto>>(ct);
        Assert.DoesNotContain(shiftsB!.Items, s => s.Id == shift.Id);

        var invoicesB = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/sales/invoices", loginB.AccessToken), ct))
            .Content.ReadFromJsonAsync<PagedResult<SalesInvoiceListItemDto>>(ct);
        Assert.DoesNotContain(invoicesB!.Items, i => i.Id == sale.Id);

        var getInvB = await _client.SendAsync(Authed(HttpMethod.Get, $"/api/sales/invoices/{sale.Id}", loginB.AccessToken), ct);
        Assert.Equal(HttpStatusCode.NotFound, getInvB.StatusCode);

        // 12. Razor UI smoke test (cookie auth, Arabic RTL, zero CDN / https://).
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
            "/Sales/Pos",
            "/Sales/Invoices",
            "/Treasury/Shifts",
            $"/Sales/Pos/Receipt/{sale.Id}",
        ];

        foreach (string path in paths)
        {
            var res = await browser.GetAsync(path, ct);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            string html = await res.Content.ReadAsStringAsync(ct);
            Assert.Contains("dir=\"rtl\"", html);
            Assert.DoesNotContain("cdn.", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);
        }
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
