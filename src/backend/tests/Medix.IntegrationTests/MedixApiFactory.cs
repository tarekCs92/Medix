using Medix.Infrastructure.Tenancy;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Platform.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.IntegrationTests;

/// <summary>
/// Runs the real API against a fresh SQL Server database (created by migrations, dropped at the end).
/// Server: env MEDIX_TEST_SQL (CI uses a SQL Server container), else the local default instance.
/// </summary>
public sealed class MedixApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string SeedTenant = "alpha";
    public const string SeedUser = "owner";
    public const string SeedPassword = "Test@Pass123";
    public const string SeedPlatformAdmin = "sysadmin";
    public const string SeedPlatformAdminPassword = "Admin@Pass123";

    private static readonly string ServerConnection =
        Environment.GetEnvironmentVariable("MEDIX_TEST_SQL")
        ?? "Server=.;Trusted_Connection=True;TrustServerCertificate=True";

    private readonly string _databaseName = $"MedixTest_{Guid.NewGuid():N}";
    private AppMode _mode = AppMode.Cloud;
    private Guid? _edgeTenantId;

    public MedixApiFactory() { }

    public static MedixApiFactory CreateEdge(Guid edgeTenantId) =>
        new() { _mode = AppMode.Edge, _edgeTenantId = edgeTenantId };

    private string ConnectionString =>
        new SqlConnectionStringBuilder(ServerConnection) { InitialCatalog = _databaseName }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Medix:Mode", _mode.ToString());
        if (_edgeTenantId is { } tid)
        {
            builder.UseSetting("Medix:EdgeTenantId", tid.ToString());
        }

        builder.UseSetting("ConnectionStrings:Medix", ConnectionString);
        builder.UseSetting("Jwt:SigningKey", "integration-test-signing-key-0123456789abcdef");
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Seed:Enabled", "true");
        builder.UseSetting("Seed:TenantSlug", SeedTenant);
        builder.UseSetting("Seed:TenantNameAr", "صيدلية ألفا");
        builder.UseSetting("Seed:AdminUserName", SeedUser);
        builder.UseSetting("Seed:AdminPassword", SeedPassword);
        builder.UseSetting("Seed:PlatformAdminUserName", SeedPlatformAdmin);
        builder.UseSetting("Seed:PlatformAdminPassword", SeedPlatformAdminPassword);
    }

    public ValueTask InitializeAsync()
    {
        _ = Server; // starts the host: runs migrations and seeders
        return ValueTask.CompletedTask;
    }

    /// <summary>Creates a tenant (or reuses it) and a user in it, straight through the module DbContexts.</summary>
    public async Task<(Guid TenantId, Guid UserId)> CreateUserAsync(
        string tenantSlug,
        string userName,
        string password,
        bool isOwner = false)
    {
        using var scope = Services.CreateScope();
        var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();

        var tenant = platform.Tenants.FirstOrDefault(t => t.Slug == tenantSlug);
        if (tenant is null)
        {
            tenant = new Tenant { Slug = tenantSlug, NameAr = $"صيدلية {tenantSlug}" };
            platform.Tenants.Add(tenant);
            await platform.SaveChangesAsync();
        }

        using var tenantScope = TenantScope.Begin(tenant.Id);
        var user = new User { UserName = User.NormalizeUserName(userName), FullName = userName, IsOwner = isOwner };
        user.PasswordHash = hasher.HashPassword(user, password);
        identity.Users.Add(user);
        await identity.SaveChangesAsync();

        return (tenant.Id, user.Id);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();

        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(ServerConnection);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"IF DB_ID('{_databaseName}') IS NOT NULL BEGIN " +
            $"ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{_databaseName}]; END";
        await command.ExecuteNonQueryAsync();
    }
}
