using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Web;
using Medix.Modules.Sales.Features;
using Medix.Modules.Sales.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.Modules.Sales;

public static class SalesModule
{
    public static IServiceCollection AddSalesModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SalesDbContext>(configuration, SalesDbContext.SchemaName, order: 60);

        services.AddScoped<PosProductSearchHandler>();
        services.AddScoped<CreateSaleHandler>();
        services.AddScoped<ListSalesInvoicesHandler>();
        services.AddScoped<GetSaleInvoiceHandler>();
        services.AddScoped<GetReceiptDataHandler>();
        services.AddScoped<MarkInvoicePrintedHandler>();
        services.AddScoped<ListHeldCartsHandler>();
        services.AddScoped<SaveHeldCartHandler>();
        services.AddScoped<DeleteHeldCartHandler>();
        services.AddScoped<GetInvoiceReturnableLinesHandler>();
        services.AddScoped<CreateSalesReturnHandler>();
        services.AddScoped<ListSalesReturnsHandler>();
        services.AddScoped<GetSalesReturnHandler>();

        services.AddValidatorsFromAssemblyContaining<CreateSaleValidator>(includeInternalTypes: true);
        return services;
    }

    public static IEndpointRouteBuilder MapSalesEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/sales")
            .WithTags("Sales")
            .RequirePermission(Permissions.SalesSell);

        group.MapGet("/pos/search", async (Guid? branchId, string? q, int? limit, PosProductSearchHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(branchId, q ?? "", limit ?? 20, ct)))
            .WithName("PosProductSearch");

        group.MapPost("/invoices", async (CreateSaleRequest request, CreateSaleHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateSaleRequest>()
            .WithName("CreateSaleInvoice");

        group.MapGet("/invoices", async (Guid? branchId, Guid? shiftId, string? search, int? page, int? pageSize, ListSalesInvoicesHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(branchId, shiftId, search, page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListSalesInvoices");

        group.MapGet("/invoices/{id:guid}", async (Guid id, GetSaleInvoiceHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetSaleInvoice");

        group.MapGet("/invoices/{id:guid}/receipt", async (Guid id, GetReceiptDataHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetSaleReceipt");

        group.MapPost("/invoices/{id:guid}/printed", async (Guid id, MarkInvoicePrintedHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToNoContentResult())
            .WithName("MarkSalePrinted");

        group.MapGet("/held-carts", async (Guid? branchId, ListHeldCartsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(branchId, ct)))
            .WithName("ListHeldCarts");

        group.MapPost("/held-carts", async (SaveHeldCartRequest request, SaveHeldCartHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<SaveHeldCartRequest>()
            .WithName("SaveHeldCart");

        group.MapDelete("/held-carts/{id:guid}", async (Guid id, DeleteHeldCartHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToNoContentResult())
            .WithName("DeleteHeldCart");

        var returns = app.MapGroup("/api/sales")
            .WithTags("Sales Returns")
            .RequirePermission(Permissions.SalesReturn);

        returns.MapGet("/invoices/{id:guid}/returnable", async (Guid id, GetInvoiceReturnableLinesHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetInvoiceReturnableLines");

        returns.MapGet("/returns", async (Guid? branchId, string? search, int? page, int? pageSize, ListSalesReturnsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(branchId, search, page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListSalesReturns");

        returns.MapGet("/returns/{id:guid}", async (Guid id, GetSalesReturnHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetSalesReturn");

        returns.MapPost("/returns", async (CreateSalesReturnRequest request, CreateSalesReturnHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateSalesReturnRequest>()
            .WithName("CreateSalesReturn");

        return app;
    }
}
