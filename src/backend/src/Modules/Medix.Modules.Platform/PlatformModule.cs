using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Web;
using Medix.Modules.Platform.Contracts;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Platform.Features;
using Medix.Modules.Platform.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Platform;

public static class PlatformModule
{
    public static IServiceCollection AddPlatformModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<PlatformDbContext>(configuration, PlatformDbContext.SchemaName, order: 10);
        services.AddScoped<ITenantDirectory, TenantDirectory>();
        services.AddScoped<IMasterDrugCatalog, MasterDrugCatalog>();
        services.AddSingleton<IPasswordHasher<PlatformAdmin>, PasswordHasher<PlatformAdmin>>();
        services.AddScoped<IPlatformAdminStampValidator, PlatformAdminStampValidator>();

        services.AddScoped<PlatformAdminSignInHandler>();
        services.AddScoped<PlatformAdminLoginHandler>();
        services.AddScoped<PlatformDashboardHandler>();
        services.AddScoped<ListPlansHandler>();
        services.AddScoped<GetPlanHandler>();
        services.AddScoped<CreatePlanHandler>();
        services.AddScoped<UpdatePlanHandler>();
        services.AddScoped<ListTenantsHandler>();
        services.AddScoped<GetTenantHandler>();
        services.AddScoped<CreateTenantHandler>();
        services.AddScoped<UpdateTenantHandler>();
        services.AddScoped<ListTenantSubscriptionsHandler>();
        services.AddScoped<UpsertSubscriptionHandler>();
        services.AddScoped<ListMasterDrugsHandler>();
        services.AddScoped<GetMasterDrugHandler>();
        services.AddScoped<CreateMasterDrugHandler>();
        services.AddScoped<UpdateMasterDrugHandler>();
        services.AddScoped<ImportMasterDrugsHandler>();

