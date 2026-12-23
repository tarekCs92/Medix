using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Catalog.Infrastructure;
using Medix.Modules.Customers.Features;
using Medix.Modules.Customers.Infrastructure;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Features;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Inventory.Infrastructure;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Features;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Features;
using Medix.Modules.Sales.Infrastructure;
using Medix.Modules.Sync.Domain;
using Medix.Modules.Sync.Features;
using Medix.Modules.Sync.Infrastructure;
using Medix.Modules.Treasury.Domain;
using Medix.Modules.Treasury.Features;
using Medix.Modules.Treasury.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.IntegrationTests;

public sealed class SyncEndToEndTests
{
    private sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
        public void Set(DateTimeOffset value) => _now = value;
    }

    private sealed class SwitchableHandler(Func<HttpMessageHandler> innerFactory) : HttpMessageHandler
    {
        public bool Offline { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Offline)
            {
                throw new HttpRequestException("Simulated network outage");
            }

            return new HttpMessageInvoker(innerFactory(), disposeHandler: true).SendAsync(request, cancellationToken);
        }
    }

    private sealed class DelegatingHandlerAdapter(HttpMessageHandler inner) : DelegatingHandler(inner);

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

    private static async Task<LoginResponse> LoginAsync(HttpClient client, string? tenant, string user, string password, CancellationToken ct)
    {
        var res = await client.PostAsJsonAsync("/api/identity/login", new LoginRequest(tenant, user, password), ct);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<LoginResponse>(ct))!;
    }

    private static async Task<NodeActivationCreatedDto> CreateActivationAsync(HttpClient cloudClient, string cloudToken, string name, CancellationToken ct)
    {
        var branches = await (await cloudClient.SendAsync(Authed(HttpMethod.Get, "/api/identity/branches", cloudToken), ct))
            .Content.ReadFromJsonAsync<List<BranchDto>>(ct);
        var branch = branches!.First();

        var res = await cloudClient.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/nodes", cloudToken, new CreateNodeActivationRequest(branch.Id, name)), ct);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<NodeActivationCreatedDto>(ct))!;
    }

    [Fact]
    public async Task S8_activation_bootstrap_offline_login_full_day_sync_idempotency_lww_recovery_and_licence()
    {
        var ct = TestContext.Current.CancellationToken;
        var baseTime = DateTimeOffset.UtcNow.AddMinutes(-2);
        var cloudClock = new MutableClock(baseTime);
        var edgeClock = new MutableClock(baseTime.AddMinutes(30)); // Edge clock intentionally 30 min ahead!

        await using var cloud = MedixApiFactory.CreateCloudWithClock(cloudClock);
        var cloudClient = cloud.CreateClient();
        var cloudOwner = await LoginAsync(cloudClient, MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct);
        string cloudToken = cloudOwner.AccessToken;
        Guid tenantId = cloudOwner.User.TenantId;

        // Cloud seeds a product, supplier, customer, and category before branch activation.
        var catRes = await cloudClient.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/categories", cloudToken, new CreateCategoryRequest("مسكنات", "Analgesics", null, 1)), ct);
        Assert.Equal(HttpStatusCode.OK, catRes.StatusCode);
        var category = (await catRes.Content.ReadFromJsonAsync<CategoryDto>(ct))!;

        var prodRes = await cloudClient.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", cloudToken, new CreateProductRequest(
                "SYNC-01", "دواء مزامنة", "Sync Drug", "Paracetamol", "Lab", category.Id,
                ProductTypes.Drug, false, true, 0m, 0, 10, 10, true,
                [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)],
                [], IsReturnable: false)), ct);
        Assert.Equal(HttpStatusCode.OK, prodRes.StatusCode);
        var product = (await prodRes.Content.ReadFromJsonAsync<ProductDetailDto>(ct))!;
        var packUnit = product.Units.First(u => u.Factor == 10);

        var supRes = await cloudClient.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/suppliers", cloudToken,
                new CreateSupplierRequest("موزع مزامنة", "01010000000", "القاهرة", null, null, 30, null, 0m)), ct);
        Assert.Equal(HttpStatusCode.OK, supRes.StatusCode);
        var supplier = (await supRes.Content.ReadFromJsonAsync<SupplierDto>(ct))!;

        var custRes = await cloudClient.SendAsync(
            Authed(HttpMethod.Post, "/api/customers", cloudToken,
                new CreateCustomerRequest("CUST-S8", "عميل مزامنة", "01020000000", null, "مدينة نصر", true, 5000m, 0m, null, true)), ct);
        Assert.Equal(HttpStatusCode.OK, custRes.StatusCode);
        var customer = (await custRes.Content.ReadFromJsonAsync<CustomerDto>(ct))!;

        // The manager's PIN and the branch settings reach the Edge with the bootstrap.
        Assert.Equal(HttpStatusCode.NoContent, (await cloudClient.SendAsync(
            Authed(HttpMethod.Post, $"/api/identity/users/{cloudOwner.User.Id}/pin", cloudToken, new SetPinRequest("4829")), ct)).StatusCode);
        var mainBranch = (await (await cloudClient.SendAsync(Authed(HttpMethod.Get, "/api/identity/branches", cloudToken), ct))
            .Content.ReadFromJsonAsync<List<BranchDto>>(ct))!.First();
        Assert.Equal(HttpStatusCode.OK, (await cloudClient.SendAsync(
            Authed(HttpMethod.Put, $"/api/identity/branches/{mainBranch.Id}", cloudToken, new UpdateBranchRequest(
                mainBranch.Name, mainBranch.Address, mainBranch.City, mainBranch.Area, mainBranch.Phone, mainBranch.OperationMode,
                mainBranch.IsMain, true, (BranchSettings.Default with { LoyaltyEarnPer = 10m }).MergeInto(mainBranch.Settings))), ct)).StatusCode);

        // Protocol version check on Cloud endpoint.
        var badProto = await cloudClient.GetAsync("/api/sync/heartbeat", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, badProto.StatusCode);

        // Generate activation code on Cloud.
        var activation = await CreateActivationAsync(cloudClient, cloudToken, "Main Edge PC", ct);

        // Create Edge factory connected via in-memory SwitchableHandler to Cloud TestServer.
        var link = new SwitchableHandler(() => cloud.Server.CreateHandler());
        await using var edge = MedixApiFactory.CreateEdgeWithCloud(
            () => new DelegatingHandlerAdapter(link),
            workerEnabled: false,
            seedEnabled: false,
            customClock: edgeClock);
        var edgeClient = edge.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // 1. Activate & Bootstrap Edge.
        await using (var scope = edge.Services.CreateAsyncScope())
        {
            var coordinator = scope.ServiceProvider.GetRequiredService<EdgeSyncCoordinator>();
            var actRes = await coordinator.ActivateAndBootstrapAsync("http://localhost", activation.ActivationCode, "Edge-B01", ct);
            Assert.True(actRes.IsSuccess, actRes.Error?.Message);
        }

        // Edge hides Cloud-only surfaces.
        Assert.Equal(HttpStatusCode.NotFound, (await edgeClient.GetAsync("/admin/login", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await edgeClient.GetAsync("/api/platform/tenants", ct)).StatusCode);

        // Missing X-Medix-Sync-Version rejected on Cloud /api/sync/activate.
        var badActivate = await cloudClient.PostAsJsonAsync("/api/sync/activate", new ActivateNodeApiRequest("XXXX-XXXX-XXXX", "X", "0.1.0"), ct);
        Assert.Equal(HttpStatusCode.UpgradeRequired, badActivate.StatusCode);

        // 2. Disconnect Cloud -> staff logs in OFFLINE!
        link.Offline = true;
        var edgeOwner = await LoginAsync(edgeClient, null, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct);
        string edgeToken = edgeOwner.AccessToken;
        Assert.Equal(tenantId, edgeOwner.User.TenantId);

        // 3. Full offline day on Edge: open shift, purchase 20 packs (200 base), 50 sales + credit sale + return + manual expense + close shift.
        var shiftRes = await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/treasury/shifts/open", edgeToken, new OpenShiftRequest(null, 1000m, "POS-1", "Offline day")), ct);
        Assert.Equal(HttpStatusCode.OK, shiftRes.StatusCode);
        var shift = (await shiftRes.Content.ReadFromJsonAsync<ShiftSummaryDto>(ct))!;

        var expiry = DateOnly.FromDateTime(baseTime.UtcDateTime.AddMonths(12));
        var order = await (await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/orders", edgeToken, new SavePurchaseOrderRequest(
                null, supplier.Id, null, null, [new PurchaseOrderLineInput(product.Id, packUnit.Id, 25, 100m)])), ct))
            .Content.ReadFromJsonAsync<PurchaseOrderDetailDto>(ct);
        Assert.Equal(HttpStatusCode.OK, (await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/inventory/shelves", edgeToken, new SetShelfRequest([product.Id], "S8")), ct)).StatusCode);
        var draft = await (await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/invoices", edgeToken, new SavePurchaseInvoiceRequest(
                null, supplier.Id, "EDGE-PINV-1", DateOnly.FromDateTime(baseTime.UtcDateTime), null,
                PurchasePaymentType.Credit, 0m, 200m, "Offline purchase",
                [new PurchaseInvoiceLineInput(product.Id, packUnit.Id, 20, 0, 100m, 0m, 0m, 0m, "LOT-S8", expiry, 150m)], order!.Id)), ct))
            .Content.ReadFromJsonAsync<PurchaseInvoiceDetailDto>(ct);
        Assert.Equal(HttpStatusCode.OK, (await edgeClient.SendAsync(
            Authed(HttpMethod.Post, $"/api/purchasing/invoices/{draft!.Id}/post", edgeToken), ct)).StatusCode);

        SaleInvoiceDetailDto? lastSale = null;
        for (int i = 0; i < 12; i++)
        {
            var saleRes = await edgeClient.SendAsync(
                Authed(HttpMethod.Post, "/api/sales/invoices", edgeToken, new CreateSaleRequest(
                    null, null, 0m, 0m, $"Cash sale {i}", null,
                    [new CreateSaleLineRequest(product.Id, packUnit.Id, 1)],
                    [new CreateSalePaymentRequest(PaymentMethods.Cash, 150m)])), ct);
            Assert.Equal(HttpStatusCode.OK, saleRes.StatusCode);
            lastSale = await saleRes.Content.ReadFromJsonAsync<SaleInvoiceDetailDto>(ct);
        }

        // Credit sale.
        var creditSaleRes = await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", edgeToken, new CreateSaleRequest(
                null, customer.Id, 0m, 0m, "Credit sale", null,
                [new CreateSaleLineRequest(product.Id, packUnit.Id, 2)],
                [new CreateSalePaymentRequest(PaymentMethods.Credit, 300m)])), ct);
        Assert.Equal(HttpStatusCode.OK, creditSaleRes.StatusCode);

        // Sales return (1 pack restocked).
        var retRes = await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/returns", edgeToken, new CreateSalesReturnRequest(
                null, lastSale!.Id, null, SalesRefundMethods.Cash, "Return offline",
                [new CreateSalesReturnLineRequest(lastSale.Lines[0].Id, product.Id, packUnit.Id, 1, 150m, true)])), ct);
        Assert.Equal(HttpStatusCode.OK, retRes.StatusCode);

        // A delivery paid to the courier by card (the drawer stays as it is), for a customer with a monthly medicine.
        Assert.Equal(HttpStatusCode.NoContent, (await edgeClient.SendAsync(
            Authed(HttpMethod.Put, $"/api/customers/{customer.Id}/refills", edgeToken, new SaveRefillsRequest(
                [new SaveRefillLine(product.Id, packUnit.Id, 1, 30, null, "S8")])), ct)).StatusCode);
        var codSale = await (await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", edgeToken, new CreateSaleRequest(
                null, customer.Id, 0m, 0m, "Delivery", null,
                [new CreateSaleLineRequest(product.Id, packUnit.Id, 1)],
                [new CreateSalePaymentRequest(PaymentMethods.OnDelivery, 150m)],
                Delivery: new CreateSaleDeliveryRequest(null, "01020000000", "مدينة نصر", 20m))), ct))
            .Content.ReadFromJsonAsync<SaleInvoiceDetailDto>(ct);
        var board = await (await edgeClient.SendAsync(Authed(HttpMethod.Get, "/api/sales/deliveries?open=true", edgeToken), ct))
            .Content.ReadFromJsonAsync<DeliveryBoardDto>(ct);
        Assert.Equal(HttpStatusCode.OK, (await edgeClient.SendAsync(
            Authed(HttpMethod.Post, $"/api/sales/deliveries/{board!.Items.Single().Id}/collect", edgeToken,
                new CollectDeliveryRequest(PaymentMethods.Card, 170m)), ct)).StatusCode);

        // Manual expense.
        Assert.Equal(HttpStatusCode.OK, (await edgeClient.SendAsync(
            Authed(HttpMethod.Post, $"/api/treasury/shifts/{shift.Id}/movements", edgeToken,
                new RecordManualCashMovementRequest(CashMovementTypes.Expense, 50m, "شاي وضيافة")), ct)).StatusCode);

        // Close shift offline.
        // Expected cash: 1000 - 200 (purchase cash) + 12*150 (cash sales) - 150 (return) - 50 (expense) = 2400
        var closeRes = await edgeClient.SendAsync(
            Authed(HttpMethod.Post, $"/api/treasury/shifts/{shift.Id}/close", edgeToken, new CloseShiftRequest(2390m, "Offline close")), ct);
        Assert.Equal(HttpStatusCode.OK, closeRes.StatusCode);

        // Price change after the sales, so the totals above keep their price.
        var priced = await (await edgeClient.SendAsync(Authed(HttpMethod.Get, "/api/inventory/prices", edgeToken), ct))
            .Content.ReadFromJsonAsync<PagedResult<PriceReviewItemDto>>(ct);
        Assert.Equal(HttpStatusCode.OK, (await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/inventory/price-changes", edgeToken, new ChangePricesRequest(
                "S8", [new PriceChangeLineInput(priced!.Items.Single().BatchId, 150m, 160m)])), ct)).StatusCode);

        // Verify outbox has pending messages BEFORE reconnect.
        int pendingBefore;
        await using (var scope = edge.Services.CreateAsyncScope())
        {
            var sdb = scope.ServiceProvider.GetRequiredService<SyncDbContext>();
            pendingBefore = await sdb.Outbox.CountAsync(o => o.Status == OutboxStatus.Pending, ct);
        }

        Assert.True(pendingBefore > 20, $"Expected > 20 pending outbox rows, got {pendingBefore}");

        // 4. Test mid-push duplicate replay (idempotency): push first 3 rows directly to Cloud, then reconnect & push ALL rows.
        List<SyncEnvelope> allEnvelopes;
        Guid nodeId;
        string nodeSecret;
        await using (var scope = edge.Services.CreateAsyncScope())
        {
            var sdb = scope.ServiceProvider.GetRequiredService<SyncDbContext>();
            var cfg = await sdb.EdgeConfigs.AsNoTracking().SingleAsync(ct);
            nodeId = cfg.NodeId!.Value;
            nodeSecret = cfg.NodeSecret!;
            var rows = await sdb.Outbox.OrderBy(o => o.Seq).Take(3).ToListAsync(ct);
            allEnvelopes = rows.Select(o => new SyncEnvelope(
                o.MessageId, nodeId, tenantId, cfg.BranchId, o.Type, o.AggregateId, o.SchemaVersion, o.CreatedAt, o.Payload)).ToList();
        }

        using (var tokenReq = new HttpRequestMessage(HttpMethod.Post, "/api/sync/token")
        {
            Content = JsonContent.Create(new NodeTokenApiRequest(nodeId, nodeSecret)),
        })
        {
            tokenReq.Headers.Add("X-Medix-Sync-Version", "1");
            var tokResp = await cloudClient.SendAsync(tokenReq, ct);
            Assert.Equal(HttpStatusCode.OK, tokResp.StatusCode);
            var tok = (await tokResp.Content.ReadFromJsonAsync<NodeTokenApiResponse>(ct))!;

            using var partialPush = Authed(HttpMethod.Post, "/api/sync/push", tok.AccessToken, new PushBatchApiRequest(allEnvelopes));
            partialPush.Headers.Add("X-Medix-Sync-Version", "1");
            var partialRes = await cloudClient.SendAsync(partialPush, ct);
            Assert.Equal(HttpStatusCode.OK, partialRes.StatusCode);
            var partialOut = (await partialRes.Content.ReadFromJsonAsync<PushBatchApiResponse>(ct))!;
            Assert.All(partialOut.Outcomes, o => Assert.Equal(PushResultCodes.Applied, o.Result));

            // Replay exact same 3 messages -> must return duplicate!
            using var replayPush = Authed(HttpMethod.Post, "/api/sync/push", tok.AccessToken, new PushBatchApiRequest(allEnvelopes));
            replayPush.Headers.Add("X-Medix-Sync-Version", "1");
            var replayOut = await (await cloudClient.SendAsync(replayPush, ct)).Content.ReadFromJsonAsync<PushBatchApiResponse>(ct);
            Assert.All(replayOut!.Outcomes, o => Assert.Equal(PushResultCodes.Duplicate, o.Result));
        }

        // 5. Reconnect Cloud and run full Edge sync cycle.
        link.Offline = false;
        await using (var scope = edge.Services.CreateAsyncScope())
        {
            var coordinator = scope.ServiceProvider.GetRequiredService<EdgeSyncCoordinator>();
            var summary = await coordinator.RunSyncCycleAsync(ct);
            Assert.True(summary.Succeeded, summary.Error);
            Assert.Null(summary.Error);
        }

        // Assert zero pending outbox rows and full parity between Edge and Cloud!
        await AssertParityAsync(edge, cloud, tenantId, shift.Id, supplier.Id, customer.Id, ct);

        await using (var scope = cloud.Services.CreateAsyncScope())
        {
            var purchasing = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>();
            var cloudOrder = await purchasing.PurchaseOrders.IgnoreQueryFilters().Include(o => o.Lines).SingleAsync(o => o.Id == order.Id, ct);
            Assert.Equal((PurchaseOrderStatus.Partial, 200), (cloudOrder.Status, Assert.Single(cloudOrder.Lines).ReceivedQtyBase));
            Assert.Equal(order.Id, (await purchasing.PurchaseInvoices.IgnoreQueryFilters().SingleAsync(i => i.Id == draft.Id, ct)).PurchaseOrderId);

            var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
            var cloudDelivery = await sales.DeliveryOrders.IgnoreQueryFilters().SingleAsync(ct);
            Assert.Equal((codSale!.Id, DeliveryStatus.Delivered, 170m), (cloudDelivery.InvoiceId, cloudDelivery.Status, cloudDelivery.CollectedAmount));
            Assert.Equal(15, (await sales.SalesInvoices.IgnoreQueryFilters().SingleAsync(i => i.Id == codSale.Id, ct)).LoyaltyPointsEarned);
            // The settlement came after the invoice was first queued: its rows must be there too.
            var codRows = await sales.Payments.IgnoreQueryFilters().Where(p => p.InvoiceId == codSale.Id).ToListAsync(ct);
            Assert.Equal((0m, 150m), (codRows.Where(p => p.Method == PaymentMethods.OnDelivery).Sum(p => p.Amount), codRows.Sum(p => p.Amount)));

            var customers = scope.ServiceProvider.GetRequiredService<CustomersDbContext>();
            Assert.Equal(15, await customers.LoyaltyLedger.IgnoreQueryFilters().Where(l => l.CustomerId == customer.Id).SumAsync(l => l.Points, ct));
            Assert.NotNull((await customers.Refills.IgnoreQueryFilters().SingleAsync(ct)).LastDispensedAt);
            Assert.Contains(await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().ActivityLog.IgnoreQueryFilters().ToListAsync(ct),
                e => e.Action == ActivityActions.SaleReturnOutsidePolicy);

            var inventory = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            Assert.Equal("S8", (await inventory.ProductLocations.IgnoreQueryFilters().SingleAsync(l => l.ProductId == product.Id, ct)).Shelf);
            var change = await inventory.PriceChanges.IgnoreQueryFilters().Include(c => c.Lines).SingleAsync(ct);
            Assert.Equal((150m, 160m), (change.Lines.Single().OldPrice, change.Lines.Single().NewPrice));
            Assert.Equal(160m, (await inventory.Batches.IgnoreQueryFilters().SingleAsync(b => b.ProductId == product.Id, ct)).SellPrice);
        }

        // Single writer: the cloud refuses to post for a branch that runs on its own Edge node.
        cloudToken = (await LoginAsync(cloudClient, MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct)).AccessToken;
        var cloudShift = await cloudClient.SendAsync(
            Authed(HttpMethod.Post, "/api/treasury/shifts/open", cloudToken, new OpenShiftRequest(null, 0m, "CLOUD", null)), ct);
        Assert.Equal(HttpStatusCode.Conflict, cloudShift.StatusCode);
        Assert.Contains("sync.branch_on_edge", await cloudShift.Content.ReadAsStringAsync(ct));

        // 6. Bidirectional shared sync + LWW conflict logging.
        // Edit customer on Cloud at t+1h, and on Edge (offline) at t+2h -> Edge wins & conflict logged.
        link.Offline = true;
        cloudClock.Advance(TimeSpan.FromHours(1));
        cloudToken = (await LoginAsync(cloudClient, MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct)).AccessToken;
        var cloudEdit = await cloudClient.SendAsync(
            Authed(HttpMethod.Put, $"/api/customers/{customer.Id}", cloudToken,
                new UpdateCustomerRequest("تعديل السحابة", "01020000000", null, "مدينة نصر", true, 5000m, null, true)), ct);
        Assert.Equal(HttpStatusCode.OK, cloudEdit.StatusCode);

        edgeClock.Set(baseTime.AddHours(2));
        edgeToken = (await LoginAsync(edgeClient, null, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct)).AccessToken;
        var edgeEdit = await edgeClient.SendAsync(
            Authed(HttpMethod.Put, $"/api/customers/{customer.Id}", edgeToken,
                new UpdateCustomerRequest("تعديل الفرع الأحدث", "01020000000", null, "مدينة نصر", true, 6000m, null, true)), ct);
        Assert.Equal(HttpStatusCode.OK, edgeEdit.StatusCode);

        // Reconnect and sync -> Edge pushes newer customer, Cloud logs conflict & accepts Edge winner.
        link.Offline = false;
        await using (var scope = edge.Services.CreateAsyncScope())
        {
            var coordinator = scope.ServiceProvider.GetRequiredService<EdgeSyncCoordinator>();
            var summary = await coordinator.RunSyncCycleAsync(ct);
            Assert.True(summary.Succeeded, summary.Error);
        }

        cloudToken = (await LoginAsync(cloudClient, MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct)).AccessToken;
        var cloudCust = await (await cloudClient.SendAsync(Authed(HttpMethod.Get, $"/api/customers/{customer.Id}", cloudToken), ct))
            .Content.ReadFromJsonAsync<CustomerDto>(ct);
        Assert.Equal("تعديل الفرع الأحدث", cloudCust!.Name);

        var conflicts = await (await cloudClient.SendAsync(Authed(HttpMethod.Get, "/api/sync/conflicts", cloudToken), ct))
            .Content.ReadFromJsonAsync<List<SyncConflictDto>>(ct);
        Assert.Contains(conflicts!, c => c.Entity == "customers.customers" && c.EntityId == customer.Id);

        // 7. 14-day signed licence grace period (Warning on day 11, Expired on day 15 blocks sales/purchases, allows reports & close shift!).
        edgeClock.Set(cloudClock.GetUtcNow().AddDays(11));
        edgeOwner = await LoginAsync(edgeClient, null, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct);
        edgeToken = edgeOwner.AccessToken;
        await using (var scope = edge.Services.CreateAsyncScope())
        {
            var state = scope.ServiceProvider.GetRequiredService<IEdgeRuntimeState>();
            Assert.Equal(EdgeLicenceStatus.Warning, state.GetLicenceStatus(edgeClock.GetUtcNow()));
        }

        // Open a shift on Edge at day 11 -> sale still succeeds!
        var licShiftRes = await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/treasury/shifts/open", edgeToken, new OpenShiftRequest(null, 100m, "LIC-1", null)), ct);
        Assert.Equal(HttpStatusCode.OK, licShiftRes.StatusCode);
        var licShift = (await licShiftRes.Content.ReadFromJsonAsync<ShiftSummaryDto>(ct))!;

        var day11Sale = await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", edgeToken, new CreateSaleRequest(
                null, null, 0m, 0m, "Day 11 sale", null,
                [new CreateSaleLineRequest(product.Id, packUnit.Id, 1)],
                [new CreateSalePaymentRequest(PaymentMethods.Cash, 160m)])), ct);
        Assert.Equal(HttpStatusCode.OK, day11Sale.StatusCode);

        // Advance past day 14 -> Expired!
        edgeClock.Set(cloudClock.GetUtcNow().AddDays(15));
        edgeOwner = await LoginAsync(edgeClient, null, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct);
        edgeToken = edgeOwner.AccessToken;
        await using (var scope = edge.Services.CreateAsyncScope())
        {
            var state = scope.ServiceProvider.GetRequiredService<IEdgeRuntimeState>();
            Assert.Equal(EdgeLicenceStatus.Expired, state.GetLicenceStatus(edgeClock.GetUtcNow()));
        }

        // New sale and new purchase MUST return 403 Forbidden.
        var expiredSale = await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", edgeToken, new CreateSaleRequest(
                null, null, 0m, 0m, "Blocked", null,
                [new CreateSaleLineRequest(product.Id, packUnit.Id, 1)],
                [new CreateSalePaymentRequest(PaymentMethods.Cash, 150m)])), ct);
        Assert.Equal(HttpStatusCode.Forbidden, expiredSale.StatusCode);

        var expiredPurchase = await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/invoices", edgeToken, new SavePurchaseInvoiceRequest(
                null, supplier.Id, "BLOCKED-P", DateOnly.FromDateTime(baseTime.UtcDateTime), null,
                PurchasePaymentType.Cash, 0m, 0m, null,
                [new PurchaseInvoiceLineInput(product.Id, packUnit.Id, 1, 0, 100m, 0m, 0m, 0m, "B-LOT", expiry, 150m)])), ct);
        Assert.Equal(HttpStatusCode.Forbidden, expiredPurchase.StatusCode);

        // Reports AND Close Shift MUST still succeed while expired!
        Assert.Equal(HttpStatusCode.OK, (await edgeClient.SendAsync(
            Authed(HttpMethod.Get, "/api/reports/sales-profit", edgeToken), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await edgeClient.SendAsync(
            Authed(HttpMethod.Post, $"/api/treasury/shifts/{licShift.Id}/close", edgeToken, new CloseShiftRequest(250m, "Close while expired")), ct)).StatusCode);

        // Renew licence by syncing heartbeat with Cloud -> status returns to Valid and new sales work again!
        cloudClock.Set(edgeClock.GetUtcNow());
        link.Offline = false;
        await using (var scope = edge.Services.CreateAsyncScope())
        {
            var coordinator = scope.ServiceProvider.GetRequiredService<EdgeSyncCoordinator>();
            var renewSummary = await coordinator.RunSyncCycleAsync(ct);
            Assert.True(renewSummary.Succeeded, renewSummary.Error);

            var state = scope.ServiceProvider.GetRequiredService<IEdgeRuntimeState>();
            await state.EnsureLoadedAsync(ct);
            Assert.Equal(EdgeLicenceStatus.Valid, state.GetLicenceStatus(edgeClock.GetUtcNow()));
        }

        Assert.Equal(HttpStatusCode.OK, (await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/treasury/shifts/open", edgeToken, new OpenShiftRequest(null, 50m, "LIC-2", null)), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await edgeClient.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", edgeToken, new CreateSaleRequest(
                null, null, 0m, 0m, "Renewed sale", null,
                [new CreateSaleLineRequest(product.Id, packUnit.Id, 1)],
                [new CreateSalePaymentRequest(PaymentMethods.Cash, 160m)])), ct)).StatusCode);

        // 8. Disaster Recovery bootstrap on a BRAND NEW Edge DB for the same branch (revokes old node + preserves document sequences!).
        cloudToken = (await LoginAsync(cloudClient, MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct)).AccessToken;
        var recoveryActivation = await CreateActivationAsync(cloudClient, cloudToken, "Recovered Edge PC", ct);
        var recoveryLink = new SwitchableHandler(() => cloud.Server.CreateHandler());
        await using var recoveredEdge = MedixApiFactory.CreateEdgeWithCloud(
            () => new DelegatingHandlerAdapter(recoveryLink),
            workerEnabled: false,
            seedEnabled: false,
            customClock: new MutableClock(cloudClock.GetUtcNow()));
        var recClient = recoveredEdge.CreateClient();

        await using (var scope = recoveredEdge.Services.CreateAsyncScope())
        {
            var coordinator = scope.ServiceProvider.GetRequiredService<EdgeSyncCoordinator>();
            var actRes = await coordinator.ActivateAndBootstrapAsync("http://localhost", recoveryActivation.ActivationCode, "Recovered", ct);
            Assert.True(actRes.IsSuccess, actRes.Error?.Message);
        }

        await using (var scope = recoveredEdge.Services.CreateAsyncScope())
        {
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Assert.NotNull((await identity.Users.IgnoreQueryFilters().SingleAsync(u => u.IsOwner, ct)).PinHash);
            Assert.True(await identity.ActivityLog.IgnoreQueryFilters().AnyAsync(ct));
            var customers = scope.ServiceProvider.GetRequiredService<CustomersDbContext>();
            Assert.Equal(15, await customers.LoyaltyLedger.IgnoreQueryFilters().SumAsync(l => l.Points, ct));
            Assert.Single(await customers.Refills.IgnoreQueryFilters().ToListAsync(ct));
            Assert.Single(await scope.ServiceProvider.GetRequiredService<SalesDbContext>().DeliveryOrders.IgnoreQueryFilters().ToListAsync(ct));
            Assert.False((await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Products.IgnoreQueryFilters().SingleAsync(p => p.Id == product.Id, ct)).IsReturnable);
        }

        var recOwner = await LoginAsync(recClient, null, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword, ct);
        // Opening a shift & selling on the recovered Edge must NOT collide with previous invoice numbers!
        Assert.Equal(HttpStatusCode.OK, (await recClient.SendAsync(
            Authed(HttpMethod.Post, "/api/treasury/shifts/open", recOwner.AccessToken, new OpenShiftRequest(null, 0m, "REC-1", null)), ct)).StatusCode);
        var recSale = await recClient.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", recOwner.AccessToken, new CreateSaleRequest(
                null, null, 0m, 0m, "After DR", null,
                [new CreateSaleLineRequest(product.Id, packUnit.Id, 1)],
                [new CreateSalePaymentRequest(PaymentMethods.Cash, 160m)])), ct);
        Assert.Equal(HttpStatusCode.OK, recSale.StatusCode);

        // Old Edge node is now revoked by single-active-node-per-branch rule.
        await using (var scope = edge.Services.CreateAsyncScope())
        {
            var coordinator = scope.ServiceProvider.GetRequiredService<EdgeSyncCoordinator>();
            var revokedSummary = await coordinator.RunSyncCycleAsync(ct);
            Assert.False(revokedSummary.Succeeded);
        }

        // 9. UI smoke test: Cloud /Sync/Sync & Edge StatusJson (zero CDN).
        var statusRes = await edgeClient.SendAsync(Authed(HttpMethod.Get, "/api/sync/status", edgeToken), ct);
        Assert.Equal(HttpStatusCode.OK, statusRes.StatusCode);
        var statusDto = (await statusRes.Content.ReadFromJsonAsync<EdgeSyncStatusDto>(ct))!;
        Assert.True(statusDto.IsEdgeMode);
        Assert.True(statusDto.IsActivated);

        var uiClient = cloud.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true, HandleCookies = true });
        var loginPage = await uiClient.GetStringAsync("/account/login", ct);
        var afToken = Regex.Match(loginPage, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var postLogin = await uiClient.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = afToken,
            ["TenantCode"] = MedixApiFactory.SeedTenant,
            ["UserName"] = MedixApiFactory.SeedUser,
            ["Password"] = MedixApiFactory.SeedPassword,
        }), ct);
        Assert.Equal(HttpStatusCode.OK, postLogin.StatusCode);

        string syncHtml = await uiClient.GetStringAsync("/Sync/Sync", ct);
        Assert.Contains("dir=\"rtl\"", syncHtml);
        Assert.DoesNotContain("https://", syncHtml, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task AssertParityAsync(
        MedixApiFactory edge,
        MedixApiFactory cloud,
        Guid tenantId,
        Guid shiftId,
        Guid supplierId,
        Guid customerId,
        CancellationToken ct)
    {
        await using var edgeScope = edge.Services.CreateAsyncScope();
        await using var cloudScope = cloud.Services.CreateAsyncScope();

        using var _1 = TenantScope.Begin(tenantId);

        var eSync = edgeScope.ServiceProvider.GetRequiredService<SyncDbContext>();
        Assert.Equal(0, await eSync.Outbox.CountAsync(o => o.Status != OutboxStatus.Sent, ct));

        var eInv = edgeScope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var cInv = cloudScope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var eBal = await eInv.StockBalances.AsNoTracking().OrderBy(b => b.BatchId).Select(b => new { b.BatchId, b.QtyBase }).ToListAsync(ct);
        var cBal = await cInv.StockBalances.IgnoreQueryFilters().AsNoTracking().Where(b => b.TenantId == tenantId).OrderBy(b => b.BatchId).Select(b => new { b.BatchId, b.QtyBase }).ToListAsync(ct);
        Assert.Equal(eBal, cBal);
        Assert.Single(cBal);
        Assert.Equal(60, cBal[0].QtyBase); // 200 purchased - 120 cash sales - 20 credit sale - 10 delivery + 10 return

        var eSales = edgeScope.ServiceProvider.GetRequiredService<SalesDbContext>();
        var cSales = cloudScope.ServiceProvider.GetRequiredService<SalesDbContext>();
        Assert.Equal(
            await eSales.SalesInvoices.AsNoTracking().SumAsync(i => i.Total, ct),
            await cSales.SalesInvoices.IgnoreQueryFilters().AsNoTracking().Where(i => i.TenantId == tenantId).SumAsync(i => i.Total, ct));
        Assert.Equal(
            await eSales.SalesInvoices.AsNoTracking().CountAsync(ct),
            await cSales.SalesInvoices.IgnoreQueryFilters().AsNoTracking().Where(i => i.TenantId == tenantId).CountAsync(ct));

        // Refund payments of returns travel too, so the cloud reports the same cash.
        decimal edgeRefunds = await eSales.Payments.AsNoTracking().Where(p => p.ReturnId != null).SumAsync(p => p.Amount, ct);
        Assert.NotEqual(0m, edgeRefunds);
        Assert.Equal(edgeRefunds, await cSales.Payments.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.ReturnId != null).SumAsync(p => p.Amount, ct));

        var eTr = edgeScope.ServiceProvider.GetRequiredService<TreasuryDbContext>();
        var cTr = cloudScope.ServiceProvider.GetRequiredService<TreasuryDbContext>();
        var eShift = await eTr.Shifts.AsNoTracking().SingleAsync(s => s.Id == shiftId, ct);
        var cShift = await cTr.Shifts.IgnoreQueryFilters().AsNoTracking().SingleAsync(s => s.Id == shiftId, ct);
        Assert.Equal(eShift.ExpectedCash, cShift.ExpectedCash);
        Assert.Equal(eShift.Difference, cShift.Difference);
        Assert.Equal(eShift.Status, cShift.Status);

        var ePur = edgeScope.ServiceProvider.GetRequiredService<PurchasingDbContext>();
        var cPur = cloudScope.ServiceProvider.GetRequiredService<PurchasingDbContext>();
        Assert.Equal(
            await ePur.SupplierLedger.AsNoTracking().Where(l => l.SupplierId == supplierId).SumAsync(l => l.Amount, ct),
            await cPur.SupplierLedger.IgnoreQueryFilters().AsNoTracking().Where(l => l.SupplierId == supplierId).SumAsync(l => l.Amount, ct));

        var eCust = edgeScope.ServiceProvider.GetRequiredService<CustomersDbContext>();
        var cCust = cloudScope.ServiceProvider.GetRequiredService<CustomersDbContext>();
        Assert.Equal(
            await eCust.CustomerLedger.AsNoTracking().Where(l => l.CustomerId == customerId).SumAsync(l => l.Amount, ct),
            await cCust.CustomerLedger.IgnoreQueryFilters().AsNoTracking().Where(l => l.CustomerId == customerId).SumAsync(l => l.Amount, ct));
    }
}
