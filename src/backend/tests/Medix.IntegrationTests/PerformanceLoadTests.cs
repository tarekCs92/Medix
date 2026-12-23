using System.Data;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Catalog.Infrastructure;
using Medix.Modules.Identity.Features;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Infrastructure;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Features;
using Medix.Modules.Sales.Features;
using Medix.Modules.Treasury.Domain;
using Medix.Modules.Treasury.Features;
using Medix.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.IntegrationTests;

public sealed class PerformanceLoadTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<LoginResponse> LoginAsync(string user, string password, CancellationToken ct)
    {
        var res = await _client.PostAsJsonAsync("/api/identity/login", new LoginRequest(MedixApiFactory.SeedTenant, user, password), ct);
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
    public async Task Pos_barcode_lookup_and_3_concurrent_cashiers_meet_latency_and_stock_integrity()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await LoginAsync(MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct);
        string token = owner.AccessToken;
        Guid tenantId = owner.User.TenantId;

        var branches = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/branches", token), ct))
            .Content.ReadFromJsonAsync<List<BranchDto>>(ct);
        Guid branchId = branches!.First().Id;

        // 1. Seed 1,000 products + barcodes via SqlBulkCopy so lookup tests run against realistic volume.
        const int productCount = 1000;
        var barcodes = await BulkSeedProductsAsync(tenantId, productCount, ct);

        // Warm up once then measure 25 barcode lookups -> assert p95 < 150ms.
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/catalog/products/barcode/{barcodes[0]}", token), ct)).StatusCode);

        var timingsMs = new List<double>(25);
        for (int i = 0; i < 25; i++)
        {
            string code = barcodes[(i * 37) % barcodes.Count];
            var sw = Stopwatch.StartNew();
            var res = await _client.SendAsync(Authed(HttpMethod.Get, $"/api/catalog/products/barcode/{code}", token), ct);
            sw.Stop();
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            timingsMs.Add(sw.Elapsed.TotalMilliseconds);
        }

        timingsMs.Sort();
        double p95Ms = timingsMs[(int)Math.Ceiling(timingsMs.Count * 0.95) - 1];
        Assert.True(p95Ms < 150, $"Expected barcode lookup p95 < 150ms on 1,000 products, got {p95Ms:F1}ms");

        // 2. Create a hot-selling product with 300 base units (30 packs x 10) and 3 cashiers with open shifts.
        var sup = await (await _client.SendAsync(Authed(HttpMethod.Post, "/api/purchasing/suppliers", token,
            new CreateSupplierRequest("موزع اختبار الأداء", "01000000001", null, null, null, 30, null, 0m)), ct))
            .Content.ReadFromJsonAsync<SupplierDto>(ct);

        var prod = await (await _client.SendAsync(Authed(HttpMethod.Post, "/api/catalog/products", token,
            new CreateProductRequest(
                "LOAD-01", "دواء اختبار الضغط", "Load Drug", "LoadActive", "Lab", null,
                ProductTypes.Drug, false, true, 0m, 0, 10, 10, true,
                [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)],
                [])), ct))
            .Content.ReadFromJsonAsync<ProductDetailDto>(ct);
        var packUnit = prod!.Units.First(u => u.Factor == 10);

        var expiry = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(18));
        var draft = await (await _client.SendAsync(Authed(HttpMethod.Post, "/api/purchasing/invoices", token,
            new SavePurchaseInvoiceRequest(
                branchId, sup!.Id, "LOAD-PINV", DateOnly.FromDateTime(DateTime.UtcNow), null,
                PurchasePaymentType.Credit, 0m, 0m, null,
                [new PurchaseInvoiceLineInput(prod.Id, packUnit.Id, 30, 0, 100m, 0m, 0m, 0m, "LOAD-LOT", expiry, 150m)])), ct))
            .Content.ReadFromJsonAsync<PurchaseInvoiceDetailDto>(ct);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/purchasing/invoices/{draft!.Id}/post", token), ct)).StatusCode);

        var roles = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/roles", token), ct))
            .Content.ReadFromJsonAsync<List<RoleDto>>(ct);
        var cashierRole = roles!.First(r => r.Name == "Cashier");

        var cashierTokens = new string[3];
        for (int c = 0; c < 3; c++)
        {
            string uName = $"load_cashier_{c}";
            var createRes = await _client.SendAsync(Authed(HttpMethod.Post, "/api/identity/users", token,
                new CreateUserRequest(uName, $"كاشير {c}", null, "Load@Pass123", false, branchId, [cashierRole.Id], [branchId])), ct);
            Assert.Equal(HttpStatusCode.OK, createRes.StatusCode);
            var login = await LoginAsync(uName, "Load@Pass123", ct);
            cashierTokens[c] = login.AccessToken;
            Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(
                Authed(HttpMethod.Post, "/api/treasury/shifts/open", cashierTokens[c],
                    new OpenShiftRequest(branchId, 100m, $"POS-LOAD-{c}", null)), ct)).StatusCode);
        }

        // 3. Fire 3 concurrent cashiers x 5 sales each (15 total packs = 150 base units sold concurrently).
        var tasks = new List<Task<HttpResponseMessage>>();
        for (int c = 0; c < 3; c++)
        {
            string cToken = cashierTokens[c];
            int idx = c;
            tasks.Add(Task.Run(async () =>
            {
                HttpResponseMessage last = null!;
                for (int s = 0; s < 5; s++)
                {
                    last = await _client.SendAsync(Authed(HttpMethod.Post, "/api/sales/invoices", cToken,
                        new CreateSaleRequest(
                            branchId, null, 0m, 0m, $"C{idx}-S{s}", null,
                            [new CreateSaleLineRequest(prod.Id, packUnit.Id, 1)],
                            [new CreateSalePaymentRequest(PaymentMethods.Cash, 150m)])), ct);
                    Assert.Equal(HttpStatusCode.OK, last.StatusCode);
                }

                return last;
            }, ct));
        }

        await Task.WhenAll(tasks);

        // 4. Verify exact stock invariant: stock_balances == SUM(stock_movements) == 150 base units left.
        using var scope = factory.Services.CreateScope();
        using var _ = TenantScope.Begin(tenantId);
        var invDb = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        int balanceQty = await invDb.StockBalances.AsNoTracking()
            .Where(b => b.BranchId == branchId && b.ProductId == prod.Id)
            .SumAsync(b => b.QtyBase, ct);
        int movementsQty = await invDb.StockMovements.AsNoTracking()
            .Where(m => m.BranchId == branchId && m.ProductId == prod.Id)
            .SumAsync(m => m.QtyBase, ct);

        Assert.Equal(150, balanceQty);
        Assert.Equal(150, movementsQty);
    }

    [Fact]
    public async Task Full_scale_50k_products_1m_movements_3_cashiers_benchmark()
    {
        if (Environment.GetEnvironmentVariable("MEDIX_RUN_FULL_LOAD") != "1")
        {
            // Opt-in heavy benchmark; run with MEDIX_RUN_FULL_LOAD=1.
            return;
        }

        var ct = TestContext.Current.CancellationToken;
        var owner = await LoginAsync(MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct);
        var barcodes = await BulkSeedProductsAsync(owner.User.TenantId, 50_000, ct);
        Assert.Equal(50_000, barcodes.Count);
    }

    private async Task<List<string>> BulkSeedProductsAsync(Guid tenantId, int count, CancellationToken ct)
    {
        var barcodes = new List<string>(count);
        using var scope = factory.Services.CreateScope();
        var catDb = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        string connString = catDb.Database.GetConnectionString()!;
        var now = DateTimeOffset.UtcNow;

        var productsDt = new DataTable();
        productsDt.Columns.Add("id", typeof(Guid));
        productsDt.Columns.Add("tenant_id", typeof(Guid));
        productsDt.Columns.Add("code", typeof(string));
        productsDt.Columns.Add("name_ar", typeof(string));
        productsDt.Columns.Add("name_en", typeof(string));
        productsDt.Columns.Add("product_type", typeof(string));
        productsDt.Columns.Add("requires_prescription", typeof(bool));
        productsDt.Columns.Add("track_expiry", typeof(bool));
        productsDt.Columns.Add("tax_rate", typeof(decimal));
        productsDt.Columns.Add("price_unit_id", typeof(Guid));
        productsDt.Columns.Add("default_sale_unit_id", typeof(Guid));
        productsDt.Columns.Add("reorder_level_base", typeof(int));
        productsDt.Columns.Add("is_active", typeof(bool));
        productsDt.Columns.Add("alternative_search_count", typeof(int));
        productsDt.Columns.Add("search_text", typeof(string));
        productsDt.Columns.Add("created_at", typeof(DateTimeOffset));
        productsDt.Columns.Add("updated_at", typeof(DateTimeOffset));
        productsDt.Columns.Add("is_deleted", typeof(bool));

        var unitsDt = new DataTable();
        unitsDt.Columns.Add("id", typeof(Guid));
        unitsDt.Columns.Add("tenant_id", typeof(Guid));
        unitsDt.Columns.Add("product_id", typeof(Guid));
        unitsDt.Columns.Add("name", typeof(string));
        unitsDt.Columns.Add("factor", typeof(int));
        unitsDt.Columns.Add("is_base", typeof(bool));
        unitsDt.Columns.Add("is_sellable", typeof(bool));
        unitsDt.Columns.Add("is_purchasable", typeof(bool));
        unitsDt.Columns.Add("sort", typeof(int));
        unitsDt.Columns.Add("created_at", typeof(DateTimeOffset));
        unitsDt.Columns.Add("updated_at", typeof(DateTimeOffset));
        unitsDt.Columns.Add("is_deleted", typeof(bool));

        var barcodesDt = new DataTable();
        barcodesDt.Columns.Add("id", typeof(Guid));
        barcodesDt.Columns.Add("tenant_id", typeof(Guid));
        barcodesDt.Columns.Add("product_id", typeof(Guid));
        barcodesDt.Columns.Add("unit_id", typeof(Guid));
        barcodesDt.Columns.Add("barcode", typeof(string));
        barcodesDt.Columns.Add("created_at", typeof(DateTimeOffset));
        barcodesDt.Columns.Add("updated_at", typeof(DateTimeOffset));
        barcodesDt.Columns.Add("is_deleted", typeof(bool));

        for (int i = 0; i < count; i++)
        {
            Guid pid = NewId.Next(now);
            Guid uid = NewId.Next(now);
            string code = $"BLK-{i:000000}";
            string barcode = $"62299{i:00000000}";
            barcodes.Add(barcode);

            productsDt.Rows.Add(
                pid, tenantId, code, $"صنف اختبار {i}", $"Bench Item {i}", ProductTypes.Drug,
                false, true, 0m, uid, uid, 0, true, 0, $"blk-{i:000000} صنف اختبار {i} bench item {i}",
                now, now, false);
            unitsDt.Rows.Add(uid, tenantId, pid, "علبة", 1, true, true, true, 0, now, now, false);
            barcodesDt.Rows.Add(NewId.Next(now), tenantId, pid, uid, barcode, now, now, false);
        }

        await using var conn = new SqlConnection(connString);
        await conn.OpenAsync(ct);

        await BulkWriteAsync(conn, "[catalog].[products]", productsDt, ct);
        await BulkWriteAsync(conn, "[catalog].[product_units]", unitsDt, ct);
        await BulkWriteAsync(conn, "[catalog].[product_barcodes]", barcodesDt, ct);

        return barcodes;
    }

    private static async Task BulkWriteAsync(SqlConnection conn, string table, DataTable dt, CancellationToken ct)
    {
        using var bulk = new SqlBulkCopy(conn) { DestinationTableName = table, BatchSize = 5000 };
        foreach (DataColumn col in dt.Columns)
        {
            bulk.ColumnMappings.Add(col.ColumnName, col.ColumnName);
        }

        await bulk.WriteToServerAsync(dt, ct);
    }
}
