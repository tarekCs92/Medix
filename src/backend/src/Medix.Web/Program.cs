using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Medix.Infrastructure;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog;
using Medix.Modules.Customers;
using Medix.Modules.Identity;
using Medix.Modules.Inventory;
using Medix.Modules.Platform;
using Medix.Modules.Purchasing;
using Medix.Modules.Sales;
using Medix.Modules.Sales.Features;
using Medix.Modules.Sync;
using Medix.Modules.Treasury;
using Medix.SharedKernel;
using Medix.Web.Filters;
using Medix.Web.Localization;
using Medix.Web.Printing;
using Medix.Web.Services;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.WebEncoders;
using Scalar.AspNetCore;
using Serilog;

var webAppOptions = new WebApplicationOptions
{
    Args = args,
    ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null,
};
var builder = WebApplication.CreateBuilder(webAppOptions);
builder.Host.UseWindowsService(o => o.ServiceName = "MedixEdge");

builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services));

// Arabic (Egypt) is the default; English (US) is supported via cookie toggle.
// Both keep Western digits and "." decimals so prices and quantities always parse identically.
var defaultArabic = MedixCulture.CreateCulture(MedixCulture.Arabic);
var supportedCultures = new[] { defaultArabic, MedixCulture.CreateCulture(MedixCulture.English) };
CultureInfo.DefaultThreadCurrentCulture = defaultArabic;
CultureInfo.DefaultThreadCurrentUICulture = defaultArabic;

builder.Services.AddScoped<IUiLocalizer, UiLocalizer>();

// Write Arabic as-is in HTML (default encoder turns every Arabic letter into &#x...;).
builder.Services.Configure<WebEncoderOptions>(o => o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient(RxNavOnlineDrugLookup.ClientName, client =>
{
    client.BaseAddress = new Uri("https://rxnav.nlm.nih.gov/REST/");
    client.Timeout = TimeSpan.FromSeconds(4);
});
builder.Services.AddScoped<IOnlineDrugLookup, RxNavOnlineDrugLookup>();
builder.Services.AddScoped<DrugAlternativesService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<AdminDashboardService>();
builder.Services.AddSignalR();
builder.Services.AddSingleton<IPrintTerminalRegistry, PrintTerminalRegistry>();
builder.Services.AddSingleton<IPrintJobDispatcher, PrintJobDispatcher>();
builder.Services.AddControllersWithViews(mvc =>
{
    mvc.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
    mvc.Filters.Add<RequestValidationFilter>();
    mvc.Filters.Add<BusinessExceptionFilter>();
});

// Modules. Order matters only for startup migrations (each module registers its own order).
builder.Services.AddMedixInfrastructure(builder.Configuration);
builder.Services.AddPlatformModule(builder.Configuration);
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddCatalogModule(builder.Configuration);
builder.Services.AddInventoryModule(builder.Configuration);
builder.Services.AddPurchasingModule(builder.Configuration);
builder.Services.AddTreasuryModule(builder.Configuration);
builder.Services.AddCustomersModule(builder.Configuration);
builder.Services.AddSalesModule(builder.Configuration);
builder.Services.AddSyncModule(builder.Configuration);

var app = builder.Build();

// Errors: ProblemDetails JSON for /api, an Arabic error page for the UI.
app.UseWhen(context => MedixAuth.IsApiRequest(context.Request), api =>
{
    api.UseExceptionHandler();
    api.UseStatusCodePages();
});
app.UseWhen(context => !MedixAuth.IsApiRequest(context.Request), ui =>
{
    if (app.Environment.IsDevelopment())
    {
        ui.UseDeveloperExceptionPage();
    }
    else
    {
        ui.UseExceptionHandler("/error");
    }

    ui.UseStatusCodePagesWithReExecute("/error/{0}");
});
app.UseSerilogRequestLogging();

// Security headers (defense-in-depth for both Cloud and Edge LAN traffic).
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    await next();
});

// Language selection: cookie only (ignores browser Accept-Language so Arabic stays the default).
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(defaultArabic),
    SupportedCultures = supportedCultures,
    SupportedUICultures = supportedCultures,
    RequestCultureProviders = [new CookieRequestCultureProvider { CookieName = MedixCulture.CookieName }],
});

