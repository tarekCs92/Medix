using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Identity.Features;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Inventory.Infrastructure;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Features;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.IntegrationTests;

public partial class PurchasingTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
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
    public async Task Purchase_invoice_draft_post_merges_batches_updates_ledger_and_stays_immutable()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await LoginAsAsync(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);
        string token = owner.AccessToken;

        // Create supplier with 500 EGP opening balance.
        var supRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/suppliers", token,
                new CreateSupplierRequest("شركة ابن سينا", "01000000001", "القاهرة", "أحمد", null, 30, null, 500m)),
            ct);
        Assert.Equal(HttpStatusCode.OK, supRes.StatusCode);
        var supplier = (await supRes.Content.ReadFromJsonAsync<SupplierDto>(ct))!;
        Assert.Equal(500m, supplier.Balance);

        // Create product (pack=10, base=1).
        var prodRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", token, new CreateProductRequest(
                "PUR-01", "دواء شراء", "Purchase Drug", "TestActive", "Lab", null,
                ProductTypes.Drug, false, true, 0m, 0, 10, 10, true,
                [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)],
                [])),
            ct);
        Assert.Equal(HttpStatusCode.OK, prodRes.StatusCode);
        var product = (await prodRes.Content.ReadFromJsonAsync<ProductDetailDto>(ct))!;
        var packUnit = product.Units.First(u => u.Factor == 10);

        var expiry = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(18));

        // 1. Create Draft invoice: 10 packs + 2 bonus packs @ 120 = 1200 total, 120 base units => cost_base = 10.0000.
        var draftRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/invoices", token, new SavePurchaseInvoiceRequest(
                null, supplier.Id, "SUP-INV-1", DateOnly.FromDateTime(DateTime.UtcNow), null,
                PurchasePaymentType.Credit, 0m, 200m, "فاتورة أولى",
                [new PurchaseInvoiceLineInput(product.Id, packUnit.Id, 10, 2, 120m, 0m, 0m, 0m, "LOT-A", expiry, 150m)])),
            ct);
        Assert.Equal(HttpStatusCode.OK, draftRes.StatusCode);
        var draft = (await draftRes.Content.ReadFromJsonAsync<PurchaseInvoiceDetailDto>(ct))!;
        Assert.Equal(PurchaseInvoiceStatus.Draft, draft.Status);
        Assert.Equal(1200m, draft.Total);

        // 2. Post invoice => atomic batches + movements + balances + supplier_ledger.
        var postRes = await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/purchasing/invoices/{draft.Id}/post", token), ct);
        Assert.Equal(HttpStatusCode.OK, postRes.StatusCode);
        var posted = (await postRes.Content.ReadFromJsonAsync<PurchaseInvoiceDetailDto>(ct))!;
        Assert.Equal(PurchaseInvoiceStatus.Posted, posted.Status);
        Assert.StartsWith("B01-P", posted.Number);
        Assert.NotNull(posted.Lines[0].BatchId);

        // Verify posted invoice is immutable.
        Assert.Equal(HttpStatusCode.Conflict, (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/purchasing/invoices/{posted.Id}/post", token), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/purchasing/invoices/{posted.Id}/cancel", token), ct)).StatusCode);

        // Verify batch balance & diluted bonus cost.
        var batches = await (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/inventory/batches?productId={product.Id}", token), ct))
            .Content.ReadFromJsonAsync<List<BatchBalanceDto>>(ct);
        var batchA = Assert.Single(batches!);
        Assert.Equal(120, batchA.QtyBase);
        Assert.Equal(10.0000m, batchA.UnitCostBase);

        // 3. Receive same batch key (LOT-A, same expiry, same sell_price=150) at different cost (12 base cost) => merges & weighted average!
        var secondDraft = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/invoices", token, new SavePurchaseInvoiceRequest(
                null, supplier.Id, "SUP-INV-2", DateOnly.FromDateTime(DateTime.UtcNow), null,
                PurchasePaymentType.Credit, 0m, 0m, null,
                [
                    // Same key: 4 packs = 40 base @ 120/pack = 480 => 12.0000/base. Weighted avg = (120*10 + 40*12) / 160 = 10.5000.
                    new PurchaseInvoiceLineInput(product.Id, packUnit.Id, 4, 0, 120m, 0m, 0m, 0m, "LOT-A", expiry, 150m),
                    // Different sell_price (180) => separate batch!
                    new PurchaseInvoiceLineInput(product.Id, packUnit.Id, 2, 0, 130m, 0m, 0m, 0m, "LOT-A", expiry, 180m),
                ])),
            ct)).Content.ReadFromJsonAsync<PurchaseInvoiceDetailDto>(ct);

        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/purchasing/invoices/{secondDraft!.Id}/post", token), ct)).StatusCode);

        var batchesAfter = await (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/inventory/batches?productId={product.Id}", token), ct))
            .Content.ReadFromJsonAsync<List<BatchBalanceDto>>(ct);
        Assert.Equal(2, batchesAfter!.Count);
        var merged = batchesAfter.First(b => b.SellPrice == 150m);
        Assert.Equal(160, merged.QtyBase);
        Assert.Equal(10.5000m, merged.UnitCostBase);
        var separate = batchesAfter.First(b => b.SellPrice == 180m);
        Assert.Equal(20, separate.QtyBase);

        // 4. Verify supplier balance: 500 opening + 1200 inv1 - 200 paid1 + 740 inv2 = 2240.
        var supAfter = await (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/purchasing/suppliers/{supplier.Id}", token), ct))
            .Content.ReadFromJsonAsync<SupplierDto>(ct);
        Assert.Equal(2240m, supAfter!.Balance);

        // 5. Pay supplier 240 EGP => balance becomes 2000.
        var payRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/payments", token,
                new CreateSupplierPaymentRequest(null, supplier.Id, 240m, SupplierPaymentMethod.Cash, "REC-1", "دفعة")),
            ct);
        Assert.Equal(HttpStatusCode.OK, payRes.StatusCode);
        var payment = (await payRes.Content.ReadFromJsonAsync<SupplierPaymentDto>(ct))!;
        Assert.StartsWith("B01-SP", payment.Number);

        var statement = await (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/purchasing/suppliers/{supplier.Id}/statement", token), ct))
            .Content.ReadFromJsonAsync<SupplierStatementDto>(ct);
        Assert.Equal(2000m, statement!.Supplier.Balance);
        Assert.Equal(5, statement.Entries.Count); // opening, inv1, pay1, inv2, payment
    }

    [Fact]
    public async Task Cross_tenant_isolation_and_razor_ui_work()
    {
        var ct = TestContext.Current.CancellationToken;
        var (tenantA, _) = await factory.CreateUserAsync("pur-iso-a", "ownera", "Pass@A123", isOwner: true);
        var (tenantB, _) = await factory.CreateUserAsync("pur-iso-b", "ownerb", "Pass@B123", isOwner: true);
        await factory.CreateUserAsync("pur-iso-a", "ignored", "Pass@A123", isOwner: false);

        using (var scope = factory.Services.CreateScope())
        {
            var identity = scope.ServiceProvider.GetRequiredService<Medix.Modules.Identity.Infrastructure.IdentityDbContext>();
            using (TenantScope.Begin(tenantA))
            {
                if (!await identity.Branches.AnyAsync(ct))
                {
                    identity.Branches.Add(new Medix.Modules.Identity.Domain.Branch { Code = "B01", Name = "Main", IsMain = true });
                    await identity.SaveChangesAsync(ct);
                }
            }
        }

        var loginA = await LoginAsAsync("pur-iso-a", "ownera", "Pass@A123");
        var loginB = await LoginAsAsync("pur-iso-b", "ownerb", "Pass@B123");

        var supA = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/suppliers", loginA.AccessToken,
                new CreateSupplierRequest("موزع خاص أ", null, null, null, null, null, null)),
            ct)).Content.ReadFromJsonAsync<SupplierDto>(ct);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/purchasing/suppliers/{supA!.Id}", loginB.AccessToken), ct)).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var purDb = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>();
            var invDb = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

            Assert.Empty(await purDb.Suppliers.ToListAsync(ct));
            Assert.Empty(await invDb.Batches.ToListAsync(ct));
            Assert.Empty(await invDb.StockMovements.ToListAsync(ct));

            using (TenantScope.Begin(tenantB))
            {
                Assert.DoesNotContain(await purDb.Suppliers.Select(s => s.Id).ToListAsync(ct), id => id == supA.Id);
            }
        }

        // Razor UI smoke test.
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

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Purchasing/Suppliers", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Purchasing/Invoices", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Purchasing/Invoices/Create", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Purchasing/Payments", ct)).StatusCode);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
