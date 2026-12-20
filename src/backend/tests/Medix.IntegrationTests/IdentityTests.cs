using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Identity.Features;
using Medix.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.IntegrationTests;

public class IdentityTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private Task<HttpResponseMessage> Login(string? tenant, string user, string password) =>
        _client.PostAsJsonAsync("/api/identity/login", new LoginRequest(tenant, user, password), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Seeded_owner_can_log_in_and_read_profile()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await Login(MedixApiFactory.SeedTenant.ToUpperInvariant(), " OWNER ", MedixApiFactory.SeedPassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(ct);
        Assert.NotNull(login);
        Assert.True(login.User.IsOwner);
        Assert.Equal(MedixApiFactory.SeedTenant, login.User.TenantCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/identity/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        var me = await _client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var profile = await me.Content.ReadFromJsonAsync<UserProfile>(ct);
        Assert.Equal(login.User.Id, profile!.Id);
    }

    [Fact]
    public async Task Wrong_password_is_rejected()
    {
        var response = await Login(MedixApiFactory.SeedTenant, MedixApiFactory.SeedUser, "not-the-password");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Cloud_login_without_pharmacy_code_is_rejected()
    {
        var response = await Login(null, MedixApiFactory.SeedUser, MedixApiFactory.SeedPassword);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Empty_fields_return_validation_problem()
    {
        var response = await Login(MedixApiFactory.SeedTenant, "", "");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Me_requires_a_token()
    {
        var response = await _client.GetAsync("/api/identity/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Account_locks_after_repeated_wrong_passwords()
    {
        await factory.CreateUserAsync("lockout", "cashier", "Right@Pass1");

        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login("lockout", "cashier", "wrong")).StatusCode);
        }

        // Even the right password is refused while locked out.
        Assert.Equal(HttpStatusCode.Forbidden, (await Login("lockout", "cashier", "Right@Pass1")).StatusCode);
    }

    [Fact]
    public async Task Same_user_name_in_two_pharmacies_stays_isolated()
    {
        var ct = TestContext.Current.CancellationToken;
        var (tenantA, userA) = await factory.CreateUserAsync("iso-a", "pharmacist", "Pass@A1234");
        var (tenantB, userB) = await factory.CreateUserAsync("iso-b", "pharmacist", "Pass@B1234");

        var loginA = await (await Login("iso-a", "pharmacist", "Pass@A1234")).Content.ReadFromJsonAsync<LoginResponse>(ct);
        var loginB = await (await Login("iso-b", "pharmacist", "Pass@B1234")).Content.ReadFromJsonAsync<LoginResponse>(ct);

        Assert.Equal(userA, loginA!.User.Id);
        Assert.Equal(tenantA, loginA.User.TenantId);
        Assert.Equal(userB, loginB!.User.Id);
        Assert.Equal(tenantB, loginB.User.TenantId);

        // A's password does not open B's account.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("iso-b", "pharmacist", "Pass@A1234")).StatusCode);
    }

    [Fact]
    public async Task Global_query_filter_only_returns_the_current_tenants_rows()
    {
        var ct = TestContext.Current.CancellationToken;
        var (tenantA, userA) = await factory.CreateUserAsync("filter-a", "staff", "Pass@1234");
        var (_, userB) = await factory.CreateUserAsync("filter-b", "staff", "Pass@1234");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        // No tenant in context => nothing is visible.
        Assert.Empty(await db.Users.ToListAsync(ct));

        using (TenantScope.Begin(tenantA))
        {
            var ids = await db.Users.Select(u => u.Id).ToListAsync(ct);
            Assert.Contains(userA, ids);
            Assert.DoesNotContain(userB, ids);
        }
    }
}
