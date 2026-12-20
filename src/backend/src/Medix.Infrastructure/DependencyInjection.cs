using System.Globalization;
using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Tenancy;
using Medix.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddMedixInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MedixOptions>(configuration.GetSection(MedixOptions.Section));
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.Section));
        services.AddSingleton<JwtTokenService>();
        services.AddMedixAuthorization();
        services.AddHttpContextAccessor();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ITenantContext, HttpTenantContext>();
        services.AddScoped<ISharedSqlSession, SharedSqlSession>();
        services.AddScoped<AuditInterceptor>();

        // Arabic-first UI: built-in Arabic validation messages.
        ValidatorOptions.Global.LanguageManager.Culture = new CultureInfo("ar");
        return services;
    }
}
