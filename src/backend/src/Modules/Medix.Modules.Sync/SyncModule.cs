using System.Security.Claims;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Tenancy;
using Medix.Infrastructure.Web;
using Medix.Modules.Sync.Features;
using Medix.Modules.Sync.Infrastructure;
using Medix.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Sync;

public static class SyncModule
{
    public static IServiceCollection AddSyncModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SyncDbContext>(configuration, SyncDbContext.SchemaName, order: 90);

        services.AddSingleton<SyncTrigger>();
        services.AddSingleton<ISyncTrigger>(sp => sp.GetRequiredService<SyncTrigger>());
        services.AddSingleton<IEdgeRuntimeState, EdgeRuntimeState>();
        services.AddSingleton<ILicenceGuard, EdgeLicenceGuard>();
        services.AddSingleton<IOutboxCollector, OutboxEntityCollector>();
        services.AddSingleton<LicenceKeyProvider>();
        services.AddSingleton<DatabaseBackupService>();
        services.AddSingleton<CloudReleaseService>();

        services.AddHttpClient(EdgeSyncCoordinator.HttpClientName);

        services.AddScoped<SyncApplier>();
        services.AddScoped<CloudSyncService>();
        services.AddScoped<EdgeSyncCoordinator>();
        services.AddScoped<EdgeUpdateService>();
        services.AddScoped<GetSyncStatusHandler>();
        services.AddScoped<ListOutboxHandler>();
        services.AddScoped<RetryOutboxHandler>();
        services.AddScoped<ListConflictsHandler>();
        services.AddScoped<ReviewConflictHandler>();

