using FluentValidation;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Tenancy;
using Medix.Infrastructure.Web;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Features;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Platform.Contracts;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Medix.Modules.Identity;

public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<IdentityDbContext>(configuration, IdentityDbContext.SchemaName, order: 20);

        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddScoped<IUserStampValidator, UserStampValidator>();
        services.AddScoped<INodeTokenValidator, NodeTokenValidator>();
        services.AddScoped<INodeDirectory, NodeDirectory>();
        services.AddScoped<ITenantProvisioner, TenantProvisioner>();
        services.AddScoped<IBranchDirectory, BranchDirectory>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddScoped<IDocumentNumberGenerator, DocumentNumberGenerator>();
        services.AddScoped<IBranchWriterGuard, BranchWriterGuard>();
        services.AddScoped<IActivityLog, ActivityLog>();
        services.AddScoped<IManagerApproval, ManagerApproval>();

        services.AddScoped<SignInHandler>();
        services.AddScoped<LoginHandler>();
        services.AddScoped<RefreshTokenHandler>();
        services.AddScoped<RevokeTokenHandler>();
        services.AddScoped<MeHandler>();

        services.AddScoped<ListBranchesHandler>();
        services.AddScoped<GetBranchHandler>();
        services.AddScoped<CreateBranchHandler>();
        services.AddScoped<UpdateBranchHandler>();

        services.AddScoped<ListRolesHandler>();
        services.AddScoped<GetRoleHandler>();
        services.AddScoped<CreateRoleHandler>();
        services.AddScoped<UpdateRoleHandler>();
        services.AddScoped<DeleteRoleHandler>();

        services.AddScoped<ListUsersHandler>();
        services.AddScoped<GetUserHandler>();
        services.AddScoped<CreateUserHandler>();
        services.AddScoped<UpdateUserHandler>();
        services.AddScoped<ResetPasswordHandler>();
        services.AddScoped<SetPinHandler>();
        services.AddScoped<ListActivityHandler>();

        services.AddScoped<ListNodesHandler>();
        services.AddScoped<CreateNodeActivationHandler>();
        services.AddScoped<RevokeNodeHandler>();

        services.AddScoped<IDataSeeder, IdentitySeeder>();
        services.AddValidatorsFromAssemblyContaining<LoginValidator>(includeInternalTypes: true);

        // Three ways in: /api/* uses JWT bearer, /admin/* uses the platform admin cookie,
        // everything else uses the pharmacy UI cookie.
        services.AddAuthentication(MedixAuth.Scheme)
            .AddPolicyScheme(MedixAuth.Scheme, "Cookie for UI/Admin, bearer for /api", policy =>
                policy.ForwardDefaultSelector = context =>
                {
                    if (MedixAuth.IsApiRequest(context.Request) || MedixAuth.IsHubRequest(context.Request))
                    {
                        return JwtBearerDefaults.AuthenticationScheme;
                    }

                    if (MedixAuth.IsAdminPath(context.Request))
                    {
                        return MedixAuth.AdminCookieScheme;
                    }

                    return CookieAuthenticationDefaults.AuthenticationScheme;
                })
            .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, cookie =>
            {
                cookie.LoginPath = "/account/login";
                cookie.LogoutPath = "/account/logout";
                cookie.AccessDeniedPath = "/account/denied";
                cookie.Cookie.Name = "medix.auth";
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                // Edge serves the branch LAN over plain http, so Secure follows the request.
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                cookie.ExpireTimeSpan = TimeSpan.FromHours(12);
                cookie.SlidingExpiration = true;
                cookie.Events.OnValidatePrincipal = ValidatePharmacyCookieAsync;
            })
            .AddCookie(MedixAuth.AdminCookieScheme, cookie =>
            {
                cookie.LoginPath = "/admin/login";
                cookie.LogoutPath = "/admin/logout";
                cookie.AccessDeniedPath = "/admin/denied";
                cookie.Cookie.Name = "medix.admin";
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                cookie.ExpireTimeSpan = TimeSpan.FromHours(8);
                cookie.SlidingExpiration = true;
                cookie.Events.OnValidatePrincipal = ValidateAdminCookieAsync;
            })
            .AddJwtBearer();

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = jwt.CreateKey(),
                    NameClaimType = MedixClaims.UserName,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
                bearer.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (MedixAuth.IsHubRequest(context.Request)
                            && context.Request.Query.TryGetValue("access_token", out var token)
                            && !string.IsNullOrEmpty(token))
                        {
                            context.Token = token;
                        }

                        return Task.CompletedTask;
                    },
                    OnTokenValidated = ValidateJwtStampAsync,
                };
            });

        return services;
    }

    private static async Task ValidatePharmacyCookieAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        string? stamp = principal?.FindFirst(MedixClaims.SecurityStamp)?.Value;
        bool hasTenant = Guid.TryParse(principal?.FindFirst(MedixClaims.TenantId)?.Value, out var tenantId);
        bool hasUser = Guid.TryParse(principal?.FindFirst(MedixClaims.UserId)?.Value, out var userId);

        if (!hasTenant || !hasUser || string.IsNullOrEmpty(stamp))
        {
            await RejectCookieAsync(context, CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        var validator = context.HttpContext.RequestServices.GetRequiredService<IUserStampValidator>();
        if (!await validator.IsValidAsync(tenantId, userId, stamp, context.HttpContext.RequestAborted))
        {
            await RejectCookieAsync(context, CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }

    private static async Task ValidateAdminCookieAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        bool isAdmin = principal?.HasClaim(MedixClaims.PlatformAdmin, "true") == true;
        string? stamp = principal?.FindFirst(MedixClaims.SecurityStamp)?.Value;
        bool hasId = Guid.TryParse(principal?.FindFirst(MedixClaims.UserId)?.Value, out var adminId);

        if (!isAdmin || !hasId || string.IsNullOrEmpty(stamp))
        {
            await RejectCookieAsync(context, MedixAuth.AdminCookieScheme);
            return;
        }

        var validator = context.HttpContext.RequestServices.GetRequiredService<IPlatformAdminStampValidator>();
        if (!await validator.IsValidAsync(adminId, stamp, context.HttpContext.RequestAborted))
        {
            await RejectCookieAsync(context, MedixAuth.AdminCookieScheme);
        }
    }

    private static async Task RejectCookieAsync(CookieValidatePrincipalContext context, string scheme)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(scheme);
    }

    private static async Task ValidateJwtStampAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;
        string? stamp = principal?.FindFirst(MedixClaims.SecurityStamp)?.Value;
        bool hasUser = Guid.TryParse(principal?.FindFirst(MedixClaims.UserId)?.Value, out var userId);

        var sp = context.HttpContext.RequestServices;
        var ct = context.HttpContext.RequestAborted;

        if (principal?.HasClaim(MedixClaims.NodeToken, "true") == true)
        {
            if (!Guid.TryParse(principal.FindFirst(MedixClaims.TenantId)?.Value, out var nodeTenantId)
                || !Guid.TryParse(principal.FindFirst(MedixClaims.NodeId)?.Value, out var nodeId))
            {
                context.Fail("Missing node claims.");
                return;
            }

            var nodeValidator = sp.GetRequiredService<INodeTokenValidator>();
            if (!await nodeValidator.IsActiveAsync(nodeTenantId, nodeId, ct))
            {
                context.Fail("Node is not active.");
            }

            return;
        }

        if (!hasUser || string.IsNullOrEmpty(stamp))
        {
            context.Fail("Missing identity claims.");
            return;
        }

        if (principal?.HasClaim(MedixClaims.PlatformAdmin, "true") == true)
        {
            var adminValidator = sp.GetRequiredService<IPlatformAdminStampValidator>();
            if (!await adminValidator.IsValidAsync(userId, stamp, ct))
            {
                context.Fail("Invalid security stamp.");
            }

            return;
        }

        if (!Guid.TryParse(principal?.FindFirst(MedixClaims.TenantId)?.Value, out var tenantId))
        {
            context.Fail("Missing tenant claim.");
            return;
        }

        var userValidator = sp.GetRequiredService<IUserStampValidator>();
        if (!await userValidator.IsValidAsync(tenantId, userId, stamp, ct))
        {
            context.Fail("Invalid security stamp.");
        }
    }

    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/identity").WithTags("Identity");

        group.MapPost("/login", async (LoginRequest request, LoginHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<LoginRequest>()
            .AllowAnonymous()
            .Produces<LoginResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("Login");

        group.MapPost("/refresh", async (RefreshTokenRequest request, RefreshTokenHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<RefreshTokenRequest>()
            .AllowAnonymous()
            .Produces<LoginResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithName("RefreshToken");

        group.MapPost("/logout", async (RevokeTokenRequest request, RevokeTokenHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToNoContentResult())
            .WithValidation<RevokeTokenRequest>()
            .AllowAnonymous()
            .WithName("Logout");

        group.MapGet("/me", async (MeHandler handler, CancellationToken ct) =>
                (await handler.Handle(ct)).ToHttpResult())
            .RequireAuthorization()
            .Produces<UserProfile>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("GetMe");

        var branches = group.MapGroup("/branches").RequirePermission(Permissions.SettingsManage);
        branches.MapGet("/", async (ListBranchesHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(ct)))
            .WithName("ListBranches");
        branches.MapGet("/{id:guid}", async (Guid id, GetBranchHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetBranch");
        branches.MapPost("/", async (CreateBranchRequest request, CreateBranchHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateBranchRequest>()
            .WithName("CreateBranch");
        branches.MapPut("/{id:guid}", async (Guid id, UpdateBranchRequest request, UpdateBranchHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<UpdateBranchRequest>()
            .WithName("UpdateBranch");

        var roles = group.MapGroup("/roles").RequirePermission(Permissions.UsersManage);
        roles.MapGet("/", async (ListRolesHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(ct)))
            .WithName("ListRoles");
        roles.MapGet("/{id:guid}", async (Guid id, GetRoleHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetRole");
        roles.MapPost("/", async (CreateRoleRequest request, CreateRoleHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateRoleRequest>()
            .WithName("CreateRole");
        roles.MapPut("/{id:guid}", async (Guid id, UpdateRoleRequest request, UpdateRoleHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<UpdateRoleRequest>()
            .WithName("UpdateRole");
        roles.MapDelete("/{id:guid}", async (Guid id, DeleteRoleHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToNoContentResult())
            .WithName("DeleteRole");

        var users = group.MapGroup("/users").RequirePermission(Permissions.UsersManage);
        users.MapGet("/", async (ListUsersHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(ct)))
            .WithName("ListUsers");
        users.MapGet("/{id:guid}", async (Guid id, GetUserHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToHttpResult())
            .WithName("GetUser");
        users.MapPost("/", async (CreateUserRequest request, CreateUserHandler handler, CancellationToken ct) =>
                (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateUserRequest>()
            .WithName("CreateUser");
        users.MapPut("/{id:guid}", async (Guid id, UpdateUserRequest request, UpdateUserHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToHttpResult())
            .WithValidation<UpdateUserRequest>()
            .WithName("UpdateUser");
        users.MapPost("/{id:guid}/reset-password", async (Guid id, ResetPasswordRequest request, ResetPasswordHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToNoContentResult())
            .WithValidation<ResetPasswordRequest>()
            .WithName("ResetUserPassword");
        users.MapPost("/{id:guid}/pin", async (Guid id, SetPinRequest request, SetPinHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, request, ct)).ToNoContentResult())
            .WithName("SetUserPin");

        app.MapGet("/api/reports/activity", async (DateOnly? from, DateOnly? to, Guid? branchId, Guid? userId, string? action, int? page, int? pageSize, ListActivityHandler handler, TimeProvider clock, CancellationToken ct) =>
            {
                var today = CairoTime.Today(clock.GetUtcNow());
                return TypedResults.Ok(await handler.Handle(from ?? today, to ?? today, branchId, userId, action, page ?? 1, pageSize ?? 50, ct));
            })
            .RequirePermission(Permissions.ReportsView)
            .WithTags("Reports")
            .WithName("ListActivity");

        var nodes = group.MapGroup("/nodes").RequirePermission(Permissions.SettingsManage);
        nodes.MapGet("/", async (IOptions<MedixOptions> opts, ListNodesHandler handler, CancellationToken ct) =>
                opts.Value.Mode == AppMode.Edge
                    ? Results.NotFound()
                    : TypedResults.Ok(await handler.Handle(ct)))
            .WithName("ListEdgeNodes");
        nodes.MapPost("/", async (CreateNodeActivationRequest request, IOptions<MedixOptions> opts, CreateNodeActivationHandler handler, CancellationToken ct) =>
                opts.Value.Mode == AppMode.Edge
                    ? Results.NotFound()
                    : (await handler.Handle(request, ct)).ToHttpResult())
            .WithValidation<CreateNodeActivationRequest>()
            .WithName("CreateEdgeNodeActivation");
        nodes.MapPost("/{id:guid}/revoke", async (Guid id, IOptions<MedixOptions> opts, RevokeNodeHandler handler, CancellationToken ct) =>
                opts.Value.Mode == AppMode.Edge
                    ? Results.NotFound()
                    : (await handler.Handle(id, ct)).ToNoContentResult())
            .WithName("RevokeEdgeNode");

        return app;
    }
}

/// <summary>Seeds the 4 system template roles plus the demo tenant's main branch and owner user.</summary>
internal sealed class IdentitySeeder(
    IdentityDbContext db,
    ITenantDirectory tenants,
    IPasswordHasher<User> passwordHasher,
    IConfiguration configuration,
    ILogger<IdentitySeeder> logger) : IDataSeeder
{
    public int Order => 20;

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await SeedSystemRolesAsync(cancellationToken);
        await SeedDemoTenantIdentityAsync(cancellationToken);
    }

    private async Task SeedSystemRolesAsync(CancellationToken ct)
    {
        (string Name, string Description, string[] Permissions)[] templates =
        [
            ("Owner", "مالك الصيدلية — كل الصلاحيات", [.. Permissions.AllCodes.Order()]),
            ("Manager", "مدير فرع",
            [
                Permissions.CatalogView, Permissions.CatalogManage,
                Permissions.PurchasingView, Permissions.PurchasingPost, Permissions.PurchasingReturn,
                Permissions.InventoryView, Permissions.InventoryAdjust, Permissions.InventoryCount,
                Permissions.SalesSell, Permissions.SalesDiscount, Permissions.SalesPriceOverride,
                Permissions.SalesReturn, Permissions.SalesReturnNoInvoice,
                Permissions.CustomersManage, Permissions.CustomersCredit,
                Permissions.TreasuryShift, Permissions.TreasuryViewAllShifts,
                Permissions.ReportsView, Permissions.ReportsProfit,
            ]),
            ("Pharmacist", "صيدلي",
            [
                Permissions.CatalogView,
                Permissions.PurchasingView,
                Permissions.InventoryView, Permissions.InventoryCount,
                Permissions.SalesSell, Permissions.SalesDiscount, Permissions.SalesReturn,
                Permissions.CustomersManage, Permissions.CustomersCredit,
                Permissions.TreasuryShift,
                Permissions.ReportsView,
            ]),
            ("Cashier", "كاشير",
            [
                Permissions.CatalogView,
                Permissions.InventoryView,
                Permissions.SalesSell,
                Permissions.TreasuryShift,
            ]),
        ];

        var existingNames = await db.Roles.IgnoreQueryFilters()
            .Where(r => r.TenantId == null && r.IsSystem && !r.IsDeleted)
            .Select(r => r.Name)
            .ToListAsync(ct);

        bool added = false;
        foreach (var (name, description, permissions) in templates)
        {
            if (existingNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            db.Roles.Add(new Role
            {
                TenantId = null,
                Name = name,
                Description = description,
                IsSystem = true,
                Permissions = permissions.Select(p => new RolePermission { Permission = p }).ToList(),
            });
            added = true;
        }

        if (added)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded system template roles");
        }
    }

    private async Task SeedDemoTenantIdentityAsync(CancellationToken ct)
    {
        string? slug = configuration["Seed:TenantSlug"];
        string? userName = configuration["Seed:AdminUserName"];
        string? password = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(slug))
        {
            return;
        }

        var tenant = await tenants.FindBySlugAsync(slug, ct);
        if (tenant is null)
        {
            return;
        }

        using var scope = TenantScope.Begin(tenant.Id);

        var mainBranch = await db.Branches.FirstOrDefaultAsync(b => b.IsMain, ct);
        if (mainBranch is null)
        {
            mainBranch = new Branch
            {
                Code = "B01",
                Name = "الفرع الرئيسي",
                IsMain = true,
                IsActive = true,
            };
            db.Branches.Add(mainBranch);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded main branch B01 for tenant {Slug}", slug);
        }

        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        string normalized = User.NormalizeUserName(userName);
        var user = await db.Users.Include(u => u.UserBranches)
            .FirstOrDefaultAsync(u => u.UserName == normalized, ct);

        if (user is null)
        {
            user = new User
            {
                UserName = normalized,
                FullName = configuration["Seed:AdminFullName"] ?? "مدير الصيدلية",
                IsOwner = true,
                DefaultBranchId = mainBranch.Id,
                UserBranches = [new UserBranch { BranchId = mainBranch.Id }],
            };
            user.PasswordHash = passwordHasher.HashPassword(user, password);
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded owner user {UserName} for tenant {Slug}", normalized, slug);
        }
        else if (user.DefaultBranchId is null)
        {
            user.DefaultBranchId = mainBranch.Id;
            if (!user.UserBranches.Any(ub => ub.BranchId == mainBranch.Id))
            {
                user.UserBranches.Add(new UserBranch { UserId = user.Id, BranchId = mainBranch.Id });
            }

            await db.SaveChangesAsync(ct);
        }
    }
}
