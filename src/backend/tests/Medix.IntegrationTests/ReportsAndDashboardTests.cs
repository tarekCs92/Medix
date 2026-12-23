using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Identity.Features;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Features;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Features;
using Medix.Modules.Treasury.Domain;
using Medix.Modules.Treasury.Features;
using Medix.SharedKernel;
using Medix.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Medix.IntegrationTests;

public partial class ReportsAndDashboardTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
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
    public async Task S7_reports_treasury_reconciliation_permissions_isolation_and_razor_ui()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await LoginAsAsync(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);
        string token = owner.AccessToken;

        // 1. Open shift with 500 EGP opening cash.
        var shiftRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/treasury/shifts/open", token,
                new OpenShiftRequest(null, 500m, "RPT-POS", "S7 shift")),
            ct);
        Assert.Equal(HttpStatusCode.OK, shiftRes.StatusCode);
        var shift = (await shiftRes.Content.ReadFromJsonAsync<ShiftSummaryDto>(ct))!;

        // 2. Create supplier and product (pack=10, base=1).
        var supRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/suppliers", token,
                new CreateSupplierRequest("موزع تقارير S7", "01012345678", "القاهرة", null, null, 30, null, 0m)),
            ct);
        Assert.Equal(HttpStatusCode.OK, supRes.StatusCode);
        var supplier = (await supRes.Content.ReadFromJsonAsync<SupplierDto>(ct))!;

        var prodRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", token, new CreateProductRequest(
                "RPT-01", "دواء تقارير", "Report Drug", "TestActive", "Lab", null,
                ProductTypes.Drug, false, true, 0m, 0, 10, 10, true,
                [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)],
                [])),
            ct);
        Assert.Equal(HttpStatusCode.OK, prodRes.StatusCode);
        var product = (await prodRes.Content.ReadFromJsonAsync<ProductDetailDto>(ct))!;
        var packUnit = product.Units.First(u => u.Factor == 10);

        // 3. Purchase 10 packs (100 base) @ 100/pack (= cost 10.00/base), pay 300 cash on invoice.
        var expiry = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(12));
        var draft = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/invoices", token, new SavePurchaseInvoiceRequest(
                null, supplier.Id, "RPT-PINV-1", DateOnly.FromDateTime(DateTime.UtcNow), null,
                PurchasePaymentType.Credit, 0m, 300m, null,
                [new PurchaseInvoiceLineInput(product.Id, packUnit.Id, 10, 0, 100m, 0m, 0m, 0m, "RPT-LOT", expiry, 150m)])),
            ct)).Content.ReadFromJsonAsync<PurchaseInvoiceDetailDto>(ct);

        var postRes = await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/purchasing/invoices/{draft!.Id}/post", token), ct);
        Assert.Equal(HttpStatusCode.OK, postRes.StatusCode);

        // Pay supplier 200 cash -> must also deduct from open shift.
        var supPayRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/payments", token,
                new CreateSupplierPaymentRequest(null, supplier.Id, 200m, SupplierPaymentMethod.Cash, "SP-RPT", "دفعة كاش")),
            ct);
        Assert.Equal(HttpStatusCode.OK, supPayRes.StatusCode);

        // 4. Record manual cash movements: expense 50 (-50) and income 25 (+25).
        var expRes = await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/treasury/shifts/{shift.Id}/movements", token,
                new RecordManualCashMovementRequest(CashMovementTypes.Expense, 50m, "كهرباء")),
            ct);
        Assert.Equal(HttpStatusCode.OK, expRes.StatusCode);
        var incRes = await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/treasury/shifts/{shift.Id}/movements", token,
                new RecordManualCashMovementRequest(CashMovementTypes.Income, 25m, "فائض قديم")),
            ct);
        Assert.Equal(HttpStatusCode.OK, incRes.StatusCode);

        // 5. Sell 4 packs (40 base) @ 150/pack = 600 revenue, COGS 400.
        var saleRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", token, new CreateSaleRequest(
                null, null, 0m, 0m, "بيع تقارير", null,
                [new CreateSaleLineRequest(product.Id, packUnit.Id, 4)],
                [new CreateSalePaymentRequest(PaymentMethods.Cash, 600m)])),
            ct);
        Assert.Equal(HttpStatusCode.OK, saleRes.StatusCode);
        var sale = (await saleRes.Content.ReadFromJsonAsync<SaleInvoiceDetailDto>(ct))!;

        // 6. Return 1 pack restocked (150 rev, -100 COGS) + 1 pack damaged (150 rev, 0 COGS reduction).
        var retRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/returns", token, new CreateSalesReturnRequest(
                null, sale.Id, null, SalesRefundMethods.Cash, "مرتجع اختبار",
                [
                    new CreateSalesReturnLineRequest(sale.Lines[0].Id, product.Id, packUnit.Id, 1, 150m, true),
                    new CreateSalesReturnLineRequest(sale.Lines[0].Id, product.Id, packUnit.Id, 1, 150m, false),
                ])),
            ct);
        Assert.Equal(HttpStatusCode.OK, retRes.StatusCode);

        // Verify treasury movements include purchase_cash (-300), supplier_payment (-200), expense (-50), income (+25), sale (+600), sale_return (-300).
        var shiftDetails = await (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/treasury/shifts/{shift.Id}", token), ct))
            .Content.ReadFromJsonAsync<ShiftDetailDto>(ct);
        Assert.Contains(shiftDetails!.Movements, m => m.Type == CashMovementTypes.PurchaseCash && m.Amount == -300m);
        Assert.Contains(shiftDetails.Movements, m => m.Type == CashMovementTypes.SupplierPayment && m.Amount == -200m);
        Assert.Contains(shiftDetails.Movements, m => m.Type == CashMovementTypes.Expense && m.Amount == -50m);
        Assert.Contains(shiftDetails.Movements, m => m.Type == CashMovementTypes.Income && m.Amount == 25m);

        // Expected cash = 500 + (-300 - 200 - 50 + 25 + 600 - 300) = 275.00
        decimal expectedCash = 275m;
        var closeRes = await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/treasury/shifts/{shift.Id}/close", token,
                new CloseShiftRequest(expectedCash - 10m, "عجز تجريبي")),
            ct);
        Assert.Equal(HttpStatusCode.OK, closeRes.StatusCode);
        var closedShift = (await closeRes.Content.ReadFromJsonAsync<ShiftSummaryDto>(ct))!;
        Assert.Equal(expectedCash, closedShift.ExpectedCash);
        Assert.Equal(-10m, closedShift.Difference);

        // 7. Sales & Profit report assertions.
        var sp = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/reports/sales-profit", token), ct))
            .Content.ReadFromJsonAsync<SalesProfitReportDto>(ct);
        Assert.True(sp!.IncludesProfit);
        Assert.Equal(600m, sp.GrossSales);
        Assert.Equal(300m, sp.SalesReturns);
        Assert.Equal(300m, sp.NetSales);
        Assert.Equal(300m, sp.NetCogs);      // 400 sold - 100 restocked return (damaged excluded)
        Assert.Equal(0m, sp.GrossProfit);    // 300 net sales - 300 net COGS

        // 8. Top Products report assertions.
        var top = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/reports/top-products?sortBy=revenue", token), ct))
            .Content.ReadFromJsonAsync<TopSellingProductsReportDto>(ct);
        Assert.True(top!.IncludesProfit);
        var topItem = Assert.Single(top.Items, i => i.ProductId == product.Id);
        Assert.Equal(20, topItem.NetQtyBase);
        Assert.Equal(300m, topItem.NetRevenue);

        // 9. Shifts report assertions.
        var shiftsRpt = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/reports/shifts", token), ct))
            .Content.ReadFromJsonAsync<ShiftsReportDto>(ct);
        var shiftRow = Assert.Single(shiftsRpt!.Shifts, s => s.Id == shift.Id);
        Assert.Equal(-10m, shiftRow.Difference);
        Assert.NotEmpty(shiftsRpt.BreakdownByType);

        // 10. Balances report assertions (supplier owes 1000 - 300 - 200 = 500).
        var balRpt = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/reports/balances", token), ct))
            .Content.ReadFromJsonAsync<BalancesReportDto>(ct);
        Assert.Contains(balRpt!.Suppliers, s => s.Id == supplier.Id && s.Balance == 500m);

        // 11. Permission enforcement: user with ONLY reports.view (no reports.profit, no treasury.view_all_shifts).
        var roles = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/roles", token), ct))
            .Content.ReadFromJsonAsync<List<RoleDto>>(ct);
        var viewOnlyRole = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/roles", token,
                new CreateRoleRequest("عرض التقارير فقط", null, [Permissions.ReportsView])),
            ct)).Content.ReadFromJsonAsync<RoleDto>(ct);
        Assert.NotNull(roles);

        var branchId = (await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/branches", token), ct))
            .Content.ReadFromJsonAsync<List<BranchDto>>(ct))![0].Id;

        var viewerUserRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/users", token,
                new CreateUserRequest("rptviewer", "مراقب تقارير", null, "View@1234", false, branchId, [viewOnlyRole!.Id], [branchId])),
            ct);
        Assert.Equal(HttpStatusCode.OK, viewerUserRes.StatusCode);

        var viewerLogin = await LoginAsAsync(MedixApiFactory.SeedTenant, "rptviewer", "View@1234");
        var spViewer = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/reports/sales-profit", viewerLogin.AccessToken), ct))
            .Content.ReadFromJsonAsync<SalesProfitReportDto>(ct);
        Assert.False(spViewer!.IncludesProfit);
        Assert.Null(spViewer.NetCogs);
        Assert.Null(spViewer.GrossProfit);
        Assert.Null(spViewer.MarginPct);

        var topViewer = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/reports/top-products?sortBy=profit", viewerLogin.AccessToken), ct))
            .Content.ReadFromJsonAsync<TopSellingProductsReportDto>(ct);
        Assert.False(topViewer!.IncludesProfit);
        Assert.All(topViewer.Items, i => Assert.Null(i.GrossProfit));

        var shiftsViewer = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/reports/shifts", viewerLogin.AccessToken), ct))
            .Content.ReadFromJsonAsync<ShiftsReportDto>(ct);
        Assert.DoesNotContain(shiftsViewer!.Shifts, s => s.Id == shift.Id);

        // 12. Cross-tenant isolation: Tenant B sees none of Tenant A's data.
        await factory.CreateUserAsync("rpt-tenant-b", "ownerb", "Pass@B123", isOwner: true);
        var loginB = await LoginAsAsync("rpt-tenant-b", "ownerb", "Pass@B123");
        var spB = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/reports/sales-profit", loginB.AccessToken), ct))
            .Content.ReadFromJsonAsync<SalesProfitReportDto>(ct);
        Assert.Equal(0m, spB!.GrossSales);
        var shiftsB = await (await _client.SendAsync(
            Authed(HttpMethod.Get, "/api/reports/shifts", loginB.AccessToken), ct))
            .Content.ReadFromJsonAsync<ShiftsReportDto>(ct);
        Assert.Empty(shiftsB!.Shifts);

        // 13. Razor UI smoke tests (Arabic RTL, zero CDN / https://).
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

        foreach (string url in new[]
        {
            "/",
            "/Reports/Reports",
            "/Reports/Reports/TopProducts",
            "/Reports/Reports/Shifts",
            "/Reports/Reports/Inventory",
            "/Reports/Reports/Balances",
            $"/Treasury/Shifts/Details/{shift.Id}",
        })
        {
            var pageRes = await browser.GetAsync(url, ct);
            Assert.Equal(HttpStatusCode.OK, pageRes.StatusCode);
            string html = await pageRes.Content.ReadAsStringAsync(ct);
            Assert.Contains("dir=\"rtl\"", html);
            Assert.DoesNotContain("cdn.", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);
        }
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenInput();
}
