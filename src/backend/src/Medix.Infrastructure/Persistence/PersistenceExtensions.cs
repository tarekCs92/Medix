using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Medix.Infrastructure.Persistence;

/// <summary>Registered once per module DbContext; drives startup migrations in <see cref="Order"/>.</summary>
public sealed record ModuleDbContextRegistration(Type ContextType, int Order);

/// <summary>Development/demo data. Runs after all migrations, in <see cref="Order"/>.</summary>
public interface IDataSeeder
{
    int Order { get; }
    Task SeedAsync(CancellationToken cancellationToken);
}

public static class PersistenceExtensions
{
    public const string ConnectionStringName = "Medix";
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <param name="schema">The module schema; also holds that module's migrations history table.</param>
    /// <param name="order">Migration order (platform first, then modules that depend on it).</param>
    public static IServiceCollection AddModuleDbContext<TContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        string schema,
        int order)
        where TContext : ModuleDbContext
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString(ConnectionStringName)))
        {
            throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is missing.");
        }

        services.AddDbContext<TContext>((sp, options) =>
        {
            var session = sp.GetRequiredService<ISharedSqlSession>();
            options
                .UseSqlServer(session.Connection, sql =>
                {
                    sql.MigrationsHistoryTable(MigrationsHistoryTable, schema);
                    sql.MigrationsAssembly(typeof(TContext).Assembly.FullName);
                })
                .UseSnakeCaseNamingConvention()
                .AddInterceptors(
                    sp.GetRequiredService<AuditInterceptor>(),
                    sp.GetRequiredService<OutboxInterceptor>());
        });

        services.AddSingleton(new ModuleDbContextRegistration(typeof(TContext), order));
        return services;
    }

    /// <summary>Applies pending migrations of every module, then runs seeders. Controlled by config.</summary>
    public static async Task InitializeDatabaseAsync(this WebApplication app, CancellationToken cancellationToken = default)
    {
        var config = app.Configuration;
        bool migrate = config.GetValue<bool>("Database:MigrateOnStartup");
        bool seed = config.GetValue<bool>("Seed:Enabled");
        if (!migrate && !seed)
        {
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Medix.Database");

        if (migrate)
        {
            foreach (var registration in sp.GetServices<ModuleDbContextRegistration>().OrderBy(r => r.Order))
            {
                var context = (DbContext)sp.GetRequiredService(registration.ContextType);
                logger.LogInformation("Migrating {Context}", registration.ContextType.Name);
                await context.Database.MigrateAsync(cancellationToken);
            }
        }

        if (seed)
        {
            foreach (var seeder in sp.GetServices<IDataSeeder>().OrderBy(s => s.Order))
            {
                await seeder.SeedAsync(cancellationToken);
            }
        }
    }
}
