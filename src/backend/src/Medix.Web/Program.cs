using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Medix.Infrastructure;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Modules.Identity;
using Medix.Modules.Platform;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.WebEncoders;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services));

// Arabic (Egypt) for dates and text, but Western digits and "." for decimals so prices
// and quantities typed in forms always parse the same way.
var culture = (CultureInfo)CultureInfo.GetCultureInfo("ar-EG").Clone();
culture.NumberFormat = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
CultureInfo.DefaultThreadCurrentCulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;

// Write Arabic as-is in HTML (default encoder turns every Arabic letter into &#x...;).
builder.Services.Configure<WebEncoderOptions>(o => o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddControllersWithViews(mvc =>
    mvc.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

// Modules. Order matters only for startup migrations (each module registers its own order).
builder.Services.AddMedixInfrastructure(builder.Configuration);
builder.Services.AddPlatformModule(builder.Configuration);
builder.Services.AddIdentityModule(builder.Configuration);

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

// MVC areas (Admin, Identity) before the default route.
app.MapControllerRoute("areas", "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}")
    .WithStaticAssets();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

await app.InitializeDatabaseAsync();
await app.RunAsync();

public sealed record SystemInfo(string Mode, string Version);

public partial class Program;