        services.AddValidatorsFromAssemblyContaining<PlatformAdminLoginValidator>(includeInternalTypes: true);
        services.AddScoped<IDataSeeder, PlatformSeeder>();
        return services;
    }

    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/platform")
            .WithTags("Platform")
            .AddEndpointFilter(async (context, next) =>
            {
                var options = context.HttpContext.RequestServices.GetRequiredService<IOptions<MedixOptions>>().Value;
                if (options.Mode == AppMode.Edge)
                {
                    return TypedResults.NotFound();
                }

                return await next(context);
            });

        group.MapPost("/login", async (PlatformAdminLoginRequest request, PlatformAdminLoginHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<PlatformAdminLoginRequest>()
            .AllowAnonymous()
            .Produces<PlatformAdminLoginResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("PlatformAdminLogin");

        var admin = group.MapGroup("").RequireAuthorization(MedixPolicies.PlatformAdmin);

        admin.MapGet("/dashboard", async (PlatformDashboardHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(ct)))
            .WithName("PlatformDashboard");

        admin.MapGet("/plans", async (ListPlansHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(ct)))
            .WithName("ListPlans");

        admin.MapGet("/plans/{id:guid}", async (Guid id, GetPlanHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetPlan");

        admin.MapPost("/plans", async (CreatePlanRequest request, CreatePlanHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreatePlanRequest>()
            .WithName("CreatePlan");

        admin.MapPut("/plans/{id:guid}", async (Guid id, UpdatePlanRequest request, UpdatePlanHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<UpdatePlanRequest>()
            .WithName("UpdatePlan");

        admin.MapGet("/tenants", async (string? search, string? status, ListTenantsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(search, status, ct)))
            .WithName("ListTenants");

        admin.MapGet("/tenants/{id:guid}", async (Guid id, GetTenantHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetTenant");

        admin.MapPost("/tenants", async (CreateTenantRequest request, CreateTenantHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateTenantRequest>()
            .WithName("CreateTenant");

        admin.MapPut("/tenants/{id:guid}", async (Guid id, UpdateTenantRequest request, UpdateTenantHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<UpdateTenantRequest>()
            .WithName("UpdateTenant");

        admin.MapGet("/tenants/{tenantId:guid}/subscriptions", async (Guid tenantId, ListTenantSubscriptionsHandler handler, CancellationToken ct) =>
                (await handler.Handle(tenantId, ct)).ToHttpResult())
            .WithName("ListTenantSubscriptions");

        admin.MapPost("/tenants/{tenantId:guid}/subscriptions", async (Guid tenantId, UpsertSubscriptionRequest request, UpsertSubscriptionHandler handler, CancellationToken ct) =>
                (await handler.Handle(tenantId, request, ct)).ToHttpResult())
            .WithValidation<UpsertSubscriptionRequest>()
            .WithName("UpsertTenantSubscription");

        admin.MapGet("/master-drugs", async (string? search, string? productType, bool? activeOnly, int? page, int? pageSize, ListMasterDrugsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(search, productType, activeOnly, page ?? 1, pageSize ?? 50, ct)))
            .WithName("ListMasterDrugs");

        admin.MapGet("/master-drugs/template", () =>
                Results.File(
                    MasterDrugTemplateGenerator.BuildXlsx(),
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    "medix-master-drugs-template.xlsx"))
            .WithName("DownloadMasterDrugsTemplate");

        admin.MapPost("/master-drugs/import", async (IFormFile file, ImportMasterDrugsHandler handler, CancellationToken ct) =>
            {
                if (file is null || file.Length == 0)
                {
                    return Error.Validation("platform.empty_file", "اختر ملف Excel أو CSV").ToProblem();
                }

                await using var stream = file.OpenReadStream();
                return (await handler.Handle(stream, file.FileName, ct)).ToHttpResult();
            })
            .DisableAntiforgery()
            .WithName("ImportMasterDrugs");

        admin.MapGet("/master-drugs/{id:guid}", async (Guid id, GetMasterDrugHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetMasterDrug");

        admin.MapPost("/master-drugs", async (CreateMasterDrugRequest request, CreateMasterDrugHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateMasterDrugRequest>()
            .WithName("CreateMasterDrug");

        admin.MapPut("/master-drugs/{id:guid}", async (Guid id, UpdateMasterDrugRequest request, UpdateMasterDrugHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<UpdateMasterDrugRequest>()
            .WithName("UpdateMasterDrug");

        return app;
    }
}

internal sealed class TenantDirectory(PlatformDbContext db) : ITenantDirectory
{
    public Task<TenantSummary?> FindBySlugAsync(string slug, CancellationToken cancellationToken)
    {
        string normalized = slug.Trim().ToLowerInvariant();
        return Project(db.Tenants.Where(t => t.Slug == normalized)).FirstOrDefaultAsync(cancellationToken);
    }

    public Task<TenantSummary?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Project(db.Tenants.Where(t => t.Id == id)).FirstOrDefaultAsync(cancellationToken);

    public async Task<int?> GetMaxBranchesAsync(Guid tenantId, CancellationToken cancellationToken) =>
        await db.Subscriptions.AsNoTracking()
            .Where(s => s.TenantId == tenantId
                && (s.Status == SubscriptionStatus.Trial || s.Status == SubscriptionStatus.Active))
            .OrderByDescending(s => s.CurrentPeriodEnd)
            .Select(s => s.Plan!.MaxBranches)
            .FirstOrDefaultAsync(cancellationToken);

    // Filter first, then project: EF cannot translate predicates on the projected record.
    private static IQueryable<TenantSummary> Project(IQueryable<Tenant> tenants) =>
        tenants.AsNoTracking().Select(t => new TenantSummary(
            t.Id,
            t.Slug,
            t.NameAr,
            t.NameEn,
            t.Status,
            t.Status == TenantStatus.Trial || t.Status == TenantStatus.Active));
}

/// <summary>Seeds default plans, the dev tenant (+ trial subscription), and optional dev platform admin.</summary>
internal sealed class PlatformSeeder(
    PlatformDbContext db,
    IPasswordHasher<PlatformAdmin> passwordHasher,
    IConfiguration configuration,
    TimeProvider clock,
    ILogger<PlatformSeeder> logger) : IDataSeeder
{
    public int Order => 10;

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await SeedPlansAsync(cancellationToken);
        await SeedMasterDrugsAsync(cancellationToken);
        await SeedTenantAsync(cancellationToken);
        await SeedPlatformAdminAsync(cancellationToken);
    }

    private async Task SeedMasterDrugsAsync(CancellationToken ct)
    {
        if (await db.MasterDrugs.AnyAsync(ct))
        {
            return;
        }

        (string Code, string Ar, string En, string Generic, string Strength, string Form, string Mfg, string Pack, decimal Price, int? Strips, int? PerStrip, string Barcode)[] samples =
        [
            ("MED-001", "بانادول إكسترا", "Panadol Extra", "Paracetamol + Caffeine", "500mg/65mg", "Tablet", "GSK", "2 strips x 12 tabs", 45m, 2, 12, "6221000010011"),
            ("MED-002", "أوجمنتين 1 جم", "Augmentin 1g", "Amoxicillin + Clavulanic Acid", "1g", "Tablet", "GSK", "2 strips x 7 tabs", 145m, 2, 7, "6221000010028"),
            ("MED-003", "كتافلام 50 مجم", "Cataflam 50mg", "Diclofenac Potassium", "50mg", "Tablet", "Novartis", "2 strips x 10 tabs", 68m, 2, 10, "6221000010035"),
            ("MED-004", "أنتينال 200 مجم", "Antinal 200mg", "Nifuroxazide", "200mg", "Capsule", "Amoun", "2 strips x 12 caps", 52m, 2, 12, "6221000010042"),
            ("MED-005", "كونجستال", "Congestal", "Paracetamol + Chlorpheniramine + Pseudoephedrine", "650mg/4mg/60mg", "Tablet", "Sigma", "2 strips x 10 tabs", 42m, 2, 10, "6221000010059"),
        ];

        foreach (var s in samples)
        {
            var units = UnitTemplateHelper.BuildFromShorthand("علبة", s.Strips, s.PerStrip);
            var drug = new MasterDrug
            {
                Code = s.Code,
                TradeNameAr = s.Ar,
                TradeNameEn = s.En,
                GenericName = s.Generic,
                Strength = s.Strength,
                DosageForm = s.Form,
                Manufacturer = s.Mfg,
                PackDescription = s.Pack,
                UnitsTemplate = UnitTemplateHelper.Serialize(units),
                OfficialPrice = s.Price,
                ProductType = ProductTypes.Drug,
                RequiresPrescription = s.Code == "MED-002",
                IsActive = true,
                Barcodes = [new MasterDrugBarcode { Barcode = s.Barcode, UnitFactor = units.Max(u => u.Factor) }],
            };
            drug.RebuildSearchText();
            db.MasterDrugs.Add(drug);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Seeded {Count} sample master drugs", samples.Length);
    }

    private async Task SeedPlansAsync(CancellationToken ct)
    {
        Plan[] defaults =
        [
            new()
            {
                Code = "basic",
                NameAr = "أساسي",
                NameEn = "Basic",
                MaxBranches = 1,
                Features = """{"customerCredit":true,"storefrontOrders":false}""",
                MonthlyPricePerBranch = 500m,
            },
            new()
            {
                Code = "pro",
                NameAr = "احترافي",
                NameEn = "Pro",
                MaxBranches = 3,
                Features = """{"customerCredit":true,"storefrontOrders":true}""",
                MonthlyPricePerBranch = 900m,
            },
            new()
            {
                Code = "chain",
                NameAr = "سلاسل",
                NameEn = "Chain",
                MaxBranches = null,
                Features = """{"customerCredit":true,"storefrontOrders":true,"multiBranch":true}""",
                MonthlyPricePerBranch = 1400m,
            },
        ];

        var existingCodes = await db.Plans.Select(p => p.Code).ToListAsync(ct);
        bool added = false;
        foreach (var plan in defaults)
        {
            if (!existingCodes.Contains(plan.Code, StringComparer.OrdinalIgnoreCase))
            {
                db.Plans.Add(plan);
                added = true;
            }
        }

        if (added)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded default subscription plans");
        }
    }

    private async Task SeedTenantAsync(CancellationToken ct)
    {
        string? slug = configuration["Seed:TenantSlug"];
        if (string.IsNullOrWhiteSpace(slug))
        {
            return;
        }

        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Slug == slug, ct);
        if (tenant is null)
        {
            tenant = new Tenant
            {
                Slug = slug,
                NameAr = configuration["Seed:TenantNameAr"] ?? "صيدلية تجريبية",
                NameEn = configuration["Seed:TenantNameEn"],
                Status = TenantStatus.Trial,
            };
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded tenant {Slug}", slug);
        }

        if (!await db.Subscriptions.AnyAsync(s => s.TenantId == tenant.Id, ct))
        {
            var proPlan = await db.Plans.FirstOrDefaultAsync(p => p.Code == "pro", ct);
            if (proPlan is not null)
            {
                var now = clock.GetUtcNow();
                db.Subscriptions.Add(new Subscription
                {
                    TenantId = tenant.Id,
                    PlanId = proPlan.Id,
                    Status = SubscriptionStatus.Trial,
                    TrialEndsAt = now.AddDays(30),
                    CurrentPeriodStart = now,
                    CurrentPeriodEnd = now.AddDays(30),
                    BranchesCount = 1,
                });
                await db.SaveChangesAsync(ct);
            }
        }
    }

    private async Task SeedPlatformAdminAsync(CancellationToken ct)
    {
        string? userName = configuration["Seed:PlatformAdminUserName"];
        string? password = configuration["Seed:PlatformAdminPassword"];
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        string normalized = PlatformAdmin.NormalizeUserName(userName);
        if (await db.PlatformAdmins.AnyAsync(a => a.UserName == normalized, ct))
        {
            return;
        }

        var admin = new PlatformAdmin
        {
            UserName = normalized,
            FullName = configuration["Seed:PlatformAdminFullName"] ?? "مدير المنصة",
        };
        admin.PasswordHash = passwordHasher.HashPassword(admin, password);
        db.PlatformAdmins.Add(admin);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Seeded platform admin {UserName}", normalized);
    }
}
