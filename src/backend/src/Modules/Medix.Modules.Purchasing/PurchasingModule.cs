using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Web;
using Medix.Modules.Purchasing.Features;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.Modules.Purchasing;

public static class PurchasingModule
{
    public static IServiceCollection AddPurchasingModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<PurchasingDbContext>(configuration, PurchasingDbContext.SchemaName, order: 50);

        services.AddScoped<ListSuppliersHandler>();
        services.AddScoped<GetSupplierHandler>();
        services.AddScoped<GetSupplierStatementHandler>();
        services.AddScoped<CreateSupplierHandler>();
        services.AddScoped<UpdateSupplierHandler>();
        services.AddScoped<ImportSuppliersHandler>();

        services.AddScoped<ListPurchaseInvoicesHandler>();
        services.AddScoped<GetPurchaseInvoiceHandler>();
        services.AddScoped<CreatePurchaseInvoiceHandler>();
        services.AddScoped<UpdatePurchaseInvoiceHandler>();
        services.AddScoped<CancelPurchaseInvoiceHandler>();
        services.AddScoped<PostPurchaseInvoiceHandler>();

        services.AddScoped<ListPurchaseOrdersHandler>();
        services.AddScoped<GetPurchaseOrderHandler>();
        services.AddScoped<SavePurchaseOrderHandler>();
        services.AddScoped<SetPurchaseOrderStatusHandler>();
        services.AddScoped<GetOnOrderHandler>();
        services.AddScoped<GetSupplierPricesHandler>();
        services.AddScoped<GetBatchSuppliersHandler>();
        services.AddScoped<ReadSupplierFileHandler>();
        services.AddScoped<MatchSupplierFileHandler>();
        services.AddScoped<CreateImportedInvoiceHandler>();

        services.AddScoped<ListSupplierPaymentsHandler>();
        services.AddScoped<CreateSupplierPaymentHandler>();

        services.AddScoped<ListPurchaseReturnsHandler>();
        services.AddScoped<GetPurchaseReturnHandler>();
        services.AddScoped<CreatePurchaseReturnHandler>();
        services.AddScoped<CancelPurchaseReturnHandler>();
        services.AddScoped<PostPurchaseReturnHandler>();

