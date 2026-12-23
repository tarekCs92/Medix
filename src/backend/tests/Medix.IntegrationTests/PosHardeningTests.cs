using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Medix.Modules.Catalog.Domain;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Customers.Features;
using Medix.Modules.Identity.Features;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Features;
using Medix.Modules.Treasury.Domain;
using Medix.Modules.Treasury.Features;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Medix.IntegrationTests;

/// <summary>Money, stock and double-submit rules of the POS, plus the screens built on them.</summary>
public partial class PosHardeningTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();
    private static readonly SemaphoreSlim ShiftGate = new(1, 1);
    private string _token = "";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        return _client.SendAsync(req, Ct);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        string text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task LoginWithShiftAsync()
    {
        var login = await _client.PostAsJsonAsync(
            "/api/identity/login",
            new LoginRequest(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword), Ct);
        _token = (await ReadAsync<LoginResponse>(login)).AccessToken;

        await ShiftGate.WaitAsync(Ct);
        try
        {
            // Already open from another test of this class is fine.
            var open = await SendAsync(HttpMethod.Post, "/api/treasury/shifts/open", new OpenShiftRequest(null, 500m, "POS-H", null));
            Assert.True(open.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict);
        }
        finally
        {
            ShiftGate.Release();
        }
    }

    /// <summary>A product sold by the box (10 strips) with the given batches (strips, price per box, days to expiry).</summary>
    private async Task<(ProductDetailDto Product, Guid Strip, Guid Box)> SeedProductAsync(
        string code, params (int Strips, decimal BoxPrice, int Days)[] batches)
    {
        var product = await ReadAsync<ProductDetailDto>(await SendAsync(HttpMethod.Post, "/api/catalog/products", new CreateProductRequest(
            code, $"صنف {code}", $"Item {code}", null, null, null, ProductTypes.Drug, false, true, 0m, 0, 10, 10, true,
            [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)], [])));

        var csv = new StringBuilder("product_code,batch_no,expiry_date,qty_base,sell_price,unit_cost_base\n");
        for (int i = 0; i < batches.Length; i++)
        {
            string expiry = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(batches[i].Days).ToString("yyyy-MM-dd");
            csv.Append($"{code},{code}-{i + 1},{expiry},{batches[i].Strips},{batches[i].BoxPrice},5\n");
        }

        if (batches.Length > 0)
        {
            using var form = new MultipartFormDataContent
            {
                { new ByteArrayContent(Encoding.UTF8.GetBytes(csv.ToString())), "file", "opening.csv" },
            };
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/opening-stock/import") { Content = form };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            var imported = await ReadAsync<ImportResultDto>(await _client.SendAsync(req, Ct));
            Assert.Equal(batches.Length, imported.Created);
        }

        return (product, product.Units.First(u => u.IsBase).Id, product.Units.First(u => !u.IsBase).Id);
    }

    private static CreateSaleRequest Sale(
        Guid productId, Guid unitId, decimal qty, decimal paid,
        decimal discountPercent = 0m, string method = PaymentMethods.Cash, Guid? customerId = null,
        Guid? requestId = null, decimal? expectedTotal = null) =>
        new(null, customerId, discountPercent, 0m, null, null,
            [new CreateSaleLineRequest(productId, unitId, qty)],
            [new CreateSalePaymentRequest(method, paid)], requestId, expectedTotal);

    private async Task<int> StockAsync(string code) =>
        (await ReadAsync<PagedResult<StockBatchItemDto>>(await SendAsync(HttpMethod.Get, $"/api/inventory/stock?search={code}")))
            .Items.Sum(b => b.QtyBase);

    [Fact]
    public async Task Concurrent_sales_never_sell_more_than_the_stock()
    {
        await LoginWithShiftAsync();
        var (product, strip, _) = await SeedProductAsync("RACE-1", (5, 100m, 200));

        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ =>
            SendAsync(HttpMethod.Post, "/api/sales/invoices", Sale(product.Id, strip, 1, 10m))));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(0, await StockAsync("RACE-1"));
    }

    [Fact]
    public async Task Sending_the_same_sale_and_return_twice_records_them_once()
    {
        await LoginWithShiftAsync();
        var (product, strip, _) = await SeedProductAsync("TWICE-1", (20, 100m, 200));

        var sale = Sale(product.Id, strip, 4, 40m, requestId: Guid.NewGuid(), expectedTotal: 40m);
        var both = await Task.WhenAll(
            SendAsync(HttpMethod.Post, "/api/sales/invoices", sale),
            SendAsync(HttpMethod.Post, "/api/sales/invoices", sale));
        var first = await ReadAsync<SaleInvoiceDetailDto>(both[0]);
        var second = await ReadAsync<SaleInvoiceDetailDto>(both[1]);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(16, await StockAsync("TWICE-1"));

        var ret = new CreateSalesReturnRequest(null, first.Id, null, SalesRefundMethods.Cash, null,
            [new CreateSalesReturnLineRequest(first.Lines[0].Id, null, null, 1m, null)], Guid.NewGuid());
        var r1 = await ReadAsync<SalesReturnDetailDto>(await SendAsync(HttpMethod.Post, "/api/sales/returns", ret));
        var r2 = await ReadAsync<SalesReturnDetailDto>(await SendAsync(HttpMethod.Post, "/api/sales/returns", ret));
        Assert.Equal(r1.Id, r2.Id);
        Assert.Equal(17, await StockAsync("TWICE-1"));
    }

    [Fact]
    public async Task Sale_is_refused_when_the_price_changed_after_the_cashier_saw_it()
    {
        await LoginWithShiftAsync();
        var (product, strip, _) = await SeedProductAsync("PRICE-1", (10, 100m, 200));

        var res = await SendAsync(HttpMethod.Post, "/api/sales/invoices", Sale(product.Id, strip, 1, 9m, expectedTotal: 9m));

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Contains("sales.total_changed", await res.Content.ReadAsStringAsync(Ct));
        Assert.Equal(10, await StockAsync("PRICE-1"));
    }

    [Fact]
    public async Task Refunds_after_an_invoice_discount_add_up_to_exactly_what_was_paid()
    {
        await LoginWithShiftAsync();

        // One box spans two batches with different prices: 5 strips @ 10 + 5 strips @ 12 = 110, less 10% = 99.
        var (product, strip, box) = await SeedProductAsync("REFUND-1", (5, 100m, 60), (5, 120m, 300));
        var sale = await ReadAsync<SaleInvoiceDetailDto>(await SendAsync(HttpMethod.Post, "/api/sales/invoices", Sale(product.Id, box, 1, 99m, 10m)));
        Assert.Equal(99m, sale.Total);
        Assert.Equal(2, sale.Lines.Count);

        var state = await ReadAsync<ReturnableInvoiceDto>(await SendAsync(HttpMethod.Get, $"/api/sales/invoices/{sale.Id}/returnable"));
        Assert.Equal(99m, state.Lines.Sum(l => l.PaidAmount));

        // One strip first (by base quantity), then everything that is left.
        decimal refunded = 0m;
        var firstLine = state.Lines[0];
        refunded += (await ReadAsync<SalesReturnDetailDto>(await SendAsync(HttpMethod.Post, "/api/sales/returns", new CreateSalesReturnRequest(
            null, sale.Id, null, SalesRefundMethods.Cash, null,
            [new CreateSalesReturnLineRequest(firstLine.OriginalLineId, null, strip, 1m, null, QtyBase: 1)])))).Total;
        refunded += (await ReadAsync<SalesReturnDetailDto>(await SendAsync(HttpMethod.Post, "/api/sales/returns", new CreateSalesReturnRequest(
            null, sale.Id, null, SalesRefundMethods.Cash, null,
            [
                new CreateSalesReturnLineRequest(firstLine.OriginalLineId, null, strip, 4m, null, QtyBase: 4),
                new CreateSalesReturnLineRequest(state.Lines[1].OriginalLineId, null, strip, 5m, null, QtyBase: 5),
            ])))).Total;

        Assert.Equal(99m, refunded);
        Assert.Equal(10, await StockAsync("REFUND-1"));
    }

    [Fact]
    public async Task Invoice_search_finds_by_serial_customer_and_item()
    {
        await LoginWithShiftAsync();
        var (product, strip, _) = await SeedProductAsync("FIND-1", (10, 100m, 200));
        var customer = await ReadAsync<CustomerDto>(await SendAsync(HttpMethod.Post, "/api/customers", new CreateCustomerRequest(
            "FIND-C", "منى البحث", "01555123987", null, null, true, 500m, 0m, null)));
        var sale = await ReadAsync<SaleInvoiceDetailDto>(await SendAsync(HttpMethod.Post, "/api/sales/invoices",
            Sale(product.Id, strip, 1, 10m, method: PaymentMethods.Credit, customerId: customer.Id)));

        string serial = sale.Number[(sale.Number.LastIndexOf('-') + 1)..].TrimStart('0');
        foreach (string term in new[] { sale.Number, serial, "01555123987", "منى البحث", "صنف FIND-1" })
        {
            var page = await ReadAsync<PagedResult<SalesInvoiceListItemDto>>(
                await SendAsync(HttpMethod.Get, $"/api/sales/invoices?search={Uri.EscapeDataString(term)}"));
            var found = Assert.Single(page.Items);
            Assert.Equal(sale.Id, found.Id);
            Assert.Equal("منى البحث", found.CustomerName);
        }
    }

    [Fact]
    public async Task Held_cart_keeps_a_long_cart_and_is_replaced_not_copied()
    {
        await LoginWithShiftAsync();
        string payload = "{\"lines\":\"" + new string('x', 6000) + "\"}";
        var held = await ReadAsync<HeldCartDto>(await SendAsync(HttpMethod.Post, "/api/sales/held-carts", new SaveHeldCartRequest(null, "أول", payload)));
        var again = await ReadAsync<HeldCartDto>(await SendAsync(HttpMethod.Post, "/api/sales/held-carts",
            new SaveHeldCartRequest(null, "تاني", payload) { ReplacesId = held.Id }));

        var list = await ReadAsync<List<HeldCartDto>>(await SendAsync(HttpMethod.Get, "/api/sales/held-carts"));
        Assert.Contains(list, c => c.Id == again.Id && c.Payload == payload);
        Assert.DoesNotContain(list, c => c.Id == held.Id);
    }

    [Fact]
    public async Task Pos_screens_validate_input_and_shortage_notebook_works()
    {
        await LoginWithShiftAsync();
        await SeedProductAsync("SHORT-1");
        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        string login = await browser.GetStringAsync("/account/login", Ct);
        await browser.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = TokenInput().Match(login).Groups[1].Value,
            ["TenantCode"] = MedixApiFactory.SeedTenant,
            ["UserName"] = MedixApiFactory.SeedUser,
            ["Password"] = MedixApiFactory.SeedPassword,
        }), Ct);

        // Every new screen renders.
        foreach (string url in new[] { "/Sales/Pos", "/Sales/Returns", "/Sales/Returns/Create", "/Sales/Invoices", "/Inventory/Stock/Shortages" })
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(url, Ct)).StatusCode);
        }

        // The order sheet downloads even with nothing to order.
        var sheet = await browser.GetAsync("/Inventory/Stock/ShortagesExcel", Ct);
        Assert.Equal(HttpStatusCode.OK, sheet.StatusCode);
        Assert.True((await sheet.Content.ReadAsByteArrayAsync(Ct)).Length > 500);

        // A bad quantity is a clear 400 on the screen too, not only on /api.
        string shortages = await browser.GetStringAsync("/Inventory/Stock/Shortages", Ct);
        string csrf = TokenInput().Match(shortages).Groups[1].Value;
        var bad = new HttpRequestMessage(HttpMethod.Post, "/Sales/Pos/Checkout")
        {
            Content = JsonContent.Create(Sale(Guid.NewGuid(), Guid.NewGuid(), -1, 10m)),
        };
        bad.Headers.Add("RequestVerificationToken", csrf);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(bad, Ct)).StatusCode);

        // Asking twice for the same item is one line with a count.
        for (int i = 0; i < 2; i++)
        {
            var add = await browser.PostAsync("/Inventory/Stock/AddShortageNote", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = csrf,
                ["itemName"] = "دواء مستورد ناقص",
            }), Ct);
            Assert.Equal(HttpStatusCode.Redirect, add.StatusCode);
        }

        string page = await browser.GetStringAsync("/Inventory/Stock/Shortages", Ct);
        Assert.Single(Regex.Matches(page, "دواء مستورد ناقص"));
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
