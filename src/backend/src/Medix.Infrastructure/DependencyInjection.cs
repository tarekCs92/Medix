using System.Globalization;
using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Tenancy;
using Medix.Infrastructure.Web;
using Medix.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Medix.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddMedixInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MedixOptions>(configuration.GetSection(MedixOptions.Section));
        services.Configure<SyncOptions>(configuration.GetSection(SyncOptions.Section));
        services.Configure<BackupOptions>(configuration.GetSection(BackupOptions.Section));
        services.Configure<AutoUpdateOptions>(configuration.GetSection(AutoUpdateOptions.Section));
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.Section));
        services.AddSingleton<JwtTokenService>();
        services.AddMedixAuthorization();
        services.AddHttpContextAccessor();
        services.AddExceptionHandler<BusinessExceptionHandler>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IEdgeRuntimeState, NullEdgeRuntimeState>();
        services.TryAddSingleton<ILicenceGuard, AlwaysAllowLicenceGuard>();
        services.AddScoped<ITenantContext, HttpTenantContext>();
        services.AddScoped<ISharedSqlSession, SharedSqlSession>();
        services.AddScoped<AuditInterceptor>();
        services.AddScoped<OutboxInterceptor>();

        // Arabic-first UI: built-in Arabic validation messages.
        ValidatorOptions.Global.LanguageManager.Culture = new CultureInfo("ar");
        return services;
    }

    private sealed class NullEdgeRuntimeState : IEdgeRuntimeState
    {
        public bool IsEdgeMode => false;
        public bool IsActivated => false;
        public Guid? NodeId => null;
        public Guid? TenantId => null;
        public Guid? BranchId => null;
        public string? TenantCode => null;
        public string? BranchCode => null;
        public long ClockOffsetMs => 0;
        public DateTimeOffset? LicenceValidUntil => null;
        public DateTimeOffset GetCorrectedUtcNow(TimeProvider clock) => clock.GetUtcNow();
        public EdgeLicenceStatus GetLicenceStatus(DateTimeOffset now) => EdgeLicenceStatus.None;
        public Task EnsureLoadedAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void InvalidateCache() { }
    }

    private sealed class AlwaysAllowLicenceGuard : ILicenceGuard
    {
        public Result EnsureWriteAllowed() => Result.Success();
    }
}
