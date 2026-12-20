using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Web;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Catalog.Features;
using Medix.Modules.Catalog.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.Modules.Catalog;

public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CatalogDbContext>(configuration, CatalogDbContext.SchemaName, order: 30);
        services.AddScoped<ICatalogLookup, CatalogLookup>();

        services.AddScoped<ListCategoriesHandler>();
        services.AddScoped<GetCategoryHandler>();
        services.AddScoped<CreateCategoryHandler>();
        services.AddScoped<UpdateCategoryHandler>();
        services.AddScoped<DeleteCategoryHandler>();

        services.AddScoped<SearchProductsHandler>();
        services.AddScoped<LookupByBarcodeHandler>();
        services.AddScoped<GetProductHandler>();
        services.AddScoped<CreateProductHandler>();
        services.AddScoped<UpdateProductHandler>();
        services.AddScoped<DeleteProductHandler>();

        services.AddScoped<SearchMasterDrugsForPharmacyHandler>();
        services.AddScoped<AddProductFromMasterHandler>();
        services.AddScoped<ImportProductsHandler>();

        services.AddValidatorsFromAssemblyContaining<CreateCategoryValidator>(includeInternalTypes: true);
        return services;
    }

    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/catalog").WithTags("Catalog");

        var categoriesView = group.MapGroup("/categories").RequirePermission(Permissions.CatalogView);
        categoriesView.MapGet("/", async (ListCategoriesHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(ct)))
            .WithName("ListCategories");
        categoriesView.MapGet("/{id:guid}", async (Guid id, GetCategoryHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetCategory");

        var categoriesManage = group.MapGroup("/categories").RequirePermission(Permissions.CatalogManage);
        categoriesManage.MapPost("/", async (CreateCategoryRequest request, CreateCategoryHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateCategoryRequest>()
            .WithName("CreateCategory");
        categoriesManage.MapPut("/{id:guid}", async (Guid id, UpdateCategoryRequest request, UpdateCategoryHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<UpdateCategoryRequest>()
            .WithName("UpdateCategory");
        categoriesManage.MapDelete("/{id:guid}", async (Guid id, DeleteCategoryHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToNoContentResult())
            .WithName("DeleteCategory");

        var productsView = group.MapGroup("/products").RequirePermission(Permissions.CatalogView);
        productsView.MapGet("/", async (string? search, Guid? categoryId, string? productType, bool? activeOnly, int? page, int? pageSize, SearchProductsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(search, categoryId, productType, activeOnly, page ?? 1, pageSize ?? 50, ct)))
            .WithName("SearchProducts");
        productsView.MapGet("/barcode/{barcode}", async (string barcode, LookupByBarcodeHandler handler, CancellationToken ct) =>
                (await handler.Handle(barcode, ct)).ToHttpResult())
            .WithName("LookupProductByBarcode");
        productsView.MapGet("/{id:guid}", async (Guid id, GetProductHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetProduct");

        group.MapGet("/master-drugs", async (string? search, string? barcode, int? limit, SearchMasterDrugsForPharmacyHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(search, barcode, limit ?? 25, ct)))
            .RequirePermission(Permissions.CatalogView)
            .WithName("SearchMasterDrugsForPharmacy");

        var productsManage = group.MapGroup("/products").RequirePermission(Permissions.CatalogManage);
        productsManage.MapPost("/", async (CreateProductRequest request, CreateProductHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateProductRequest>()
            .WithName("CreateProduct");
        productsManage.MapPut("/{id:guid}", async (Guid id, UpdateProductRequest request, UpdateProductHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<UpdateProductRequest>()
            .WithName("UpdateProduct");
        productsManage.MapDelete("/{id:guid}", async (Guid id, DeleteProductHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToNoContentResult())
            .WithName("DeleteProduct");
        productsManage.MapPost("/from-master", async (AddFromMasterRequest request, AddProductFromMasterHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<AddFromMasterRequest>()
            .WithName("AddProductFromMaster");
        productsManage.MapGet("/template", () =>
                Results.File(
                    ProductTemplateGenerator.BuildXlsx(),
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    "medix-products-template.xlsx"))
            .WithName("DownloadProductsTemplate");
        productsManage.MapPost("/import", async (IFormFile file, ImportProductsHandler handler, CancellationToken ct) =>
            {
                if (file is null || file.Length == 0)
                {
                    return Error.Validation("catalog.empty_file", "اختر ملف Excel أو CSV").ToProblem();
                }

                await using var stream = file.OpenReadStream();
                return (await handler.Handle(stream, file.FileName, ct)).ToHttpResult();
            })
            .DisableAntiforgery()
            .WithName("ImportProducts");

        return app;
    }
}
