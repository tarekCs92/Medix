using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Inventory.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.Modules.Inventory;

public static class InventoryModule
{
    public static IServiceCollection AddInventoryModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<InventoryDbContext>(configuration, InventoryDbContext.SchemaName, order: 40);
        services.AddScoped<IInventoryPoster, InventoryPoster>();
        services.AddScoped<ListBatchesHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/inventory")
            .WithTags("Inventory")
            .RequirePermission(Permissions.InventoryView);

        group.MapGet("/batches", async (Guid? branchId, Guid? productId, ListBatchesHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(branchId, productId, ct)))
            .WithName("ListInventoryBatches");

        return app;
    }
}
