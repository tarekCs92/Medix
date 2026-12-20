using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Identity.Features;
using Medix.Modules.Identity.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.IntegrationTests;

public class TenantIsolationTests(MedixApiFactory factory) : IClassFixture<MedixApiFactory>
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
    public async Task Tenants_cannot_read_modify_or_assign_each_others_branches_roles_or_users()
    {
        var ct = TestContext.Current.CancellationToken;
        var (tenantA, _) = await factory.CreateUserAsync("ti-a", "ownera", "Pass@A123", isOwner: true);
        var (tenantB, _) = await factory.CreateUserAsync("ti-b", "ownerb", "Pass@B123", isOwner: true);

        var loginA = await LoginAsAsync("ti-a", "ownera", "Pass@A123");
        var loginB = await LoginAsAsync("ti-b", "ownerb", "Pass@B123");

        // Tenant A creates a branch and a custom role.
        var branchARes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/branches", loginA.AccessToken,
                new CreateBranchRequest("B10", "فرع أ", null, null, null, null)),
            ct);
        Assert.Equal(HttpStatusCode.OK, branchARes.StatusCode);
        var branchA = (await branchARes.Content.ReadFromJsonAsync<BranchDto>(ct))!;

        var roleARes = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/roles", loginA.AccessToken,
                new CreateRoleRequest("A-Only-Role", null, [Permissions.CatalogView])),
            ct);
        Assert.Equal(HttpStatusCode.OK, roleARes.StatusCode);
        var roleA = (await roleARes.Content.ReadFromJsonAsync<RoleDto>(ct))!;

        // Tenant B cannot see A's branch or role in lists.
        var branchesB = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/branches", loginB.AccessToken), ct))
            .Content.ReadFromJsonAsync<List<BranchDto>>(ct);
        Assert.DoesNotContain(branchesB!, b => b.Id == branchA.Id);

        var rolesB = await (await _client.SendAsync(Authed(HttpMethod.Get, "/api/identity/roles", loginB.AccessToken), ct))
            .Content.ReadFromJsonAsync<List<RoleDto>>(ct);
        Assert.DoesNotContain(rolesB!, r => r.Id == roleA.Id);
        // System templates are visible to both tenants.
        Assert.Contains(rolesB!, r => r.IsSystem && r.Name == "Cashier");

        // Tenant B gets 404 when accessing A's branch/role directly.
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(Authed(HttpMethod.Get, $"/api/identity/branches/{branchA.Id}", loginB.AccessToken), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(Authed(HttpMethod.Put, $"/api/identity/branches/{branchA.Id}", loginB.AccessToken,
            new UpdateBranchRequest("hacked", null, null, null, null, "edge", false, true, null)), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(Authed(HttpMethod.Get, $"/api/identity/roles/{roleA.Id}", loginB.AccessToken), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(Authed(HttpMethod.Delete, $"/api/identity/roles/{roleA.Id}", loginB.AccessToken), ct)).StatusCode);

        // Tenant B cannot assign A's role or branch to a new user in B.
        var badRoleUser = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/users", loginB.AccessToken,
                new CreateUserRequest("badrole", "Bad", null, "Pass@1234", false, null, [roleA.Id], [])),
            ct);
        Assert.Equal(HttpStatusCode.BadRequest, badRoleUser.StatusCode);

        var badBranchUser = await _client.SendAsync(
            Authed(HttpMethod.Post, "/api/identity/users", loginB.AccessToken,
                new CreateUserRequest("badbranch", "Bad", null, "Pass@1234", false, branchA.Id, [], [branchA.Id])),
            ct);
        Assert.Equal(HttpStatusCode.BadRequest, badBranchUser.StatusCode);

        // Verify DbContext global query filters return zero rows without a tenant and isolate A vs B.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        Assert.Empty(await db.Branches.ToListAsync(ct));
        Assert.Empty(await db.Roles.ToListAsync(ct));

        using (TenantScope.Begin(tenantA))
        {
            Assert.Contains(await db.Branches.Select(b => b.Id).ToListAsync(ct), id => id == branchA.Id);
            Assert.Contains(await db.Roles.Select(r => r.Id).ToListAsync(ct), id => id == roleA.Id);
        }

        using (TenantScope.Begin(tenantB))
        {
            Assert.DoesNotContain(await db.Branches.Select(b => b.Id).ToListAsync(ct), id => id == branchA.Id);
            Assert.DoesNotContain(await db.Roles.Select(r => r.Id).ToListAsync(ct), id => id == roleA.Id);
        }
    }
}
