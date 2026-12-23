using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Catalog.Domain;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Customers.Features;
using Medix.Modules.Customers.Infrastructure;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Features;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Features;
using Medix.Modules.Sales.Infrastructure;
using Medix.Modules.Treasury.Domain;
using Medix.Modules.Treasury.Features;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.IntegrationTests;

/// <summary>Manager approval, return policy, activity log, monthly refills, loyalty points, and delivery orders.</summary>
public partial class Wave3Tests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
{
    private const string CashierPassword = "Cashier@123";
    private const string ManagerPin = "4829";

    private readonly HttpClient _client = factory.CreateClient();
    private readonly HttpClient _web = factory.CreateClient();
    private string _owner = "";
    private Guid _ownerId;
    private string _cashier = "";
    private BranchDto _branch = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static DateOnly Today => CairoTime.Today(DateTimeOffset.UtcNow);

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null, string? token = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? _owner);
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

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        string text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode}: {text}");
        Assert.Contains(code, text);
    }

    private async Task<LoginResponse> LoginAsync(string user, string password) =>
        await ReadAsync<LoginResponse>(await _client.PostAsJsonAsync(
            "/api/identity/login", new LoginRequest(MedixApiFactory.SeedTenant, user, password), Ct));

    /// <summary>The owner (with a PIN and an open shift), the branch settings, and a cashier who may sell and return but not more.</summary>
    private async Task SetupAsync(BranchSettings? settings = null)
    {
        var owner = await LoginAsync(MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);
        (_owner, _ownerId) = (owner.AccessToken, owner.User.Id);
        _branch = (await ReadAsync<List<BranchDto>>(await SendAsync(HttpMethod.Get, "/api/identity/branches"))).First(b => b.IsMain);
        await ReadAsync<BranchDto>(await SendAsync(HttpMethod.Put, $"/api/identity/branches/{_branch.Id}", new UpdateBranchRequest(
            _branch.Name, _branch.Address, _branch.City, _branch.Area, _branch.Phone, _branch.OperationMode, true, true,
            (settings ?? BranchSettings.Default).MergeInto(_branch.Settings))));
        Assert.Equal(HttpStatusCode.NoContent,
            (await SendAsync(HttpMethod.Post, $"/api/identity/users/{_ownerId}/pin", new SetPinRequest(ManagerPin))).StatusCode);

        var users = await ReadAsync<List<UserDto>>(await SendAsync(HttpMethod.Get, "/api/identity/users"));
        if (users.All(u => u.UserName != "till"))
        {
            var role = await ReadAsync<RoleDto>(await SendAsync(HttpMethod.Post, "/api/identity/roles", new CreateRoleRequest(
                "Till only", null, [Permissions.SalesSell, Permissions.SalesReturn, Permissions.TreasuryShift])));
            await ReadAsync<UserDto>(await SendAsync(HttpMethod.Post, "/api/identity/users", new CreateUserRequest(
                "till", "كاشير الاختبار", null, CashierPassword, false, _branch.Id, [role.Id], [_branch.Id])));
        }

        _cashier = (await LoginAsync("till", CashierPassword)).AccessToken;
        foreach (string token in new[] { _owner, _cashier })
        {
            var open = await SendAsync(HttpMethod.Post, "/api/treasury/shifts/open", new OpenShiftRequest(null, 500m, "W3", null), token);
            Assert.True(open.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict);
        }
    }

    /// <summary>A product sold by the box (100 pounds, 10 strips) with 100 strips in stock.</summary>
    private async Task<(ProductDetailDto Product, Guid Strip, Guid Box)> ProductAsync(string code, bool returnable = true)
    {
        var product = await ReadAsync<ProductDetailDto>(await SendAsync(HttpMethod.Post, "/api/catalog/products", new CreateProductRequest(
            code, $"صنف {code}", $"Item {code}", null, null, null, ProductTypes.Drug, false, true, 0m, 0, 10, 10, true,
            [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)], [], IsReturnable: returnable)));
        string csv = $"product_code,batch_no,expiry_date,qty_base,sell_price,unit_cost_base\n{code},{code}-1,{Today.AddYears(1):yyyy-MM-dd},100,100,5\n";
        using var form = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "file", "opening.csv" } };
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/opening-stock/import") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _owner);
        Assert.Equal(1, (await ReadAsync<ImportResultDto>(await _client.SendAsync(req, Ct))).Created);
        return (product, product.Units.First(u => u.IsBase).Id, product.Units.First(u => !u.IsBase).Id);
    }

    private async Task<CustomerDto> CustomerAsync(string name, string phone) =>
        await ReadAsync<CustomerDto>(await SendAsync(HttpMethod.Post, "/api/customers",
            new CreateCustomerRequest(null, name, phone, null, "شارع التحرير", true, 1000m, 0m, null)));

    private static CreateSaleRequest Sale(
        Guid product, Guid unit, decimal qty, decimal paid, string method = PaymentMethods.Cash, Guid? customer = null) =>
        new(null, customer, 0m, 0m, null, null, [new CreateSaleLineRequest(product, unit, qty)],
            paid > 0m ? [new CreateSalePaymentRequest(method, paid)] : []);

    private Task<HttpResponseMessage> PostSaleAsync(CreateSaleRequest request, string? token = null) =>
        SendAsync(HttpMethod.Post, "/api/sales/invoices", request, token);

    private async Task<SaleInvoiceDetailDto> SellAsync(CreateSaleRequest request, string? token = null) =>
        await ReadAsync<SaleInvoiceDetailDto>(await PostSaleAsync(request, token));

    private Task<HttpResponseMessage> PostReturnAsync(
        SaleInvoiceDetailDto sale, Guid unit, decimal qty, string method = SalesRefundMethods.Cash, string? token = null, ManagerApprovalInput? approval = null) =>
        SendAsync(HttpMethod.Post, "/api/sales/returns", new CreateSalesReturnRequest(
            null, sale.Id, null, method, null,
            [new CreateSalesReturnLineRequest(sale.Lines[0].Id, sale.Lines[0].ProductId, unit, qty, null)], null, approval), token);

    private async Task<int> StockAsync(string code) =>
        (await ReadAsync<PagedResult<StockBatchItemDto>>(await SendAsync(HttpMethod.Get, $"/api/inventory/stock?search={code}"))).Items.Sum(b => b.QtyBase);

    private async Task<IReadOnlyList<ActivityEntryDto>> ActivityAsync(string action) =>
        (await ReadAsync<ActivityPageDto>(await SendAsync(HttpMethod.Get, $"/api/reports/activity?action={action}&pageSize=200"))).Entries.Items;

    private async Task<int> PointsAsync(Guid customer) =>
        (await ReadAsync<LoyaltyStatementDto>(await SendAsync(HttpMethod.Get, $"/api/customers/{customer}/loyalty"))).Balance;

    private async Task<decimal> ShiftCashAsync() =>
        (await ReadAsync<ShiftSummaryDto>(await SendAsync(HttpMethod.Get, "/api/treasury/shifts/current"))).CashNet;

    private async Task<DeliveryItemDto> DeliveryOfAsync(Guid invoice, bool open = true) =>
        (await ReadAsync<DeliveryBoardDto>(await SendAsync(HttpMethod.Get, $"/api/sales/deliveries?open={open.ToString().ToLowerInvariant()}")))
            .Items.Single(d => d.InvoiceId == invoice);

    [Fact]
    public async Task A_manager_pin_lets_the_cashier_do_one_thing_and_is_recorded()
    {
        await SetupAsync();
        var (product, _, box) = await ProductAsync("W3-PIN");
        var ok = new ManagerApprovalInput(_ownerId, ManagerPin);

        // Price change.
        var cheaper = Sale(product.Id, box, 1, 80m) with { Lines = [new CreateSaleLineRequest(product.Id, box, 1, 0m, 80m)] };
        await AssertErrorAsync(await PostSaleAsync(cheaper, _cashier), HttpStatusCode.Forbidden, "sales.price_override_forbidden");
        await AssertErrorAsync(await PostSaleAsync(cheaper with { Approval = ok with { Pin = "9999" } }, _cashier), HttpStatusCode.Forbidden, "approval.invalid_pin");
        Assert.Equal(100, await StockAsync("W3-PIN"));
        var sale = await SellAsync(cheaper with { Approval = ok }, _cashier);
        Assert.Equal(80m, sale.Total);
        var logged = Assert.Single(await ActivityAsync(ActivityActions.SalePriceOverride), e => e.DocId == sale.Id);
        Assert.NotNull(logged.ApproverName);
        Assert.Equal("كاشير الاختبار", logged.UserName);
        Assert.NotEmpty(await ActivityAsync(ActivityActions.PinFailed));

        // Discount over the cashier's limit.
        var discounted = Sale(product.Id, box, 1, 50m) with { InvoiceDiscountPercent = 50m };
        Assert.Equal(HttpStatusCode.Forbidden, (await PostSaleAsync(discounted, _cashier)).StatusCode);
        var half = await SellAsync(discounted with { Approval = ok }, _cashier);
        Assert.Equal(50m, half.Total);
        Assert.Contains(await ActivityAsync(ActivityActions.SaleDiscount), e => e.DocId == half.Id && e.ApproverName is not null);

        // The approval covered those sales only.
        Assert.Equal(HttpStatusCode.Forbidden, (await PostSaleAsync(discounted, _cashier)).StatusCode);

        // The cashier may not read the log.
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Get, "/api/reports/activity", null, _cashier)).StatusCode);
    }

    [Fact]
    public async Task Five_wrong_pins_lock_the_approval()
    {
        await SetupAsync();
        var (product, _, box) = await ProductAsync("W3-LOCK");
        await AssertErrorAsync(await SendAsync(HttpMethod.Post, $"/api/identity/users/{_ownerId}/pin", new SetPinRequest("1234")),
            HttpStatusCode.BadRequest, "identity.pin_easy");
        var request = Sale(product.Id, box, 1, 80m) with { Lines = [new CreateSaleLineRequest(product.Id, box, 1, 0m, 80m)] };
        for (int i = 0; i < 5; i++)
        {
            await AssertErrorAsync(await PostSaleAsync(request with { Approval = new(_ownerId, "9998") }, _cashier), HttpStatusCode.Forbidden, "approval.invalid_pin");
        }

        await AssertErrorAsync(await PostSaleAsync(request with { Approval = new(_ownerId, ManagerPin) }, _cashier), HttpStatusCode.Forbidden, "approval.locked");

        // A new PIN opens it again.
        await SendAsync(HttpMethod.Post, $"/api/identity/users/{_ownerId}/pin", new SetPinRequest(ManagerPin));
        await SellAsync(request with { Approval = new(_ownerId, ManagerPin) }, _cashier);
    }

    [Fact]
    public async Task Late_and_non_returnable_goods_need_the_manager()
    {
        await SetupAsync(BranchSettings.Default with { ReturnDays = 14 });
        var ok = new ManagerApprovalInput(_ownerId, ManagerPin);
        var (normal, _, box) = await ProductAsync("W3-RET");
        var (fridge, _, fridgeBox) = await ProductAsync("W3-FRIDGE", returnable: false);

        // In time: the cashier alone.
        var fresh = await SellAsync(Sale(normal.Id, box, 1, 100m), _cashier);
        await ReadAsync<SalesReturnDetailDto>(await PostReturnAsync(fresh, box, 1, token: _cashier));

        var late = await SellAsync(Sale(normal.Id, box, 1, 100m), _cashier);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
            await db.SalesInvoices.IgnoreQueryFilters().Where(i => i.Id == late.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.IssuedAt, i => i.IssuedAt.AddDays(-20)), Ct);
        }

        await AssertErrorAsync(await PostReturnAsync(late, box, 1, token: _cashier), HttpStatusCode.Forbidden, "sales.return_policy");
        var returned = await ReadAsync<SalesReturnDetailDto>(await PostReturnAsync(late, box, 1, token: _cashier, approval: ok));
        Assert.Contains(await ActivityAsync(ActivityActions.SaleReturnOutsidePolicy), e => e.DocId == returned.Id && e.ApproverName is not null);

        var cold = await SellAsync(Sale(fridge.Id, fridgeBox, 1, 100m), _cashier);
        await AssertErrorAsync(await PostReturnAsync(cold, fridgeBox, 1, token: _cashier), HttpStatusCode.Forbidden, "sales.return_policy");
        await ReadAsync<SalesReturnDetailDto>(await PostReturnAsync(cold, fridgeBox, 1, token: _cashier, approval: ok));
    }

    [Fact]
    public async Task Points_are_earned_redeemed_and_given_back_with_the_return()
    {
        await SetupAsync(BranchSettings.Default with { LoyaltyEarnPer = 10m, LoyaltyPointValue = 0.5m, LoyaltyMinRedeem = 5 });
        var (product, strip, box) = await ProductAsync("W3-PTS");
        var customer = await CustomerAsync("عميل نقاط", "01055500001");

        var first = await SellAsync(Sale(product.Id, box, 2, 200m, customer: customer.Id));
        Assert.Equal((20, 20), (first.LoyaltyPointsEarned, await PointsAsync(customer.Id)));

        // Credit earns nothing.
        Assert.Equal(0, (await SellAsync(Sale(product.Id, box, 1, 100m, PaymentMethods.Credit, customer.Id))).LoyaltyPointsEarned);

        await AssertErrorAsync(await PostSaleAsync(Sale(product.Id, box, 1, 100m, customer: customer.Id) with { RedeemPoints = 4 }),
            HttpStatusCode.BadRequest, "sales.loyalty_minimum");
        await AssertErrorAsync(await PostSaleAsync(Sale(product.Id, box, 1, 85m, customer: customer.Id) with { RedeemPoints = 30 }),
            HttpStatusCode.Conflict, "customers.loyalty_insufficient");

        // 20 points = 10 pounds, which pays one strip in full.
        var free = await SellAsync(Sale(product.Id, strip, 1, 0m, customer: customer.Id) with { RedeemPoints = 20 });
        Assert.Equal((0m, 10m, 0), (free.Total, free.LoyaltyDiscount, await PointsAsync(customer.Id)));

        // Returning it refunds the points, not money.
        var back = await ReadAsync<SalesReturnDetailDto>(await PostReturnAsync(free, strip, 1));
        Assert.Equal((0m, 20), (back.Total, await PointsAsync(customer.Id)));

        // Half of the first sale: half of its points.
        await ReadAsync<SalesReturnDetailDto>(await PostReturnAsync(first, box, 1));
        Assert.Equal(10, await PointsAsync(customer.Id));

        await AssertErrorAsync(await SendAsync(HttpMethod.Post, $"/api/customers/{customer.Id}/loyalty", new AdjustLoyaltyRequest(5, null)),
            HttpStatusCode.BadRequest, "customers.loyalty_note");
        Assert.True((await SendAsync(HttpMethod.Post, $"/api/customers/{customer.Id}/loyalty", new AdjustLoyaltyRequest(5, "تعويض"))).IsSuccessStatusCode);
        Assert.Equal(15, await PointsAsync(customer.Id));
        Assert.NotEmpty(await ActivityAsync(ActivityActions.LoyaltyAdjusted));
    }

    [Fact]
    public async Task The_same_points_cannot_be_spent_twice_at_once()
    {
        await SetupAsync(BranchSettings.Default with { LoyaltyEarnPer = 10m, LoyaltyPointValue = 0.5m });
        var (product, _, box) = await ProductAsync("W3-RACE");
        var customer = await CustomerAsync("عميل سباق", "01055500002");
        await SellAsync(Sale(product.Id, box, 1, 100m, customer: customer.Id));

        var redeem = Sale(product.Id, box, 1, 95m, PaymentMethods.Cash, customer.Id) with { RedeemPoints = 10 };
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PostSaleAsync(redeem)));
        // The winner earns 9 points, too few for another 10.
        Assert.Equal(1, results.Count(r => r.IsSuccessStatusCode));
        Assert.Equal(9, await PointsAsync(customer.Id));
    }

    [Fact]
    public async Task Buying_the_monthly_medicine_moves_its_next_date()
    {
        await SetupAsync();
        var (product, _, box) = await ProductAsync("W3-REFILL");
        var customer = await CustomerAsync("عميل شهري", "01055500003");
        var saved = await SendAsync(HttpMethod.Put, $"/api/customers/{customer.Id}/refills",
            new SaveRefillsRequest([new SaveRefillLine(product.Id, box, 1, 30, Today.AddDays(2), "بعد الأكل")]));
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync(Ct));

        async Task<RefillCustomerDto?> DueAsync() =>
            (await ReadAsync<List<RefillCustomerDto>>(await SendAsync(HttpMethod.Get, $"/api/customers/refills/due?dueBy={Today.AddDays(7):yyyy-MM-dd}")))
                .SingleOrDefault(c => c.CustomerId == customer.Id);

        Assert.Null((await DueAsync())!.RemindedAt);
        Assert.True((await SendAsync(HttpMethod.Post, $"/api/customers/{customer.Id}/refills/reminded?dueBy={Today.AddDays(7):yyyy-MM-dd}")).IsSuccessStatusCode);
        Assert.NotNull((await DueAsync())!.RemindedAt);

        await SellAsync(Sale(product.Id, box, 1, 100m, customer: customer.Id));
        Assert.Null(await DueAsync());
        var list = await ReadAsync<RefillCustomerDto>(await SendAsync(HttpMethod.Get, $"/api/customers/{customer.Id}/refills"));
        var item = Assert.Single(list.Items);
        Assert.True(item.NextDueOn >= Today.AddDays(30));
        Assert.Null(item.LastRemindedAt);
    }

    [Fact]
    public async Task Cash_on_delivery_reaches_the_drawer_only_when_the_courier_brings_it()
    {
        await SetupAsync();
        var (product, _, box) = await ProductAsync("W3-COD");
        var delivery = new CreateSaleDeliveryRequest("أم أحمد", "01055500004", "12 شارع النصر", 20m);
        await AssertErrorAsync(await PostSaleAsync(Sale(product.Id, box, 1, 100m, PaymentMethods.OnDelivery)),
            HttpStatusCode.BadRequest, "sales.cod_needs_delivery");

        decimal cashBefore = await ShiftCashAsync();
        var sale = await SellAsync(Sale(product.Id, box, 3, 300m, PaymentMethods.OnDelivery) with { Delivery = delivery });
        Assert.Equal((cashBefore, 70), (await ShiftCashAsync(), await StockAsync("W3-COD")));
        var order = await DeliveryOfAsync(sale.Id);
        Assert.Equal((DeliveryStatus.Preparing, 300m, 320m), (order.Status, order.GoodsDue, order.ToCollect));

        Assert.True((await SendAsync(HttpMethod.Post, $"/api/sales/deliveries/{order.Id}/dispatch", new DispatchDeliveryRequest("محمود"))).IsSuccessStatusCode);

        // One box refused at the door: taken off what the courier owes, no cash moves.
        await AssertErrorAsync(await PostReturnAsync(sale, box, 1), HttpStatusCode.Conflict, "sales.refund_unpaid_delivery");
        await ReadAsync<SalesReturnDetailDto>(await PostReturnAsync(sale, box, 1, SalesRefundMethods.OnDelivery));
        Assert.Equal((cashBefore, 220m), (await ShiftCashAsync(), (await DeliveryOfAsync(sale.Id)).ToCollect));

        await AssertErrorAsync(await SendAsync(HttpMethod.Post, $"/api/sales/deliveries/{order.Id}/collect", new CollectDeliveryRequest(PaymentMethods.Cash, 320m)),
            HttpStatusCode.Conflict, "sales.delivery_amount_changed");
        var collects = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
            SendAsync(HttpMethod.Post, $"/api/sales/deliveries/{order.Id}/collect", new CollectDeliveryRequest(PaymentMethods.Cash, 220m))));
        Assert.Equal(1, collects.Count(r => r.IsSuccessStatusCode));
        Assert.Equal(cashBefore + 220m, await ShiftCashAsync());

        // Collected goods are an ordinary paid invoice now.
        await ReadAsync<SalesReturnDetailDto>(await PostReturnAsync(sale, box, 1));
        Assert.Equal((cashBefore + 120m, 90), (await ShiftCashAsync(), await StockAsync("W3-COD")));
    }

    [Fact]
    public async Task A_refused_delivery_returns_the_goods_and_leaves_nothing_to_collect()
    {
        await SetupAsync(BranchSettings.Default with { ReturnDays = 1 });
        var (product, _, box) = await ProductAsync("W3-REFUSE", returnable: false);
        var delivery = new CreateSaleDeliveryRequest(null, "01055500005", "شارع الهرم", 0m);
        decimal cash = await ShiftCashAsync();
        var sale = await SellAsync(Sale(product.Id, box, 2, 200m, PaymentMethods.OnDelivery) with { Delivery = delivery });
        var order = await DeliveryOfAsync(sale.Id);
        var refused = await ReadAsync<SalesReturnDetailDto>(
            await SendAsync(HttpMethod.Post, $"/api/sales/deliveries/{order.Id}/refuse", new RefuseDeliveryRequest("مش موجود")));
        Assert.Equal(200m, refused.Total);
        Assert.Equal((100, cash), (await StockAsync("W3-REFUSE"), await ShiftCashAsync()));
        await AssertErrorAsync(await SendAsync(HttpMethod.Post, $"/api/sales/deliveries/{order.Id}/collect", new CollectDeliveryRequest(null)),
            HttpStatusCode.Conflict, "sales.delivery_closed");
        Assert.Equal(DeliveryStatus.Returned, (await DeliveryOfAsync(sale.Id, open: false)).Status);

        // Paid before: refusing would hide where the money went.
        var paid = await SellAsync(Sale(product.Id, box, 1, 100m) with { Delivery = delivery });
        var paidOrder = await DeliveryOfAsync(paid.Id);
        Assert.Equal(0m, paidOrder.ToCollect);
        await AssertErrorAsync(await SendAsync(HttpMethod.Post, $"/api/sales/deliveries/{paidOrder.Id}/refuse", new RefuseDeliveryRequest(null)),
            HttpStatusCode.Conflict, "sales.delivery_prepaid");
        Assert.True((await SendAsync(HttpMethod.Post, $"/api/sales/deliveries/{paidOrder.Id}/collect", new CollectDeliveryRequest(null))).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Another_pharmacy_sees_none_of_it()
    {
        await SetupAsync(BranchSettings.Default with { LoyaltyEarnPer = 10m });
        var (product, _, box) = await ProductAsync("W3-ISO");
        var customer = await CustomerAsync("عميل عزل", "01055500006");
        await SendAsync(HttpMethod.Put, $"/api/customers/{customer.Id}/refills", new SaveRefillsRequest([new SaveRefillLine(product.Id, box, 1, 30, null, null)]));
        await SellAsync(Sale(product.Id, box, 1, 100m, PaymentMethods.OnDelivery, customer.Id)
            with { Delivery = new CreateSaleDeliveryRequest(null, "01055500006", "عنوان", 0m), InvoiceDiscountAmount = 0m });
        await SendAsync(HttpMethod.Post, $"/api/customers/{customer.Id}/loyalty", new AdjustLoyaltyRequest(1, "اختبار"));

        foreach (bool own in new[] { true, false })
        {
            await using var scope = factory.Services.CreateAsyncScope();
            using var _ = TenantScope.Begin(own ? _branchTenant() : Guid.NewGuid());
            Assert.Equal(own, await scope.ServiceProvider.GetRequiredService<SalesDbContext>().DeliveryOrders.AnyAsync(Ct));
            var customers = scope.ServiceProvider.GetRequiredService<CustomersDbContext>();
            Assert.Equal(own, await customers.LoyaltyLedger.AnyAsync(Ct));
            Assert.Equal(own, await customers.Refills.AnyAsync(Ct));
            Assert.Equal(own, await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().ActivityLog.AnyAsync(Ct));
        }

        Guid _branchTenant()
        {
            using var scope = factory.Services.CreateScope();
            return scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Branches.IgnoreQueryFilters().First(b => b.Id == _branch.Id).TenantId;
        }
    }

    [Fact]
    public async Task The_new_screens_open()
    {
        await SetupAsync(BranchSettings.Default with { ReturnDays = 14, LoyaltyEarnPer = 10m, LoyaltyPointValue = 0.5m, DeliveryFee = 15m });
        var (product, _, box) = await ProductAsync("W3-UI");
        var customer = await CustomerAsync("عميل شاشات", "01055500007");
        var sale = await SellAsync(Sale(product.Id, box, 1, 100m, PaymentMethods.OnDelivery, customer.Id)
            with { Delivery = new CreateSaleDeliveryRequest("عميل شاشات", "01055500007", "عنوان الشاشات", 15m) });
        await SendAsync(HttpMethod.Put, $"/api/customers/{customer.Id}/refills", new SaveRefillsRequest([new SaveRefillLine(product.Id, box, 1, 30, Today, null)]));

        string login = await _web.GetStringAsync("/account/login", Ct);
        await _web.PostAsync("/account/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["TenantCode"] = MedixApiFactory.SeedTenant,
            ["UserName"] = MedixApiFactory.SeedUser,
            ["Password"] = MedixApiFactory.SeedPassword,
            ["__RequestVerificationToken"] = TokenPattern().Match(login).Groups[1].Value,
        }), Ct);

        foreach (var (url, expected) in new[]
                 {
                     ("/", "/Sales/Deliveries"),
                     ("/Sales/Pos", "approval.js"),
                     ("/Sales/Deliveries", "عنوان الشاشات"),
                     ("/Sales/Deliveries?closed=true", "dir=\"rtl\""),
                     ("/Sales/Refills", "عميل شاشات"),
                     ($"/Sales/Refills/Edit/{customer.Id}", product.Id.ToString()),
                     ($"/Sales/Returns/Create?invoiceId={sale.Id}", "approval.js"),
                     ($"/Sales/Invoices/Details/{sale.Id}", sale.Number),
                     ($"/Sales/Pos/Receipt/{sale.Id}", "عنوان الشاشات"),
                     ($"/Customers/Customers/Loyalty/{customer.Id}", "عميل شاشات"),
                     ("/Reports/Reports/Activity", "dir=\"rtl\""),
                     ("/account/pin", "dir=\"rtl\""),
                     ($"/Identity/Branches/Edit/{_branch.Id}", "LoyaltyEarnPer"),
                 })
        {
            var response = await _web.GetAsync(url, Ct);
            string html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct));
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode}");
            Assert.True(html.Contains(expected), $"{url}: '{expected}' not found");
            Assert.DoesNotContain("name=\"Password\"", html);
        }
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();
}
