using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Web;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Customers.Features;
using Medix.Modules.Customers.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Medix.Modules.Customers;

public static class CustomersModule
{
    public static IServiceCollection AddCustomersModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CustomersDbContext>(configuration, CustomersDbContext.SchemaName, order: 58);
        services.AddScoped<ICustomerCreditService, CustomerCreditService>();

        services.AddScoped<ListCustomersHandler>();
        services.AddScoped<GetCustomerHandler>();
        services.AddScoped<CreateCustomerHandler>();
        services.AddScoped<UpdateCustomerHandler>();
        services.AddScoped<GetCustomerStatementHandler>();
        services.AddScoped<ListCustomerPaymentsHandler>();
        services.AddScoped<CreateCustomerPaymentHandler>();
        services.AddScoped<ImportCustomersHandler>();

        services.AddValidatorsFromAssemblyContaining<CreateCustomerValidator>(includeInternalTypes: true);
        return services;
    }

    public static IEndpointRouteBuilder MapCustomersEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/customers").WithTags("Customers");

        group.MapGet("/search", async (string? q, int? limit, ICustomerCreditService service, CancellationToken ct) =>
                TypedResults.Ok(await service.QuickSearchAsync(q, limit ?? 20, ct)))
            .RequirePermission(Permissions.SalesSell)
            .WithName("SearchCustomers");

        var manage = group.MapGroup("").RequirePermission(Permissions.CustomersManage);
        manage.MapGet("/", async (string? search, bool? activeOnly, ListCustomersHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(search, activeOnly, ct)))
            .WithName("ListCustomers");
        manage.MapGet("/{id:guid}", async (Guid id, GetCustomerHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetCustomer");
        manage.MapGet("/{id:guid}/statement", async (Guid id, GetCustomerStatementHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetCustomerStatement");
        manage.MapPost("/", async (CreateCustomerRequest request, CreateCustomerHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateCustomerRequest>()
            .WithName("CreateCustomer");
        manage.MapPut("/{id:guid}", async (Guid id, UpdateCustomerRequest request, UpdateCustomerHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<UpdateCustomerRequest>()
            .WithName("UpdateCustomer");
        manage.MapGet("/payments", async (Guid? customerId, int? page, int? pageSize, ListCustomerPaymentsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(customerId, page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListCustomerPayments");
        manage.MapPost("/payments", async (CreateCustomerPaymentRequest request, CreateCustomerPaymentHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateCustomerPaymentRequest>()
            .WithName("CreateCustomerPayment");
        manage.MapGet("/import/template", () =>
                Results.File(
                    CustomerTemplateGenerator.BuildXlsx(),
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    "medix-customers-template.xlsx"))
            .WithName("DownloadCustomersImportTemplate");
        manage.MapPost("/import", async (IFormFile file, ImportCustomersHandler handler, CancellationToken ct) =>
            {
                if (file is null || file.Length == 0)
                {
                    return Error.Validation("customers.empty_file", "اختر ملف Excel أو CSV").ToProblem();
                }

                await using var stream = file.OpenReadStream();
                return (await handler.Handle(stream, file.FileName, ct)).ToHttpResult();
            })
            .DisableAntiforgery()
            .WithName("ImportCustomers");

        return app;
    }
}
