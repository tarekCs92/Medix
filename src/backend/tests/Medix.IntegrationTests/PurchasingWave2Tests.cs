using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Medix.Modules.Catalog.Domain;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Identity.Features;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Features;
using Medix.Modules.Sales.Features;
using Medix.SharedKernel;

namespace Medix.IntegrationTests;

/// <summary>Purchase orders, supplier file import, shelves, price changes, labels, and the screens built on them.</summary>
public partial class PurchasingWave2Tests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();
    private readonly HttpClient _web = factory.CreateClient();
    private string _token = "";
    private string _formToken = "";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static DateOnly Today => CairoTime.Today(DateTimeOffset.UtcNow);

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
        return JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)!;
    }

    private async Task LoginAsync()
    {
        var login = await _client.PostAsJsonAsync(
            "/api/identity/login", new LoginRequest(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword), Ct);
        _token = (await ReadAsync<LoginResponse>(login)).AccessToken;
    }

    private async Task WebLoginAsync()
    {
        string page = await (await _web.GetAsync("/account/login", Ct)).Content.ReadAsStringAsync(Ct);
        var response = await _web.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["TenantCode"] = MedixApiFactory.SeedTenant,
            ["UserName"] = MedixApiFactory.SeedUser,
            ["Password"] = MedixApiFactory.SeedPassword,
            ["__RequestVerificationToken"] = TokenPattern().Match(page).Groups[1].Value,
        }), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _formToken = TokenPattern().Match(await PageAsync("/Purchasing/Orders/Create")).Groups[1].Value;
    }

    private async Task<string> PageAsync(string url)
    {
        var response = await _web.GetAsync(url, Ct);
        string html = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode}");
        Assert.DoesNotContain("name=\"Password\"", html);
        return html;
    }

    private Task<HttpResponseMessage> WebPostAsync(string url, object body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        req.Headers.Add("RequestVerificationToken", _formToken);
        return _web.SendAsync(req, Ct);
    }

    private async Task<(ProductDetailDto Product, Guid Strip, Guid Box)> ProductAsync(string code, string name, string? barcode = null)
    {
        var product = await ReadAsync<ProductDetailDto>(await SendAsync(HttpMethod.Post, "/api/catalog/products", new CreateProductRequest(
            code, name, $"Item {code}", null, null, null, ProductTypes.Drug, false, true, 0m, 0, 10, 10, true,
            [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)],
            barcode is null ? [] : [new ProductBarcodeInput(barcode, 10)])));
        return (product, product.Units.First(u => u.IsBase).Id, product.Units.First(u => !u.IsBase).Id);
    }

    private async Task<SupplierDto> SupplierAsync(string name) =>
        await ReadAsync<SupplierDto>(await SendAsync(HttpMethod.Post, "/api/purchasing/suppliers",
            new CreateSupplierRequest(name, "01012345678", null, null, null, 30, null, 0m)));

    private static SavePurchaseInvoiceRequest Invoice(
        Guid supplier, string? number, Guid product, Guid unit, decimal qty, decimal cost,
        Guid? order = null, decimal bonus = 0m, decimal discount = 0m, decimal sell = 100m, string lot = "L1", DateOnly? expiry = null, decimal paid = 0m) =>
        new(null, supplier, number, Today, null, PurchasePaymentType.Credit, 0m, paid, null,
            [new PurchaseInvoiceLineInput(product, unit, qty, bonus, cost, discount, 0m, 0m, lot, expiry ?? Today.AddYears(2), sell)], order);

    private async Task<PurchaseInvoiceDetailDto> BuyAsync(SavePurchaseInvoiceRequest request)
    {
        var draft = await ReadAsync<PurchaseInvoiceDetailDto>(await SendAsync(HttpMethod.Post, "/api/purchasing/invoices", request));
        return await ReadAsync<PurchaseInvoiceDetailDto>(await SendAsync(HttpMethod.Post, $"/api/purchasing/invoices/{draft.Id}/post"));
    }

    private async Task<IReadOnlyList<StockBatchItemDto>> StockAsync(string search) =>
        (await ReadAsync<PagedResult<StockBatchItemDto>>(await SendAsync(HttpMethod.Get, $"/api/inventory/stock?search={search}"))).Items;

    [Fact]
    public async Task Order_is_received_in_parts_and_then_locked()
    {
        await LoginAsync();
        var supplier = await SupplierAsync("موزع الأوامر");
        var (product, _, box) = await ProductAsync("PO-1", "صنف أمر الشراء");

        var order = await ReadAsync<PurchaseOrderDetailDto>(await SendAsync(HttpMethod.Post, "/api/purchasing/orders",
            new SavePurchaseOrderRequest(null, supplier.Id, null, null, [new PurchaseOrderLineInput(product.Id, box, 10, 80m)])));
        Assert.Contains("PO", order.Number);
        Assert.Equal(800m, order.EstimatedTotal);
        order = await ReadAsync<PurchaseOrderDetailDto>(await SendAsync(HttpMethod.Put, $"/api/purchasing/orders/{order.Id}",
            new SavePurchaseOrderRequest(null, supplier.Id, null, "معدل", [new PurchaseOrderLineInput(product.Id, box, 5, 80m)])));
        Assert.Equal(5m, Assert.Single(order.Lines).Qty);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Post, $"/api/purchasing/orders/{order.Id}/status/sent")).StatusCode);

        // Another supplier's invoice cannot receive it.
        var stranger = await SupplierAsync("موزع تاني للأوامر");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await SendAsync(HttpMethod.Post, "/api/purchasing/invoices", Invoice(stranger.Id, null, product.Id, box, 1, 80m, order.Id))).StatusCode);

        // Bonus units are not what was ordered.
        await BuyAsync(Invoice(supplier.Id, "PO-INV-1", product.Id, box, 2, 80m, order.Id, bonus: 1));
        order = await ReadAsync<PurchaseOrderDetailDto>(await SendAsync(HttpMethod.Get, $"/api/purchasing/orders/{order.Id}"));
        Assert.Equal(PurchaseOrderStatus.Partial, order.Status);
        Assert.Equal((2m, 3m), (order.Lines[0].ReceivedQty, order.Lines[0].RemainingQty));
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(HttpMethod.Put, $"/api/purchasing/orders/{order.Id}",
            new SavePurchaseOrderRequest(null, supplier.Id, null, null, [new PurchaseOrderLineInput(product.Id, box, 1)]))).StatusCode);

        await BuyAsync(Invoice(supplier.Id, "PO-INV-2", product.Id, box, 3, 80m, order.Id));
        order = await ReadAsync<PurchaseOrderDetailDto>(await SendAsync(HttpMethod.Get, $"/api/purchasing/orders/{order.Id}"));
        Assert.Equal(PurchaseOrderStatus.Received, order.Status);
        Assert.Equal(2, order.Invoices.Count);
        Assert.Equal(HttpStatusCode.Conflict,
            (await SendAsync(HttpMethod.Post, "/api/purchasing/invoices", Invoice(supplier.Id, null, product.Id, box, 1, 80m, order.Id))).StatusCode);
    }

    [Fact]
    public async Task Invoice_mistakes_are_refused_and_cash_without_a_shift_is_flagged()
    {
        await LoginAsync();
        var supplier = await SupplierAsync("موزع الأخطاء");
        var (product, _, box) = await ProductAsync("ERR-1", "صنف الأخطاء");

        var posted = await BuyAsync(Invoice(supplier.Id, "SAME-1", product.Id, box, 1, 50m, paid: 10m));
        Assert.True(posted.CashOutsideShift);

        var again = await SendAsync(HttpMethod.Post, "/api/purchasing/invoices", Invoice(supplier.Id, " SAME-1 ", product.Id, box, 1, 50m));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains("purchasing.duplicate_supplier_invoice", await again.Content.ReadAsStringAsync(Ct));

        var expired = await SendAsync(HttpMethod.Post, "/api/purchasing/invoices", Invoice(supplier.Id, null, product.Id, box, 1, 50m, expiry: Today.AddDays(-1)));
        Assert.Contains("purchasing.expired_on_receipt", await expired.Content.ReadAsStringAsync(Ct));

        var free = await ReadAsync<PurchaseInvoiceDetailDto>(await SendAsync(HttpMethod.Post, "/api/purchasing/invoices", Invoice(supplier.Id, null, product.Id, box, 1, 50m, sell: 0m)));
        var refused = await SendAsync(HttpMethod.Post, $"/api/purchasing/invoices/{free.Id}/post");
        Assert.Contains("purchasing.sell_price_required", await refused.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Supplier_prices_compare_the_real_cost_after_discount_and_bonus()
    {
        await LoginAsync();
        var (product, strip, box) = await ProductAsync("CMP-1", "صنف المقارنة");
        var dear = await SupplierAsync("موزع غالي");
        var cheap = await SupplierAsync("موزع رخيص");
        await BuyAsync(Invoice(dear.Id, null, product.Id, box, 10, 100m, discount: 20m));
        await BuyAsync(Invoice(cheap.Id, null, product.Id, box, 10, 100m, discount: 20m, bonus: 2m));

        // Bought by the strip, compared by the box.
        await BuyAsync(Invoice(dear.Id, null, product.Id, strip, 10, 9m));

        var prices = await ReadAsync<List<SupplierPriceDto>>(await SendAsync(HttpMethod.Get, $"/api/purchasing/products/{product.Id}/supplier-prices"));
        Assert.Equal([cheap.Id, dear.Id], prices.Select(p => p.SupplierId));
        Assert.Equal(66.67m, prices[0].NetCost);
        Assert.Equal((90m, 90m), (prices[1].NetCost, prices[1].UnitCost));
    }

    [Fact]
    public async Task Supplier_file_becomes_a_draft_and_the_next_file_is_matched_by_itself()
    {
        await LoginAsync();
        await WebLoginAsync();
        var supplier = await SupplierAsync("موزع الملفات");
        var (byBarcode, _, box) = await ProductAsync("IMP-1", "أوجمنتين استيراد", "6221234567891");
        var (byHand, _, box2) = await ProductAsync("IMP-2", "فولتارين استيراد");
        string csv = $"فاتورة مبيعات,,,,,,\nكود,اسم الصنف,الباركود,الكمية,سعر الجمهور,خصم,الصلاحية\n"
            + $"900,AUGM,6221234567891,3,200,20,{Today.Year + 2}-05\n901,صنف اسمه غريب عند الموزع,,2,50,10,{Today.Year + 2}-06\n,الاجمالي,,,,,\n";

        var file = await ReadFileAsync(supplier.Id, csv);
        Assert.False(file.FromSavedMapping);
        Assert.Equal(1, file.HeaderRow);
        var matched = await ReadAsync<MatchedSupplierFileDto>(await WebPostAsync("/Purchasing/Import/Match",
            new MatchSupplierFileRequest(supplier.Id, file.Rows, file.HeaderRow, file.Mapping)));
        Assert.Equal(2, matched.Lines.Count);
        Assert.Equal((ImportMatchKinds.Barcode, byBarcode.Id, box), (matched.Lines[0].MatchKind, matched.Lines[0].Product!.Id, matched.Lines[0].UnitId!.Value));
        Assert.Equal(ImportMatchKinds.None, matched.Lines[1].MatchKind);

        ImportInvoiceLineInput Input(ImportedLineDto l, Guid product, Guid unit) => new(l.SourceCode, l.SourceName,
            new PurchaseInvoiceLineInput(product, unit, l.Qty, l.BonusQty, l.UnitCost, l.DiscountPct, 0m, l.TaxRate, l.BatchNo, l.ExpiryDate, l.SellPrice));
        var created = await WebPostAsync("/Purchasing/Import/Create", new CreateImportedInvoiceRequest(
            supplier.Id, "FILE-1", Today, null, file.Rows[file.HeaderRow], file.Mapping,
            [Input(matched.Lines[0], byBarcode.Id, box), Input(matched.Lines[1], byHand.Id, box2)]));
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync(Ct));

        var list = await ReadAsync<PagedResult<PurchaseInvoiceListItemDto>>(await SendAsync(HttpMethod.Get, $"/api/purchasing/invoices?supplierId={supplier.Id}"));
        var invoice = Assert.Single(list.Items);
        Assert.Equal(PurchaseInvoiceStatus.Draft, invoice.Status);
        Assert.Equal(570m, invoice.Total);
        Assert.Empty(await StockAsync("IMP-1"));

        // Same supplier next week: columns and the hand-picked product are remembered.
        var next = await ReadFileAsync(supplier.Id, csv);
        Assert.True(next.FromSavedMapping);
        var second = await ReadAsync<MatchedSupplierFileDto>(await WebPostAsync("/Purchasing/Import/Match",
            new MatchSupplierFileRequest(supplier.Id, next.Rows, next.HeaderRow, next.Mapping)));
        Assert.Equal((ImportMatchKinds.Learned, byHand.Id), (second.Lines[1].MatchKind, second.Lines[1].Product!.Id));
    }

    private async Task<SupplierFileDto> ReadFileAsync(Guid supplierId, string csv)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(supplierId.ToString()), "supplierId" },
            { new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "file", "invoice.csv" },
        };
        var req = new HttpRequestMessage(HttpMethod.Post, "/Purchasing/Import/Read") { Content = form };
        req.Headers.Add("RequestVerificationToken", _formToken);
        return await ReadAsync<SupplierFileDto>(await _web.SendAsync(req, Ct));
    }

    [Fact]
    public async Task Shelf_is_set_searched_and_counted()
    {
        await LoginAsync();
        var supplier = await SupplierAsync("موزع الأرفف");
        var (here, _, box) = await ProductAsync("SHF-1", "صنف على الرف");
        var (elsewhere, _, box2) = await ProductAsync("SHF-2", "صنف مش على الرف");
        await BuyAsync(Invoice(supplier.Id, null, here.Id, box, 1, 50m));
        await BuyAsync(Invoice(supplier.Id, null, elsewhere.Id, box2, 1, 50m));

        Assert.Equal("A 3", await ReadAsync<string>(await SendAsync(HttpMethod.Post, "/api/inventory/shelves", new SetShelfRequest([here.Id], "  a  3 "))));
        Assert.Contains(await ReadAsync<List<ShelfDto>>(await SendAsync(HttpMethod.Get, "/api/inventory/shelves")), s => s is { Shelf: "A 3", Products: 1 });
        Assert.Equal("A 3", Assert.Single(await StockAsync("SHF-1")).Shelf);
        var pos = await ReadAsync<List<PosProductItemDto>>(await SendAsync(HttpMethod.Get, "/api/sales/pos/search?q=SHF-1"));
        Assert.Equal("A 3", Assert.Single(pos).Shelf);

        var count = await ReadAsync<StockCountDetailDto>(await SendAsync(HttpMethod.Post, "/api/inventory/counts",
            new StartStockCountRequest(null, StockCountScope.Shelf, null, null, null, "a 3")));
        Assert.Equal(("A 3", here.Id), (count.Shelf, Assert.Single(count.Lines).ProductId));

        await SendAsync(HttpMethod.Post, "/api/inventory/shelves", new SetShelfRequest([here.Id], ""));
        Assert.Null(Assert.Single(await StockAsync("SHF-1")).Shelf);
        Assert.Equal("B1", await ReadAsync<string>(await SendAsync(HttpMethod.Post, "/api/inventory/shelves", new SetShelfRequest([here.Id], "b1"))));
    }

    [Fact]
    public async Task Price_change_keeps_old_and_new_and_refuses_a_stale_screen()
    {
        await LoginAsync();
        var supplier = await SupplierAsync("موزع الأسعار");
        var (product, _, box) = await ProductAsync("PRC-1", "صنف الأسعار");
        await BuyAsync(Invoice(supplier.Id, null, product.Id, box, 1, 50m, sell: 100m));
        await BuyAsync(Invoice(supplier.Id, null, product.Id, box, 1, 50m, sell: 110m));
        var batches = await StockAsync("PRC-1");
        Assert.Equal(2, batches.Count);

        // Both lots of the same batch number end at one price.
        var request = new ChangePricesRequest("قرار تسعير", batches.Select(b => new PriceChangeLineInput(b.BatchId, b.SellPrice, 120m)).ToList());
        string number = await ReadAsync<string>(await SendAsync(HttpMethod.Post, "/api/inventory/price-changes", request));
        Assert.All(await StockAsync("PRC-1"), b => Assert.Equal(120m, b.SellPrice));

        var stale = await SendAsync(HttpMethod.Post, "/api/inventory/price-changes", request with { Lines = [request.Lines[0] with { NewPrice = 130m }] });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var history = await ReadAsync<PagedResult<PriceChangeListItemDto>>(await SendAsync(HttpMethod.Get, "/api/inventory/price-changes"));
        var change = history.Items.Single(c => c.Number == number);
        var detail = await ReadAsync<PriceChangeDetailDto>(await SendAsync(HttpMethod.Get, $"/api/inventory/price-changes/{change.Id}"));
        Assert.Equal([100m, 110m], detail.Lines.Select(l => l.OldPrice).Order());

        // Receiving the same lot at the new price still works although two lots now match.
        await BuyAsync(Invoice(supplier.Id, null, product.Id, box, 1, 50m, sell: 120m));
        Assert.Equal(30, (await StockAsync("PRC-1")).Sum(b => b.QtyBase));
    }

    [Fact]
    public async Task Screens_open_and_the_shared_forms_load_their_scripts()
    {
        await LoginAsync();
        await WebLoginAsync();
        var supplier = await SupplierAsync("موزع الشاشات");
        var (product, _, box) = await ProductAsync("WEB-1", "صنف <الشاشات>");
        await BuyAsync(Invoice(supplier.Id, null, product.Id, box, 2, 50m, expiry: Today.AddDays(20)));

        var fromShortages = await WebPostAsync("/Purchasing/Orders/FromShortages",
            new { supplierId = supplier.Id, lines = new[] { new { productId = product.Id, unitId = box, qty = 4 } } });
        var order = (await ReadAsync<JsonElement>(fromShortages)).GetProperty("id").GetGuid();
        var saved = await ReadAsync<PurchaseOrderDetailDto>(await SendAsync(HttpMethod.Get, $"/api/purchasing/orders/{order}"));
        Assert.Equal(200m, saved.EstimatedTotal);

        // Scripts in a partial's section are dropped by MVC, which left these forms without buttons that work.
        Assert.Contains("purchase-invoice.js", await PageAsync("/Purchasing/Invoices/Create"));
        Assert.Contains("add-unit').on", await PageAsync("/Catalog/Products/Create"));
        Assert.Contains("add-unit').on", await PageAsync($"/Catalog/Products/Edit/{product.Id}"));
        foreach (string url in new[] { "/Purchasing/Suppliers/Create", "/Catalog/Categories/Create", "/Identity/Branches/Create", "/Identity/Roles/Create" })
        {
            Assert.Contains("jquery.validate", await PageAsync(url));
        }

        string receive = await PageAsync($"/Purchasing/Invoices/Create?orderId={order}");
        Assert.Contains(saved.Number, receive);
        Assert.Contains(product.Id.ToString(), receive);
        foreach (string url in new[]
        {
            "/Purchasing/Orders", $"/Purchasing/Orders/Details/{order}", $"/Purchasing/Orders/Edit/{order}", "/Purchasing/Import", "/Purchasing/Returns/Create",
            "/Inventory/Prices", "/Inventory/Prices/History", "/Inventory/Labels", "/Inventory/Stock", "/Inventory/Stock/Shortages", "/Inventory/Stock/ExpiryAlerts", "/Inventory/Counts/Create",
        })
        {
            await PageAsync(url);
        }

        // Near-expiry return: the whole batch, and who sold it to us.
        var batch = Assert.Single(await StockAsync("WEB-1"));
        var lines = await ReadAsync<JsonElement>(await WebPostAsync("/Purchasing/Returns/FromBatches", new[] { batch.BatchId }));
        Assert.Equal(supplier.Id, lines[0].GetProperty("supplierId").GetGuid());
        Assert.Equal(20, lines[0].GetProperty("qtyBase").GetInt32());

        var labels = await _web.PostAsync("/Inventory/Labels/Print", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Items[0].ProductId"] = product.Id.ToString(),
            ["Items[0].Copies"] = "3",
            ["WidthMm"] = "38",
            ["HeightMm"] = "25",
            ["__RequestVerificationToken"] = _formToken,
        }), Ct);
        string html = await labels.Content.ReadAsStringAsync(Ct);
        Assert.Equal(3, html.Split("class=\"bars\"").Length - 1);
        Assert.DoesNotContain("<الشاشات>", html);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();
}
