using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Web;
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
        services.AddScoped<IProductLocations, ProductLocations>();

        services.AddScoped<ListBatchesHandler>();
        services.AddScoped<ListStockByBatchHandler>();
        services.AddScoped<ToggleBatchBlockHandler>();
        services.AddScoped<RebuildStockBalancesHandler>();
        services.AddScoped<GetExpiryAlertsHandler>();
        services.AddScoped<GetReorderReportHandler>();
        services.AddScoped<ListShortageNotesHandler>();
        services.AddScoped<AddShortageNoteHandler>();
        services.AddScoped<SetShortageNoteStatusHandler>();
        services.AddScoped<MarkShortagesOrderedHandler>();
        services.AddScoped<ListShelvesHandler>();
        services.AddScoped<SetShelfHandler>();
        services.AddScoped<ListPriceReviewHandler>();
        services.AddScoped<ChangePricesHandler>();
        services.AddScoped<ListPriceChangesHandler>();

        services.AddScoped<ListAdjustmentsHandler>();
        services.AddScoped<GetAdjustmentHandler>();
        services.AddScoped<CreateAdjustmentHandler>();
        services.AddScoped<CancelAdjustmentHandler>();
        services.AddScoped<PostAdjustmentHandler>();

        services.AddScoped<ListStockCountsHandler>();
        services.AddScoped<GetStockCountHandler>();
        services.AddScoped<StartStockCountHandler>();
        services.AddScoped<UpdateStockCountLinesHandler>();
        services.AddScoped<CancelStockCountHandler>();
        services.AddScoped<PostStockCountHandler>();

        services.AddScoped<ImportOpeningStockHandler>();

        services.AddValidatorsFromAssemblyContaining<CreateAdjustmentValidator>(includeInternalTypes: true);
        return services;
    }

    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/inventory").WithTags("Inventory");

        var view = group.MapGroup("").RequirePermission(Permissions.InventoryView);
        view.MapGet("/batches", async (Guid? branchId, Guid? productId, ListBatchesHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(branchId, productId, ct)))
            .WithName("ListInventoryBatches");

        view.MapGet("/stock", async (
                Guid? branchId, string? search, bool? onlyInStock, string? expiryStatus, bool? includeBlocked,
                int? page, int? pageSize, ListStockByBatchHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(
                    branchId, search, onlyInStock ?? false, expiryStatus, includeBlocked ?? true,
                    page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListStockByBatch");

        view.MapGet("/alerts/expiry", async (Guid? branchId, GetExpiryAlertsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(branchId, ct)))
            .WithName("GetExpiryAlerts");

        view.MapGet("/reports/shortages", async (Guid? branchId, bool? includeAllZeroStock, int? coverDays, GetReorderReportHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(branchId, includeAllZeroStock ?? false, ct, coverDays ?? GetReorderReportHandler.DefaultCoverDays)))
            .WithName("GetReorderReport");

        view.MapGet("/adjustments", async (string? reason, string? status, int? page, int? pageSize, ListAdjustmentsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(reason, status, page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListAdjustments");
        view.MapGet("/adjustments/{id:guid}", async (Guid id, GetAdjustmentHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetAdjustment");

        view.MapGet("/counts", async (string? status, int? page, int? pageSize, ListStockCountsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(status, page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListStockCounts");
        view.MapGet("/counts/{id:guid}", async (Guid id, GetStockCountHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetStockCount");

        view.MapGet("/shelves", async (Guid? branchId, ListShelvesHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(branchId, ct)))
            .WithName("ListShelves");
        view.MapGet("/prices", async (string? search, Guid? categoryId, bool? onlyDifferent, int? page, int? pageSize, ListPriceReviewHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(search, categoryId, onlyDifferent ?? false, page ?? 1, pageSize ?? 100, ct)))
            .WithName("ListBatchPrices");
        view.MapGet("/price-changes/{id:guid}", async (Guid id, ListPriceChangesHandler handler, CancellationToken ct) =>
                (await handler.GetAsync(id, ct)).ToHttpResult())
            .WithName("GetPriceChange");
        view.MapGet("/price-changes", async (int? page, int? pageSize, ListPriceChangesHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListPriceChanges");

        var adjust = group.MapGroup("").RequirePermission(Permissions.InventoryAdjust);
        adjust.MapPost("/batches/{id:guid}/toggle-block", async (Guid id, ToggleBatchBlockHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("ToggleBatchBlock");

        adjust.MapPost("/balances/rebuild", async (Guid? branchId, RebuildStockBalancesHandler handler, CancellationToken ct) =>
                (await handler.Handle(branchId, ct)).ToHttpResult())
            .WithName("RebuildStockBalances");

        adjust.MapGet("/opening-stock/template", () =>
                Results.File(
                    OpeningStockTemplateGenerator.BuildXlsx(),
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    "medix-opening-stock-template.xlsx"))
            .WithName("DownloadOpeningStockTemplate");

        adjust.MapPost("/opening-stock/import", async (Guid? branchId, IFormFile file, ImportOpeningStockHandler handler, CancellationToken ct) =>
            {
                if (file is null || file.Length == 0)
                {
                    return Error.Validation("inventory.empty_file", "اختر ملف Excel أو CSV").ToProblem();
                }

                await using var stream = file.OpenReadStream();
                return (await handler.Handle(branchId, stream, file.FileName, ct)).ToHttpResult();
            })
            .DisableAntiforgery()
            .WithName("ImportOpeningStock");

        adjust.MapPost("/adjustments", async (CreateAdjustmentRequest request, CreateAdjustmentHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateAdjustmentRequest>()
            .WithName("CreateAdjustment");
        adjust.MapPost("/adjustments/{id:guid}/post", async (Guid id, PostAdjustmentHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("PostAdjustment");
        adjust.MapPost("/adjustments/{id:guid}/cancel", async (Guid id, CancelAdjustmentHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToNoContentResult())
            .WithName("CancelAdjustment");

        adjust.MapPost("/shelves", async (SetShelfRequest request, SetShelfHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<SetShelfRequest>()
            .WithName("SetProductShelf");
        adjust.MapPost("/price-changes", async (ChangePricesRequest request, ChangePricesHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<ChangePricesRequest>()
            .WithName("ChangeBatchPrices");

        var count = group.MapGroup("").RequirePermission(Permissions.InventoryCount);
        count.MapPost("/counts", async (StartStockCountRequest request, StartStockCountHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<StartStockCountRequest>()
            .WithName("StartStockCount");
        count.MapPut("/counts/{id:guid}/lines", async (Guid id, UpdateStockCountLinesRequest request, UpdateStockCountLinesHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<UpdateStockCountLinesRequest>()
            .WithName("UpdateStockCountLines");
        count.MapPost("/counts/{id:guid}/post", async (Guid id, PostStockCountHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("PostStockCount");
        count.MapPost("/counts/{id:guid}/cancel", async (Guid id, CancelStockCountHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToNoContentResult())
            .WithName("CancelStockCount");

        return app;
    }
}