        services.AddHostedService<SyncWorker>();
        services.AddHostedService<DatabaseBackupWorker>();
        services.AddHostedService<AutoUpdateWorker>();
        return services;
    }

    public static IEndpointRouteBuilder MapSyncEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/sync").WithTags("Sync");

        // --- Cloud Sync Protocol endpoints ---

        group.MapPost("/activate", async (
                HttpContext http,
                ActivateNodeApiRequest req,
                IOptions<MedixOptions> opts,
                CloudSyncService cloud,
                CancellationToken ct) =>
            {
                if (opts.Value.Mode == AppMode.Edge) return Results.NotFound();
                if (!CheckProtocol(http, cloud, out var err)) return err!;
                return (await cloud.ActivateAsync(req, ct)).ToHttpResult();
            })
            .AllowAnonymous()
            .WithName("SyncActivateNode");

        group.MapPost("/token", async (
                HttpContext http,
                NodeTokenApiRequest req,
                IOptions<MedixOptions> opts,
                CloudSyncService cloud,
                CancellationToken ct) =>
            {
                if (opts.Value.Mode == AppMode.Edge) return Results.NotFound();
                if (!CheckProtocol(http, cloud, out var err)) return err!;
                return (await cloud.IssueNodeTokenAsync(req, ct)).ToHttpResult();
            })
            .AllowAnonymous()
            .WithName("SyncIssueNodeToken");

        var nodeApi = group.MapGroup("").RequireAuthorization(MedixPolicies.SyncNode);

        nodeApi.MapGet("/heartbeat", async (
                HttpContext http,
                string? appVersion,
                int? pendingOutboxCount,
                DateTimeOffset? clientTimeUtc,
                IOptions<MedixOptions> opts,
                CloudSyncService cloud,
                CancellationToken ct) =>
            {
                if (opts.Value.Mode == AppMode.Edge) return Results.NotFound();
                if (!CheckProtocol(http, cloud, out var err)) return err!;
                if (!TryReadNodeClaims(http.User, out var nodeId, out var tenantId, out var branchId))
                    return Results.Unauthorized();

                return (await cloud.HeartbeatAsync(
                    nodeId, tenantId, branchId, appVersion, pendingOutboxCount ?? 0, clientTimeUtc, ct)).ToHttpResult();
            })
            .WithName("SyncHeartbeat");

        nodeApi.MapPost("/push", async (
                HttpContext http,
                PushBatchApiRequest req,
                IOptions<MedixOptions> opts,
                CloudSyncService cloud,
                CancellationToken ct) =>
            {
                if (opts.Value.Mode == AppMode.Edge) return Results.NotFound();
                if (!CheckProtocol(http, cloud, out var err)) return err!;
                if (!TryReadNodeClaims(http.User, out var nodeId, out var tenantId, out var branchId))
                    return Results.Unauthorized();

                return TypedResults.Ok(await cloud.PushAsync(nodeId, tenantId, branchId, req, ct));
            })
            .WithName("SyncPush");

        nodeApi.MapGet("/pull", async (
                HttpContext http,
                string stream,
                long? cursor,
                int? limit,
                IOptions<MedixOptions> opts,
                CloudSyncService cloud,
                CancellationToken ct) =>
            {
                if (opts.Value.Mode == AppMode.Edge) return Results.NotFound();
                if (!CheckProtocol(http, cloud, out var err)) return err!;
                if (!TryReadNodeClaims(http.User, out var nodeId, out var tenantId, out _))
                    return Results.Unauthorized();

                return (await cloud.PullAsync(nodeId, tenantId, stream, cursor ?? 0, limit ?? 1000, ct)).ToHttpResult();
            })
            .WithName("SyncPull");

        nodeApi.MapGet("/bootstrap", async (
                HttpContext http,
                string part,
                IOptions<MedixOptions> opts,
                CloudSyncService cloud,
                CancellationToken ct) =>
            {
                if (opts.Value.Mode == AppMode.Edge) return Results.NotFound();
                if (!CheckProtocol(http, cloud, out var err)) return err!;
                if (!TryReadNodeClaims(http.User, out _, out var tenantId, out var branchId))
                    return Results.Unauthorized();

                return (await cloud.BootstrapAsync(tenantId, branchId, part, ct)).ToHttpResult();
            })
            .WithName("SyncBootstrap");

        // --- Status & Conflicts (Cloud + Edge) ---

        group.MapGet("/status", async (GetSyncStatusHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(ct)))
            .RequireAuthorization()
            .WithName("GetSyncStatus");

        group.MapGet("/conflicts", async (bool? onlyUnreviewed, ListConflictsHandler handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.Handle(onlyUnreviewed ?? false, ct)))
            .RequirePermission(Permissions.SettingsManage)
            .WithName("ListSyncConflicts");

        group.MapPost("/conflicts/{id:guid}/review", async (Guid id, ReviewConflictHandler handler, CancellationToken ct) =>
                (await handler.Handle(id, ct)).ToNoContentResult())
            .RequirePermission(Permissions.SettingsManage)
            .WithName("ReviewSyncConflict");

        // --- Edge local control endpoints ---

        group.MapPost("/edge/activate", async (
                HttpContext http,
                EdgeLocalActivateRequest req,
                IOptions<MedixOptions> opts,
                IEdgeRuntimeState edgeState,
                EdgeSyncCoordinator coordinator,
                CancellationToken ct) =>
            {
                if (opts.Value.Mode != AppMode.Edge) return Results.NotFound();
                await edgeState.EnsureLoadedAsync(ct);

                // Allow anonymous activation ONLY on a fresh unactivated Edge node.
                if (edgeState.IsActivated && http.User.Identity?.IsAuthenticated != true)
                {
                    return Results.Unauthorized();
                }

                if (edgeState.IsActivated
                    && !http.User.HasClaim(MedixClaims.IsOwner, "true")
                    && !http.User.HasClaim(MedixClaims.Permission, Permissions.SettingsManage))
                {
                    return Results.Forbid();
                }

                return (await coordinator.ActivateAndBootstrapAsync(req.CloudUrl, req.ActivationCode, req.NodeName, ct)).ToNoContentResult();
            })
            .AllowAnonymous()
            .WithName("EdgeLocalActivate");

        group.MapPost("/edge/run", async (
                IOptions<MedixOptions> opts,
                EdgeSyncCoordinator coordinator,
                CancellationToken ct) =>
                opts.Value.Mode != AppMode.Edge
                    ? Results.NotFound()
                    : TypedResults.Ok(await coordinator.RunSyncCycleAsync(ct)))
            .RequireAuthorization()
            .WithName("EdgeRunSync");

        group.MapPost("/edge/outbox/{seq:long}/retry", async (
                long seq,
                IOptions<MedixOptions> opts,
                RetryOutboxHandler handler,
                CancellationToken ct) =>
                opts.Value.Mode != AppMode.Edge
                    ? Results.NotFound()
                    : (await handler.Handle(seq, ct)).ToNoContentResult())
            .RequirePermission(Permissions.SettingsManage)
            .WithName("EdgeRetryOutbox");

        // --- Cloud release distribution endpoints (for Edge auto-update) ---

        var releases = nodeApi.MapGroup("/releases");
        releases.MapGet("/latest", (IOptions<MedixOptions> opts, CloudReleaseService rel) =>
            {
                if (opts.Value.Mode == AppMode.Edge) return Results.NotFound();
                var manifest = rel.GetLatestManifest();
                return manifest is null ? Results.NotFound() : Results.Ok(manifest);
            })
            .WithName("GetLatestEdgeRelease");

        releases.MapGet("/download/{fileName}", (string fileName, IOptions<MedixOptions> opts, CloudReleaseService rel) =>
            {
                if (opts.Value.Mode == AppMode.Edge) return Results.NotFound();
                if (!rel.TryResolvePackagePath(fileName, out string fullPath))
                {
                    return Results.Problem(
                        title: "Invalid release package file name.",
                        statusCode: StatusCodes.Status400BadRequest,
                        extensions: new Dictionary<string, object?> { ["code"] = "update.invalid_file_name" });
                }

                return !File.Exists(fullPath)
                    ? Results.NotFound()
                    : Results.File(fullPath, "application/zip", Path.GetFileName(fullPath));
            })
            .WithName("DownloadEdgeRelease");

        // --- Edge local update endpoints ---

        var edgeUpdate = group.MapGroup("/edge/update").RequirePermission(Permissions.SettingsManage);
        edgeUpdate.MapGet("/status", async (IOptions<MedixOptions> opts, EdgeUpdateService updater, CancellationToken ct) =>
                opts.Value.Mode != AppMode.Edge
                    ? Results.NotFound()
                    : TypedResults.Ok(await updater.GetStatusAsync(ct)))
            .WithName("EdgeUpdateStatus");
        edgeUpdate.MapPost("/check", async (IOptions<MedixOptions> opts, EdgeUpdateService updater, CancellationToken ct) =>
                opts.Value.Mode != AppMode.Edge
                    ? Results.NotFound()
                    : (await updater.CheckAndStageAsync(ct)).ToHttpResult())
            .WithName("EdgeUpdateCheck");

        // --- Local database backup endpoints ---

        var backups = app.MapGroup("/api/system/backups").WithTags("System").RequirePermission(Permissions.SettingsManage);
        backups.MapGet("/", (DatabaseBackupService svc) => TypedResults.Ok(svc.GetStatus()))
            .WithName("GetBackupStatus");
        backups.MapPost("/run", async (DatabaseBackupService svc, CancellationToken ct) =>
                (await svc.RunBackupAsync(ct)).ToHttpResult())
            .WithName("RunDatabaseBackup");

        return app;
    }

    private static bool CheckProtocol(HttpContext http, CloudSyncService cloud, out IResult? errorResult)
    {
        string? raw = http.Request.Headers[CloudSyncService.ProtocolHeader].FirstOrDefault();
        if (cloud.IsSupportedProtocol(raw, out _))
        {
            errorResult = null;
            return true;
        }

        errorResult = Results.Problem(
            title: "Unsupported sync protocol version.",
            detail: $"Missing or unsupported {CloudSyncService.ProtocolHeader} header.",
            statusCode: StatusCodes.Status426UpgradeRequired,
            extensions: new Dictionary<string, object?> { ["code"] = "sync.unsupported_protocol_version" });
        return false;
    }

    private static bool TryReadNodeClaims(ClaimsPrincipal user, out Guid nodeId, out Guid tenantId, out Guid branchId)
    {
        nodeId = Guid.Empty;
        tenantId = Guid.Empty;
        branchId = Guid.Empty;
        return Guid.TryParse(user.FindFirst(MedixClaims.NodeId)?.Value, out nodeId)
               && Guid.TryParse(user.FindFirst(MedixClaims.TenantId)?.Value, out tenantId)
               && Guid.TryParse(user.FindFirst(MedixClaims.BranchId)?.Value, out branchId);
    }
}

public sealed record EdgeLocalActivateRequest(string CloudUrl, string ActivationCode, string? NodeName = null);