// Cloud-only surface: hide /admin and /api/platform on Edge nodes.
app.Use(async (context, next) =>
{
    var mode = context.RequestServices.GetRequiredService<IOptions<MedixOptions>>().Value.Mode;
    if (mode == AppMode.Edge && (MedixAuth.IsAdminPath(context.Request) || MedixAuth.IsPlatformApiPath(context.Request)))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    await next();
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

// JSON API (/api/*, bearer token): sync, Print Agent, later the customer site/app.
app.MapGet("/api/system/info", (IOptions<MedixOptions> options) => new SystemInfo(
        options.Value.Mode.ToString(),
        typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.0.0"))
    .AllowAnonymous()
    .WithTags("System")
    .WithName("GetSystemInfo");

app.MapPlatformEndpoints();
app.MapIdentityEndpoints();
app.MapCatalogEndpoints();
app.MapGet("/api/catalog/alternatives", async (
        string? q,
        Guid? productId,
        bool? includeOnline,
        DrugAlternativesService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.FindAsync(q, productId, includeOnline ?? false, ct)))
    .WithTags("Catalog")
    .RequirePermission(Permissions.CatalogView)
    .WithName("FindDrugAlternatives");
app.MapInventoryEndpoints();
app.MapPurchasingEndpoints();
app.MapTreasuryEndpoints();
app.MapCustomersEndpoints();
app.MapSalesEndpoints();
app.MapSyncEndpoints();
var reportsApi = app.MapGroup("/api/reports").WithTags("Reports");
reportsApi.MapGet("/balances", async (bool? onlyNonZero, DashboardService service, CancellationToken ct) =>
        TypedResults.Ok(await service.GetBalancesReportAsync(onlyNonZero ?? true, ct)))
    .RequirePermission(Permissions.ReportsView)
    .WithName("GetBalancesReport");
reportsApi.MapGet("/dashboard", async (DashboardService service, CancellationToken ct) =>
        TypedResults.Ok(await service.GetDashboardAsync(ct)))
    .RequireAuthorization()
    .WithName("GetDashboardSummary");
app.MapHub<PrintHub>("/hubs/print");

var printApi = app.MapGroup("/api/print").WithTags("Print").RequirePermission(Permissions.SalesSell);
printApi.MapGet("/terminals", (ITenantContext ctx, IPrintJobDispatcher dispatcher) =>
    ctx.TenantId is { } tenantId
        ? Results.Ok(dispatcher.ListTerminals(tenantId, ctx.BranchId))
        : Results.Unauthorized());
printApi.MapPost("/drawer", async (OpenDrawerRequest req, ITenantContext ctx, IPrintJobDispatcher dispatcher, CancellationToken ct) =>
{
    if (ctx.TenantId is not { } tenantId)
    {
        return Results.Unauthorized();
    }

    var res = await dispatcher.DispatchOpenDrawerAsync(tenantId, ctx.BranchId, req.TerminalName, req.PrinterName, ct);
    return res.IsSuccess ? Results.NoContent() : Results.Problem(title: res.Error!.Message, statusCode: StatusCodes.Status404NotFound);
});
printApi.MapPost("/receipt/{invoiceId:guid}", async (
    Guid invoiceId,
    PrintReceiptApiRequest req,
    ITenantContext ctx,
    GetReceiptDataHandler getReceipt,
    IPrintJobDispatcher dispatcher,
    MarkInvoicePrintedHandler markPrinted,
    CancellationToken ct) =>
{
    if (ctx.TenantId is not { } tenantId)
    {
        return Results.Unauthorized();
    }

    var receiptResult = await getReceipt.Handle(invoiceId, ct);
    if (!receiptResult.IsSuccess)
    {
        return Results.Problem(title: receiptResult.Error!.Message, statusCode: StatusCodes.Status404NotFound);
    }

    var dispatch = await dispatcher.DispatchReceiptAsync(tenantId, ctx.BranchId, req.TerminalName, req.PrinterName, receiptResult.Value!, ct);
    if (!dispatch.IsSuccess)
    {
        return Results.Problem(title: dispatch.Error!.Message, statusCode: StatusCodes.Status404NotFound);
    }

    await markPrinted.Handle(invoiceId, ct);
    return Results.NoContent();
});

// MVC areas (Admin, Identity) before the default route.
app.MapControllerRoute("areas", "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}")
    .WithStaticAssets();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

await app.InitializeDatabaseAsync();
await app.Services.GetRequiredService<IEdgeRuntimeState>().EnsureLoadedAsync();
await app.RunAsync();

public sealed record SystemInfo(string Mode, string Version);
public sealed record OpenDrawerRequest(string TerminalName, string? PrinterName);
public sealed record PrintReceiptApiRequest(string TerminalName, string? PrinterName);

public partial class Program;
