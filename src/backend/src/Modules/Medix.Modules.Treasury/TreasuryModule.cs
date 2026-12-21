using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Web;
using Medix.Modules.Treasury.Contracts;
using Medix.Modules.Treasury.Features;
using Medix.Modules.Treasury.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.Modules.Treasury;

public static class TreasuryModule
{
    public static IServiceCollection AddTreasuryModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<TreasuryDbContext>(configuration, TreasuryDbContext.SchemaName, order: 55);
        services.AddScoped<ITreasuryService, TreasuryService>();

        services.AddScoped<OpenShiftHandler>();
        services.AddScoped<CloseShiftHandler>();
        services.AddScoped<GetCurrentShiftHandler>();
        services.AddScoped<ListShiftsHandler>();
        services.AddScoped<GetShiftDetailsHandler>();
        services.AddScoped<RecordManualCashMovementHandler>();
        services.AddScoped<GetShiftsReportHandler>();

        services.AddValidatorsFromAssemblyContaining<OpenShiftValidator>(includeInternalTypes: true);
        return services;
    }

    public static IEndpointRouteBuilder MapTreasuryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/treasury/shifts")
            .WithTags("Treasury")
            .RequirePermission(Permissions.TreasuryShift);

        group.MapGet("/current", async (Guid? branchId, GetCurrentShiftHandler handler, CancellationToken ct) =>
            {
                var current = await handler.Handle(branchId, ct);
                return current is null ? Results.NoContent() : Results.Ok(current);
            })
            .WithName("GetCurrentShift");

        group.MapGet("/", async (Guid? branchId, string? status, int? page, int? pageSize, ListShiftsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(branchId, status, page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListShifts");

        group.MapGet("/{id:guid}", async (Guid id, GetShiftDetailsHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetShiftDetails");

        group.MapPost("/open", async (OpenShiftRequest request, OpenShiftHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<OpenShiftRequest>()
            .WithName("OpenShift");

        group.MapPost("/{id:guid}/close", async (Guid id, CloseShiftRequest request, CloseShiftHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<CloseShiftRequest>()
            .WithName("CloseShift");

        group.MapPost("/{id:guid}/movements", async (Guid id, RecordManualCashMovementRequest request, RecordManualCashMovementHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<RecordManualCashMovementRequest>()
            .WithName("RecordManualCashMovement");

        app.MapGroup("/api/reports")
            .WithTags("Reports")
            .RequirePermission(Permissions.ReportsView)
            .MapGet("/shifts", async (Guid? branchId, DateOnly? from, DateOnly? to, GetShiftsReportHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(branchId, from, to, ct)))
            .WithName("GetShiftsReport");

        return app;
    }
}