        services.AddValidatorsFromAssemblyContaining<CreateSupplierValidator>(includeInternalTypes: true);
        return services;
    }

    public static IEndpointRouteBuilder MapPurchasingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/purchasing").WithTags("Purchasing");

        var view = group.MapGroup("").RequirePermission(Permissions.PurchasingView);
        view.MapGet("/suppliers", async (string? search, bool? activeOnly, ListSuppliersHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(search, activeOnly, ct)))
            .WithName("ListSuppliers");
        view.MapGet("/suppliers/{id:guid}", async (Guid id, GetSupplierHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetSupplier");
        view.MapGet("/suppliers/{id:guid}/statement", async (Guid id, GetSupplierStatementHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetSupplierStatement");

        view.MapGet("/invoices", async (Guid? supplierId, string? status, string? search, int? page, int? pageSize, ListPurchaseInvoicesHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(supplierId, status, search, page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListPurchaseInvoices");
        view.MapGet("/invoices/{id:guid}", async (Guid id, GetPurchaseInvoiceHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetPurchaseInvoice");

        view.MapGet("/orders", async (Guid? supplierId, string? status, string? search, int? page, int? pageSize, ListPurchaseOrdersHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(supplierId, status, search, page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListPurchaseOrders");
        view.MapGet("/orders/{id:guid}", async (Guid id, GetPurchaseOrderHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetPurchaseOrder");
        view.MapGet("/products/{productId:guid}/supplier-prices", async (Guid productId, GetSupplierPricesHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle([productId], ct)))
            .WithName("GetSupplierPrices");

        view.MapGet("/payments", async (Guid? supplierId, int? page, int? pageSize, ListSupplierPaymentsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(supplierId, page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListSupplierPayments");

        view.MapGet("/returns", async (Guid? supplierId, string? status, int? page, int? pageSize, ListPurchaseReturnsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(supplierId, status, page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListPurchaseReturns");
        view.MapGet("/returns/{id:guid}", async (Guid id, GetPurchaseReturnHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetPurchaseReturn");

        var post = group.MapGroup("").RequirePermission(Permissions.PurchasingPost);
        post.MapPost("/suppliers", async (CreateSupplierRequest request, CreateSupplierHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateSupplierRequest>()
            .WithName("CreateSupplier");
        post.MapPut("/suppliers/{id:guid}", async (Guid id, UpdateSupplierRequest request, UpdateSupplierHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<UpdateSupplierRequest>()
            .WithName("UpdateSupplier");
        post.MapGet("/suppliers/import/template", () =>
                Results.File(
                    SupplierTemplateGenerator.BuildXlsx(),
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    "medix-suppliers-template.xlsx"))
            .WithName("DownloadSuppliersImportTemplate");
        post.MapPost("/suppliers/import", async (IFormFile file, ImportSuppliersHandler handler, CancellationToken ct) =>
            {
                if (file is null || file.Length == 0)
                {
                    return Error.Validation("purchasing.empty_file", "اختر ملف Excel أو CSV").ToProblem();
                }

                await using var stream = file.OpenReadStream();
                return (await handler.Handle(stream, file.FileName, ct)).ToHttpResult();
            })
            .DisableAntiforgery()
            .WithName("ImportSuppliers");

        post.MapPost("/invoices", async (SavePurchaseInvoiceRequest request, CreatePurchaseInvoiceHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<SavePurchaseInvoiceRequest>()
            .WithName("CreatePurchaseInvoice");
        post.MapPut("/invoices/{id:guid}", async (Guid id, SavePurchaseInvoiceRequest request, UpdatePurchaseInvoiceHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<SavePurchaseInvoiceRequest>()
            .WithName("UpdatePurchaseInvoice");
        post.MapPost("/invoices/{id:guid}/post", async (Guid id, PostPurchaseInvoiceHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("PostPurchaseInvoice");
        post.MapPost("/invoices/{id:guid}/cancel", async (Guid id, CancelPurchaseInvoiceHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToNoContentResult())
            .WithName("CancelPurchaseInvoice");

        post.MapPost("/orders", async (SavePurchaseOrderRequest request, SavePurchaseOrderHandler handler, CancellationToken ct) =>
                (await handler.Handle(null, request, ct)).ToHttpResult())
            .WithValidation<SavePurchaseOrderRequest>()
            .WithName("CreatePurchaseOrder");
        post.MapPut("/orders/{id:guid}", async (Guid id, SavePurchaseOrderRequest request, SavePurchaseOrderHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<SavePurchaseOrderRequest>()
            .WithName("UpdatePurchaseOrder");
        post.MapPost("/orders/{id:guid}/status/{status}", async (Guid id, string status, SetPurchaseOrderStatusHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, status, ct)).ToNoContentResult())
            .WithName("SetPurchaseOrderStatus");

        post.MapPost("/payments", async (CreateSupplierPaymentRequest request, CreateSupplierPaymentHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateSupplierPaymentRequest>()
            .WithName("CreateSupplierPayment");

        var returns = group.MapGroup("").RequirePermission(Permissions.PurchasingReturn);
        returns.MapPost("/returns", async (CreatePurchaseReturnRequest request, CreatePurchaseReturnHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreatePurchaseReturnRequest>()
            .WithName("CreatePurchaseReturn");
        returns.MapPost("/returns/{id:guid}/post", async (Guid id, PostPurchaseReturnHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("PostPurchaseReturn");
        returns.MapPost("/returns/{id:guid}/cancel", async (Guid id, CancelPurchaseReturnHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToNoContentResult())
            .WithName("CancelPurchaseReturn");

        return app;
    }
}
