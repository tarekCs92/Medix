using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Customers.Features;
using Medix.Modules.Identity.Features;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Inventory.Infrastructure;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Features;
using Medix.Modules.Sales.Domain;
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

public partial class CustomersAndReturnsTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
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
    public async Task Customers_credit_sales_sales_returns_purchase_returns_and_isolation_work_end_to_end()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await LoginAsAsync(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);
        string token = owner.AccessToken;

        // 1. Seed a product with Box (10) / Strip (1) and stock of 30 strips @ 100/box.
        var prod = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/catalog/products", token, new CreateProductRequest(
                "RET-01", "صنف مرتجعات", "Returns Product", "ActiveR", null, null,
                ProductTypes.Drug, false, true, 0m, 5, 10, 10, true,
                [new ProductUnitInput("علبة", 10, false), new ProductUnitInput("شريط", 1, true)],
                [])),
            ct)).Content.ReadFromJsonAsync<ProductDetailDto>(ct);
        var stripUnit = prod!.Units.First(u => u.IsBase);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using (var ms = new MemoryStream())
        {
            ms.SaveAs(new[]
            {
                new
                {
                    product_code = prod.Code,
                    batch_no = "RET-B1",
                    expiry_date = today.AddDays(180).ToString("yyyy-MM-dd"),
                    qty_packs = 3,
                    qty_base = 30,
                    sell_price = 100m,
                    unit_cost_base = 7m,
                },
            }, excelType: ExcelType.XLSX);

            using var form = new MultipartFormDataContent();
            var content = new ByteArrayContent(ms.ToArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
            form.Add(content, "file", "ret-opening.xlsx");

            var impReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/opening-stock/import") { Content = form };
            impReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(impReq, ct)).StatusCode);
        }

        var batch = (await (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/inventory/stock?search={prod.Code}", token), ct))
            .Content.ReadFromJsonAsync<PagedResult<StockBatchItemDto>>(ct))!.Items.First();

        // 2. Create two customers: credit allowed (limit 100, opening 20) & cash-only.
        var creditCust = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/customers", token, new CreateCustomerRequest(
                "CUST-1", "عميل آجل", "01011112222", null, "القاهرة", true, 100m, 20m, null)),
            ct)).Content.ReadFromJsonAsync<CustomerDto>(ct);
        Assert.Equal(20m, creditCust!.Balance);

        var cashCust = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/customers", token, new CreateCustomerRequest(
                "CUST-2", "عميل نقدي", "01033334444", null, null, false, null, 0m, null)),
            ct)).Content.ReadFromJsonAsync<CustomerDto>(ct);

        // 3. Open shift (openingCash = 200).
        var shift = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/treasury/shifts/open", token, new OpenShiftRequest(null, 200m, "POS-S6", null)),
            ct)).Content.ReadFromJsonAsync<ShiftSummaryDto>(ct);

        // 4. Credit sale exceeding limit (20 + 90 = 110 > 100) fails cleanly & rolls back!
        var overLimitRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", token, new CreateSaleRequest(
                null, creditCust.Id, 0m, 0m, null, null,
                [new CreateSaleLineRequest(prod.Id, stripUnit.Id, 9)],
                [new CreateSalePaymentRequest(PaymentMethods.Credit, 90m)])),
            ct);
        Assert.Equal(HttpStatusCode.Conflict, overLimitRes.StatusCode);

        // Cash-only customer rejected on credit sale.
        var noCreditRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", token, new CreateSaleRequest(
                null, cashCust!.Id, 0m, 0m, null, null,
                [new CreateSaleLineRequest(prod.Id, stripUnit.Id, 1)],
                [new CreateSalePaymentRequest(PaymentMethods.Credit, 10m)])),
            ct);
        Assert.Equal(HttpStatusCode.Forbidden, noCreditRes.StatusCode);

        // Valid credit sale: 6 strips = 60.00 (balance becomes 20 + 60 = 80 <= 100; stock 30 -> 24).
        var saleRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/invoices", token, new CreateSaleRequest(
                null, creditCust.Id, 0m, 0m, "credit ok", null,
                [new CreateSaleLineRequest(prod.Id, stripUnit.Id, 6)],
                [new CreateSalePaymentRequest(PaymentMethods.Credit, 60m)])),
            ct);
        Assert.Equal(HttpStatusCode.OK, saleRes.StatusCode);
        var sale = (await saleRes.Content.ReadFromJsonAsync<SaleInvoiceDetailDto>(ct))!;
        var origLine = Assert.Single(sale.Lines);

        // 5. Collect customer payment of 30 cash (balance 80 -> 50; shift cash +30).
        var payRes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/customers/payments", token,
                new CreateCustomerPaymentRequest(null, creditCust.Id, 30m, CustomerPaymentMethods.Cash, "دفعة")),
            ct);
        Assert.Equal(HttpStatusCode.OK, payRes.StatusCode);
        var payment = (await payRes.Content.ReadFromJsonAsync<CustomerPaymentDto>(ct))!;
        Assert.StartsWith("B01-CP", payment.Number);

        // 6. Sales return (partial, restock=true, refund credit): 2 strips = 20.00 (stock 24 -> 26; balance 50 -> 30).
        var ret1Res = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/returns", token, new CreateSalesReturnRequest(
                null, sale.Id, creditCust.Id, SalesRefundMethods.Credit, "مرتجع سليم",
                [new CreateSalesReturnLineRequest(origLine.Id, null, null, 2m, null, Restock: true)])),
            ct);
        Assert.Equal(HttpStatusCode.OK, ret1Res.StatusCode);
        var ret1 = (await ret1Res.Content.ReadFromJsonAsync<SalesReturnDetailDto>(ct))!;
        Assert.StartsWith("B01-R", ret1.Number);

        // 7. The invoice was sold on credit and the customer still owes 30: paying 30 out of the drawer is refused.
        var cashOnCredit = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/returns", token, new CreateSalesReturnRequest(
                null, sale.Id, creditCust.Id, SalesRefundMethods.Cash, "تالف",
                [new CreateSalesReturnLineRequest(origLine.Id, null, null, 3m, null, Restock: false)])),
            ct);
        Assert.Equal(HttpStatusCode.Conflict, cashOnCredit.StatusCode);

        // Same return (damaged, not restocked) on the customer account: 3 strips = 30.00 (stock stays 26; balance 30 -> 0).
        var ret2Res = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/returns", token, new CreateSalesReturnRequest(
                null, sale.Id, creditCust.Id, SalesRefundMethods.Credit, "تالف",
                [new CreateSalesReturnLineRequest(origLine.Id, null, null, 3m, null, Restock: false)])),
            ct);
        Assert.Equal(HttpStatusCode.OK, ret2Res.StatusCode);

        // Over-return rejected (only 1 remaining).
        var overRet = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/returns", token, new CreateSalesReturnRequest(
                null, sale.Id, creditCust.Id, SalesRefundMethods.Cash, null,
                [new CreateSalesReturnLineRequest(origLine.Id, null, null, 2m, null, Restock: true)])),
            ct);
        Assert.Equal(HttpStatusCode.Conflict, overRet.StatusCode);

        // Statement check: opening +20, sale +60, payment -30, returns -20 and -30 = 0.00.
        var stmt = await (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/customers/{creditCust.Id}/statement", token), ct))
            .Content.ReadFromJsonAsync<CustomerStatementDto>(ct);
        Assert.Equal(0m, stmt!.Customer.Balance);

        // 8. No-invoice sales return: 403 for cashier without sales.return_no_invoice, 200 for owner.
        var cashierRole = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/roles", token,
                new CreateRoleRequest("NoInvRetCashier", null, [Permissions.SalesSell, Permissions.SalesReturn, Permissions.TreasuryShift])),
            ct)).Content.ReadFromJsonAsync<RoleDto>(ct);
        await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/users", token,
                new CreateUserRequest("ret_cashier", "كاشير مرتجع", null, "Ret@12345", false, null, [cashierRole!.Id], [])),
            ct);
        var cashierLogin = await LoginAsAsync(MedixApiFactory.SeedTenant, "ret_cashier", "Ret@12345");
        await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/treasury/shifts/open", cashierLogin.AccessToken, new OpenShiftRequest(null, 0m, "POS-R", null)),
            ct);

        var forbiddenNoInv = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/returns", cashierLogin.AccessToken, new CreateSalesReturnRequest(
                null, null, null, SalesRefundMethods.Cash, "بدون فاتورة",
                [new CreateSalesReturnLineRequest(null, prod.Id, stripUnit.Id, 1m, 10m, Restock: true)])),
            ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenNoInv.StatusCode);

        var ownerNoInv = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/sales/returns", token, new CreateSalesReturnRequest(
                null, null, null, SalesRefundMethods.Cash, "مرتجع مدير",
                [new CreateSalesReturnLineRequest(null, prod.Id, stripUnit.Id, 1m, 10m, Restock: true)])),
            ct);
        Assert.Equal(HttpStatusCode.OK, ownerNoInv.StatusCode); // stock 26 -> 27; shift cash -10

        // 9. Purchase return: supplier with opening 500 -> credit_note return 4 strips @ 7 = 28 (balance 472, stock 27 -> 23) + cash return 2 strips @ 7 = 14 (stock 23 -> 21, shift cash +14).
        var supplier = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/suppliers", token,
                new CreateSupplierRequest("موزع المرتجع", "01055556666", null, null, null, 30, null, 500m)),
            ct)).Content.ReadFromJsonAsync<SupplierDto>(ct);

        var prCreditDraft = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/returns", token, new CreatePurchaseReturnRequest(
                null, supplier!.Id, null, today, PurchaseReturnSettlement.CreditNote, "منتهي القرب",
                [new PurchaseReturnLineInput(prod.Id, batch.BatchId, stripUnit.Id, 4m, 7m, "near expiry")])),
            ct)).Content.ReadFromJsonAsync<PurchaseReturnDetailDto>(ct);
        var prCreditPosted = await (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/purchasing/returns/{prCreditDraft!.Id}/post", token), ct))
            .Content.ReadFromJsonAsync<PurchaseReturnDetailDto>(ct);
        Assert.Equal(PurchaseReturnStatus.Posted, prCreditPosted!.Status);
        Assert.StartsWith("B01-PR", prCreditPosted.Number);

        // Cannot cancel posted purchase return.
        Assert.Equal(HttpStatusCode.Conflict, (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/purchasing/returns/{prCreditPosted.Id}/cancel", token), ct)).StatusCode);

        var prCashDraft = await (await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/purchasing/returns", token, new CreatePurchaseReturnRequest(
                null, supplier.Id, null, today, PurchaseReturnSettlement.Cash, "كاش",
                [new PurchaseReturnLineInput(prod.Id, batch.BatchId, stripUnit.Id, 2m, 7m, null)])),
            ct)).Content.ReadFromJsonAsync<PurchaseReturnDetailDto>(ct);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(
            Authed(HttpMethod.Post, $"/api/purchasing/returns/{prCashDraft!.Id}/post", token), ct)).StatusCode);

        var supStmt = await (await _client.SendAsync(
            Authed(HttpMethod.Get, $"/api/purchasing/suppliers/{supplier.Id}/statement", token), ct))
            .Content.ReadFromJsonAsync<SupplierStatementDto>(ct);
        Assert.Equal(472m, supStmt!.Supplier.Balance);

        // Verify final stock balance (21) and shift cash net (+30 payment - 10 ownerNoInv + 14 prCash = +34).
        using (var scope = factory.Services.CreateScope())
        {
            var invDb = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var trDb = scope.ServiceProvider.GetRequiredService<TreasuryDbContext>();
            using (TenantScope.Begin(owner.User.TenantId))
            {
                var bal = await invDb.StockBalances.AsNoTracking().FirstAsync(b => b.BatchId == batch.BatchId, ct);
                Assert.Equal(21, bal.QtyBase);

                decimal shiftCash = await trDb.CashMovements.AsNoTracking()
                    .Where(m => m.ShiftId == shift!.Id && m.Method == PaymentMethods.Cash)
                    .SumAsync(m => m.Amount, ct);
                Assert.Equal(34m, shiftCash);
            }
        }

        // 10. Cross-tenant isolation.
        await factory.CreateUserAsync("s6-tenant-b", "ownerb", "Pass@B123", isOwner: true);
        var loginB = await LoginAsAsync("s6-tenant-b", "ownerb", "Pass@B123");

        var custB = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/customers", loginB.AccessToken), ct))
            .Content.ReadFromJsonAsync<List<CustomerDto>>(ct);
        Assert.DoesNotContain(custB!, c => c.Id == creditCust.Id);

        var salesRetB = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/sales/returns", loginB.AccessToken), ct))
            .Content.ReadFromJsonAsync<PagedResult<SalesReturnListItemDto>>(ct);
        Assert.DoesNotContain(salesRetB!.Items, r => r.Id == ret1.Id);

        var prRetB = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/purchasing/returns", loginB.AccessToken), ct))
            .Content.ReadFromJsonAsync<PagedResult<PurchaseReturnListItemDto>>(ct);
        Assert.DoesNotContain(prRetB!.Items, r => r.Id == prCreditPosted.Id);

        // 11. Razor UI smoke test (Arabic RTL, zero CDN / https://).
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
            "/Customers/Customers",
            "/Customers/Customers/Payments",
            "/Sales/Returns",
            $"/Sales/Returns/Create?invoiceId={sale.Id}",
            "/Purchasing/Returns",
            "/Purchasing/Returns/Create",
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
