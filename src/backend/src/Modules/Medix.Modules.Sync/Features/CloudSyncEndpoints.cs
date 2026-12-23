using System.Data;
using System.Security.Claims;
using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Catalog.Infrastructure;
using Medix.Modules.Customers.Infrastructure;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Inventory.Infrastructure;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Platform.Infrastructure;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.Modules.Sales.Infrastructure;
using Medix.Modules.Sync.Domain;
using Medix.Modules.Sync.Infrastructure;
using Medix.Modules.Treasury.Infrastructure;
using Medix.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Sync.Features;

// --- DTOs ---

public sealed record ActivateNodeApiRequest(string ActivationCode, string? NodeName, string? AppVersion);

public sealed record ActivateNodeApiResponse(
    Guid NodeId,
    string NodeSecret,
    Guid TenantId,
    string TenantSlug,
    string TenantNameAr,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    string NodeName,
    string LicencePublicKeyPem,
    string LicenceToken,
    DateTimeOffset LicenceValidUntil,
    DateTimeOffset ServerTimeUtc,
    int ProtocolVersion);

public sealed record NodeTokenApiRequest(Guid NodeId, string NodeSecret);

public sealed record NodeTokenApiResponse(string AccessToken, DateTimeOffset ExpiresAt);

public sealed record HeartbeatApiResponse(
    DateTimeOffset ServerTimeUtc,
    long ClockOffsetMs,
    string LicenceToken,
    string LicencePublicKeyPem,
    DateTimeOffset LicenceValidUntil,
    string MinSupportedEdgeVersion,
    bool UpdateRequired,
    int ProtocolVersion);

public sealed record PushBatchApiRequest(IReadOnlyList<SyncEnvelope> Messages);

public sealed record PushMessageOutcome(Guid MessageId, string Result, string? Error = null);

public sealed record PushBatchApiResponse(IReadOnlyList<PushMessageOutcome> Outcomes, DateTimeOffset ServerTimeUtc);

public sealed record PullItemDto(
    string Type,
    Guid AggregateId,
    long RowVersion,
    string Payload);

public sealed record PullStreamApiResponse(
    string Stream,
    IReadOnlyList<PullItemDto> Items,
    long NextCursor,
    bool HasMore,
    DateTimeOffset ServerTimeUtc);

public sealed record BootstrapApiResponse(
    string Part,
    IReadOnlyList<PullItemDto> Items,
    long CurrentCursor,
    DateTimeOffset ServerTimeUtc);

public static class PushResultCodes
{
    public const string Applied = "applied";
    public const string Duplicate = "duplicate";
    public const string Rejected = "rejected";
    public const string Retry = "retry";
}

/// <summary>Loads or auto-generates and persists the Cloud ECDSA P-256 licence signing keypair.</summary>
internal sealed class LicenceKeyProvider(IServiceScopeFactory scopeFactory, IOptions<SyncOptions> options)
{
    private static readonly SemaphoreSlim InitLock = new(1, 1);
    private string? _cachedPrivatePem;
    private string? _cachedPublicPem;

    public async Task<(string PrivateKeyPem, string PublicKeyPem)> GetKeysAsync(CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(options.Value.LicencePrivateKeyPem))
        {
            using var ecdsa = System.Security.Cryptography.ECDsa.Create();
            ecdsa.ImportFromPem(options.Value.LicencePrivateKeyPem);
            return (options.Value.LicencePrivateKeyPem, ecdsa.ExportSubjectPublicKeyInfoPem());
        }

        if (_cachedPrivatePem is not null && _cachedPublicPem is not null)
        {
            return (_cachedPrivatePem, _cachedPublicPem);
        }

        await InitLock.WaitAsync(ct);
        try
        {
            if (_cachedPrivatePem is not null && _cachedPublicPem is not null)
            {
                return (_cachedPrivatePem, _cachedPublicPem);
            }

            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SyncDbContext>();
            var cfg = await db.EdgeConfigs.FirstOrDefaultAsync(e => e.Id == EdgeConfig.SingletonId, ct);
            if (cfg is null)
            {
                cfg = new EdgeConfig { Id = EdgeConfig.SingletonId };
                db.EdgeConfigs.Add(cfg);
            }

            if (string.IsNullOrWhiteSpace(cfg.ServerSigningPrivateKeyPem))
            {
                var (priv, pub) = LicenceTokenService.GenerateKeyPair();
                cfg.ServerSigningPrivateKeyPem = priv;
                cfg.LicencePublicKeyPem = pub;
                await db.SaveChangesAsync(ct);
                _cachedPrivatePem = priv;
                _cachedPublicPem = pub;
            }
            else
            {
                using var ecdsa = System.Security.Cryptography.ECDsa.Create();
                ecdsa.ImportFromPem(cfg.ServerSigningPrivateKeyPem);
                _cachedPrivatePem = cfg.ServerSigningPrivateKeyPem;
                _cachedPublicPem = ecdsa.ExportSubjectPublicKeyInfoPem();
            }

            return (_cachedPrivatePem, _cachedPublicPem);
        }
        finally
        {
            InitLock.Release();
        }
    }
}

internal sealed class CloudSyncService(
    INodeDirectory nodeDirectory,
    PlatformDbContext platformDb,
    IdentityDbContext identityDb,
    CatalogDbContext catalogDb,
    InventoryDbContext inventoryDb,
    PurchasingDbContext purchasingDb,
    TreasuryDbContext treasuryDb,
    CustomersDbContext customersDb,
    SalesDbContext salesDb,
    SyncDbContext syncDb,
    SyncApplier applier,
    ISharedSqlSession sqlSession,
    JwtTokenService jwtTokens,
    LicenceKeyProvider keyProvider,
    IOptions<SyncOptions> syncOptions,
    TimeProvider clock)
{
    public const string ProtocolHeader = "X-Medix-Sync-Version";

    public bool IsSupportedProtocol(string? rawVersion, out int parsedVersion)
    {
        parsedVersion = 0;
        if (string.IsNullOrWhiteSpace(rawVersion))
        {
            return false;
        }

        if (!int.TryParse(rawVersion.Trim(), out parsedVersion))
        {
            return false;
        }

        return parsedVersion >= syncOptions.Value.MinSupportedProtocolVersion
               && parsedVersion <= syncOptions.Value.ProtocolVersion;
    }

    public async Task<Result<ActivateNodeApiResponse>> ActivateAsync(ActivateNodeApiRequest req, CancellationToken ct)
    {
        var actResult = await nodeDirectory.ActivateAsync(req.ActivationCode, req.NodeName, req.AppVersion, ct);
        if (!actResult.IsSuccess)
        {
            return actResult.Error!;
        }

        var act = actResult.Value!;
        var tenant = await platformDb.Tenants.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == act.TenantId, ct);

        if (tenant is null)
        {
            return Error.NotFound("platform.tenant_not_found", "الصيدلية غير موجودة");
        }

        var (token, pubKey, validUntil) = await IssueLicenceAsync(act.TenantId, act.BranchId, act.NodeId, ct);

        return new ActivateNodeApiResponse(
            act.NodeId,
            act.NodeSecret,
            act.TenantId,
            tenant.Slug,
            tenant.NameAr,
            act.BranchId,
            act.BranchCode,
            act.BranchName,
            act.NodeName,
            pubKey,
            token,
            validUntil,
            clock.GetUtcNow(),
            syncOptions.Value.ProtocolVersion);
    }

    public async Task<Result<NodeTokenApiResponse>> IssueNodeTokenAsync(NodeTokenApiRequest req, CancellationToken ct)
    {
        var cred = await nodeDirectory.VerifyCredentialsAsync(req.NodeId, req.NodeSecret, ct);
        if (!cred.IsSuccess)
        {
            return cred.Error!;
        }

        var info = cred.Value!;
        var tenant = await platformDb.Tenants.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == info.TenantId, ct);

        if (tenant is null || !TenantStatus.CanSignIn(tenant.Status))
        {
            return Error.Forbidden("identity.tenant_inactive", "اشتراك الصيدلية موقوف");
        }

        var claims = new List<Claim>
        {
            new(MedixClaims.NodeToken, "true"),
            new(MedixClaims.NodeId, info.NodeId.ToString()),
            new(MedixClaims.TenantId, info.TenantId.ToString()),
            new(MedixClaims.BranchId, info.BranchId.ToString()),
            new(MedixClaims.TenantCode, tenant.Slug),
            new(MedixClaims.UserName, $"node:{info.NodeId:N}"),
        };

        var access = jwtTokens.Create(claims);
        return new NodeTokenApiResponse(access.Token, access.ExpiresAt);
    }

    public async Task<Result<HeartbeatApiResponse>> HeartbeatAsync(
        Guid nodeId,
        Guid tenantId,
        Guid branchId,
        string? appVersion,
        int pendingOutboxCount,
        DateTimeOffset? clientTimeUtc,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        long clockOffsetMs = clientTimeUtc is { } client ? (long)(now - client).TotalMilliseconds : 0;
        int clampedOffset = (int)Math.Clamp(clockOffsetMs, int.MinValue, int.MaxValue);

        await nodeDirectory.RecordHeartbeatAsync(nodeId, appVersion, clampedOffset, Math.Max(0, pendingOutboxCount), now, ct);

        var (licenceToken, pubKey, validUntil) = await IssueLicenceAsync(tenantId, branchId, nodeId, ct);
        string minVer = syncOptions.Value.MinSupportedEdgeVersion;
        bool updateRequired = VersionComparer.IsOutdated(appVersion, minVer);

        return new HeartbeatApiResponse(
            now,
            clockOffsetMs,
            licenceToken,
            pubKey,
            validUntil,
            minVer,
            updateRequired,
            syncOptions.Value.ProtocolVersion);
    }

    public async Task<PushBatchApiResponse> PushAsync(
        Guid nodeId,
        Guid tenantId,
        Guid branchId,
        PushBatchApiRequest request,
        CancellationToken ct)
    {
        var outcomes = new List<PushMessageOutcome>();
        int maxBatch = Math.Max(1, syncOptions.Value.PushBatchSize);
        var batch = request.Messages.Take(maxBatch).ToList();
        var now = clock.GetUtcNow();

        foreach (var msg in batch)
        {
            if (msg.TenantId != tenantId)
            {
                outcomes.Add(new(msg.MessageId, PushResultCodes.Rejected, "Tenant mismatch for node token."));
                await RecordRejectedInboxSafeAsync(msg, nodeId, tenantId, "Tenant mismatch", now, ct);
                break;
            }

            string syncClass = SyncMessageTypes.GetSyncClass(msg.Type);
            if (syncClass is SyncClass.Branch or SyncClass.Ledger && msg.BranchId is { } msgBranch && msgBranch != branchId)
            {
                outcomes.Add(new(msg.MessageId, PushResultCodes.Rejected, "Branch mismatch for node token."));
                await RecordRejectedInboxSafeAsync(msg, nodeId, tenantId, "Branch mismatch", now, ct);
                break;
            }

            if (syncClass == SyncClass.Platform)
            {
                outcomes.Add(new(msg.MessageId, PushResultCodes.Rejected, "Edges cannot write platform data."));
                await RecordRejectedInboxSafeAsync(msg, nodeId, tenantId, "Platform write forbidden", now, ct);
                break;
            }

            // Idempotency check.
            var existingInbox = await syncDb.Inbox.AsNoTracking()
                .FirstOrDefaultAsync(i => i.MessageId == msg.MessageId, ct);

            if (existingInbox is { Result: InboxResult.Applied })
            {
                outcomes.Add(new(msg.MessageId, PushResultCodes.Duplicate));
                continue;
            }

            try
            {
                using var tenantScope = TenantScope.Begin(tenantId);
                await using var tx = await sqlSession.BeginTransactionAsync(ct);

                await applier.ApplyAsync(msg.Type, msg.Payload, isBootstrap: false, updateStockBalanceOnMovement: true, ct);

                await sqlSession.EnlistAsync(syncDb, ct);
                syncDb.Inbox.Add(new InboxMessage
                {
                    MessageId = msg.MessageId,
                    NodeId = nodeId,
                    TenantId = tenantId,
                    Type = msg.Type,
                    ReceivedAt = clock.GetUtcNow(),
                    Result = InboxResult.Applied,
                });
                await syncDb.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);

                ClearChangeTrackers();
                outcomes.Add(new(msg.MessageId, PushResultCodes.Applied));
            }
            catch (Exception ex) when (IsForeignKeyViolation(ex))
            {
                ClearChangeTrackers();
                outcomes.Add(new(msg.MessageId, PushResultCodes.Retry, ex.GetBaseException().Message));
                break;
            }
            catch (Exception ex)
            {
                ClearChangeTrackers();
                string err = ex.GetBaseException().Message;
                if (err.Length > 950) err = err[..950];
                await RecordRejectedInboxSafeAsync(msg, nodeId, tenantId, err, clock.GetUtcNow(), ct);
                outcomes.Add(new(msg.MessageId, PushResultCodes.Rejected, err));
                break;
            }
        }

        await nodeDirectory.RecordPushAsync(nodeId, clock.GetUtcNow(), ct);
        return new PushBatchApiResponse(outcomes, clock.GetUtcNow());
    }

    public async Task<Result<PullStreamApiResponse>> PullAsync(
        Guid nodeId,
        Guid tenantId,
        string stream,
        long cursor,
        int limit,
        CancellationToken ct)
    {
        int pageSize = Math.Clamp(limit, 1, Math.Max(1, syncOptions.Value.PullPageSize));
        long ceiling = await GetSafePullCeilingAsync(ct);
        if (cursor >= ceiling)
        {
            await nodeDirectory.RecordPullAsync(nodeId, clock.GetUtcNow(), ct);
            return new PullStreamApiResponse(stream, [], cursor, false, clock.GetUtcNow());
        }

        byte[] fromBytes = RowVersionHelper.ToBytes(cursor);
        byte[] toBytes = RowVersionHelper.ToBytes(ceiling);

        var items = new List<(long RowVersion, int DepOrder, PullItemDto Item)>();

        if (string.Equals(stream, SyncStreams.Platform, StringComparison.OrdinalIgnoreCase))
        {
            var tenants = await platformDb.Tenants
                .FromSqlInterpolated($"SELECT * FROM [platform].[tenants] WHERE [id] = {tenantId} AND [row_version] > {fromBytes} AND [row_version] < {toBytes}")
                .AsNoTracking()
                .ToListAsync(ct);
            foreach (var t in tenants)
            {
                items.Add((RowVersionHelper.ToInt64(t.RowVersion), 1,
                    new(SyncMessageTypes.PlatformTenantUpserted, t.Id, RowVersionHelper.ToInt64(t.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(t)))));
            }

            var plans = await platformDb.Plans
                .FromSqlInterpolated($"SELECT * FROM [platform].[plans] WHERE [row_version] > {fromBytes} AND [row_version] < {toBytes}")
                .AsNoTracking()
                .ToListAsync(ct);
            foreach (var p in plans)
            {
                items.Add((RowVersionHelper.ToInt64(p.RowVersion), 2,
                    new(SyncMessageTypes.PlatformPlanUpserted, p.Id, RowVersionHelper.ToInt64(p.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(p)))));
            }

            var drugs = await platformDb.MasterDrugs
                .FromSqlInterpolated($"SELECT * FROM [platform].[master_drugs] WHERE [row_version] > {fromBytes} AND [row_version] < {toBytes}")
                .AsNoTracking()
                .Include(m => m.Barcodes)
                .ToListAsync(ct);
            foreach (var d in drugs)
            {
                items.Add((RowVersionHelper.ToInt64(d.RowVersion), 3,
                    new(SyncMessageTypes.PlatformMasterDrugUpserted, d.Id, RowVersionHelper.ToInt64(d.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(d, d.Barcodes)))));
            }
        }
        else if (string.Equals(stream, SyncStreams.Shared, StringComparison.OrdinalIgnoreCase))
        {
            var branches = await identityDb.Branches
                .FromSqlInterpolated($"SELECT * FROM [identity].[branches] WHERE [tenant_id] = {tenantId} AND [row_version] > {fromBytes} AND [row_version] < {toBytes}")
                .IgnoreQueryFilters()
                .AsNoTracking()
                .ToListAsync(ct);
            foreach (var b in branches)
            {
                items.Add((RowVersionHelper.ToInt64(b.RowVersion), 10,
                    new(SyncMessageTypes.IdentityBranchUpserted, b.Id, RowVersionHelper.ToInt64(b.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(b)))));
            }

            var roles = await identityDb.Roles
                .FromSqlInterpolated($"SELECT * FROM [identity].[roles] WHERE ([tenant_id] = {tenantId} OR [tenant_id] IS NULL) AND [row_version] > {fromBytes} AND [row_version] < {toBytes}")
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(r => r.Permissions)
                .ToListAsync(ct);
            foreach (var r in roles)
            {
                items.Add((RowVersionHelper.ToInt64(r.RowVersion), 20,
                    new(SyncMessageTypes.IdentityRoleUpserted, r.Id, RowVersionHelper.ToInt64(r.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(r, r.Permissions)))));
            }

            var users = await identityDb.Users
                .FromSqlInterpolated($"SELECT * FROM [identity].[users] WHERE [tenant_id] = {tenantId} AND [row_version] > {fromBytes} AND [row_version] < {toBytes}")
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(u => u.UserRoles)
                .Include(u => u.UserBranches)
                .ToListAsync(ct);
            foreach (var u in users)
            {
                items.Add((RowVersionHelper.ToInt64(u.RowVersion), 30,
                    new(SyncMessageTypes.IdentityUserUpserted, u.Id, RowVersionHelper.ToInt64(u.RowVersion),
                        SyncJson.Serialize(SyncPayloadMapper.ToPayload(u, u.UserRoles.Select(r => r.RoleId), u.UserBranches.Select(b => b.BranchId))))));
            }

            var cats = await catalogDb.Categories
                .FromSqlInterpolated($"SELECT * FROM [catalog].[categories] WHERE [tenant_id] = {tenantId} AND [row_version] > {fromBytes} AND [row_version] < {toBytes}")
                .IgnoreQueryFilters()
                .AsNoTracking()
                .ToListAsync(ct);
            foreach (var c in OrderCategoriesHierarchically(cats))
            {
                items.Add((RowVersionHelper.ToInt64(c.RowVersion), 40,
                    new(SyncMessageTypes.CatalogCategoryUpserted, c.Id, RowVersionHelper.ToInt64(c.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(c)))));
            }

            var prods = await catalogDb.Products
                .FromSqlInterpolated($"SELECT * FROM [catalog].[products] WHERE [tenant_id] = {tenantId} AND [row_version] > {fromBytes} AND [row_version] < {toBytes}")
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(p => p.Units)
                .Include(p => p.Barcodes)
                .ToListAsync(ct);
            foreach (var p in prods)
            {
                items.Add((RowVersionHelper.ToInt64(p.RowVersion), 50,
                    new(SyncMessageTypes.CatalogProductUpserted, p.Id, RowVersionHelper.ToInt64(p.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(p, p.Units, p.Barcodes)))));
            }

            var suppliers = await purchasingDb.Suppliers
                .FromSqlInterpolated($"SELECT * FROM [purchasing].[suppliers] WHERE [tenant_id] = {tenantId} AND [row_version] > {fromBytes} AND [row_version] < {toBytes}")
                .IgnoreQueryFilters()
                .AsNoTracking()
                .ToListAsync(ct);
            foreach (var s in suppliers)
            {
                items.Add((RowVersionHelper.ToInt64(s.RowVersion), 60,
                    new(SyncMessageTypes.PurchasingSupplierUpserted, s.Id, RowVersionHelper.ToInt64(s.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(s)))));
            }

            var customers = await customersDb.Customers
                .FromSqlInterpolated($"SELECT * FROM [customers].[customers] WHERE [tenant_id] = {tenantId} AND [row_version] > {fromBytes} AND [row_version] < {toBytes}")
                .IgnoreQueryFilters()
                .AsNoTracking()
                .ToListAsync(ct);
            foreach (var c in customers)
            {
                items.Add((RowVersionHelper.ToInt64(c.RowVersion), 65,
                    new(SyncMessageTypes.CustomersCustomerUpserted, c.Id, RowVersionHelper.ToInt64(c.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(c)))));
            }
        }
        else
        {
            return Error.Validation("sync.invalid_stream", "نوع المزامنة غير صحيح");
        }

        var ordered = items
            .OrderBy(x => x.RowVersion)
            .ThenBy(x => x.DepOrder)
            .ToList();

        bool hasMore = ordered.Count > pageSize;
        var page = hasMore ? ordered.Take(pageSize).ToList() : ordered;
        long nextCursor = page.Count > 0 ? page[^1].RowVersion : Math.Max(cursor, ceiling - 1);

        await nodeDirectory.RecordPullAsync(nodeId, clock.GetUtcNow(), ct);
        return new PullStreamApiResponse(
            stream,
            page.Select(x => x.Item).ToList(),
            nextCursor,
            hasMore,
            clock.GetUtcNow());
    }

    public async Task<Result<BootstrapApiResponse>> BootstrapAsync(
        Guid tenantId,
        Guid branchId,
        string part,
        CancellationToken ct)
    {
        long currentCursor = Math.Max(0, await GetSafePullCeilingAsync(ct) - 1);
        var items = new List<PullItemDto>();

        if (string.Equals(part, "platform", StringComparison.OrdinalIgnoreCase))
        {
            var tenant = await platformDb.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
            if (tenant is not null)
            {
                items.Add(new(SyncMessageTypes.PlatformTenantUpserted, tenant.Id, RowVersionHelper.ToInt64(tenant.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(tenant))));
            }

            foreach (var p in await platformDb.Plans.AsNoTracking().ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.PlatformPlanUpserted, p.Id, RowVersionHelper.ToInt64(p.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(p))));
            }

            foreach (var d in await platformDb.MasterDrugs.AsNoTracking().Include(m => m.Barcodes).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.PlatformMasterDrugUpserted, d.Id, RowVersionHelper.ToInt64(d.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(d, d.Barcodes))));
            }
        }
        else if (string.Equals(part, "shared", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var b in await identityDb.Branches.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.IdentityBranchUpserted, b.Id, RowVersionHelper.ToInt64(b.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(b))));
            }

            foreach (var r in await identityDb.Roles.IgnoreQueryFilters().AsNoTracking().Include(x => x.Permissions).Where(x => x.TenantId == tenantId || x.TenantId == null).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.IdentityRoleUpserted, r.Id, RowVersionHelper.ToInt64(r.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(r, r.Permissions))));
            }

            foreach (var u in await identityDb.Users.IgnoreQueryFilters().AsNoTracking().Include(x => x.UserRoles).Include(x => x.UserBranches).Where(x => x.TenantId == tenantId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.IdentityUserUpserted, u.Id, RowVersionHelper.ToInt64(u.RowVersion),
                    SyncJson.Serialize(SyncPayloadMapper.ToPayload(u, u.UserRoles.Select(x => x.RoleId), u.UserBranches.Select(x => x.BranchId)))));
            }

            var cats = await catalogDb.Categories.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId).ToListAsync(ct);
            foreach (var c in OrderCategoriesHierarchically(cats))
            {
                items.Add(new(SyncMessageTypes.CatalogCategoryUpserted, c.Id, RowVersionHelper.ToInt64(c.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(c))));
            }

            foreach (var p in await catalogDb.Products.IgnoreQueryFilters().AsNoTracking().Include(x => x.Units).Include(x => x.Barcodes).Where(x => x.TenantId == tenantId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.CatalogProductUpserted, p.Id, RowVersionHelper.ToInt64(p.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(p, p.Units, p.Barcodes))));
            }

            foreach (var s in await purchasingDb.Suppliers.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.PurchasingSupplierUpserted, s.Id, RowVersionHelper.ToInt64(s.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(s))));
            }

            foreach (var c in await customersDb.Customers.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.CustomersCustomerUpserted, c.Id, RowVersionHelper.ToInt64(c.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(c))));
            }
        }
        else if (string.Equals(part, "branch", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var b in await inventoryDb.Batches.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.InventoryBatchUpserted, b.Id, RowVersionHelper.ToInt64(b.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(b))));
            }

            foreach (var sh in await treasuryDb.Shifts.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.TreasuryShiftUpserted, sh.Id, RowVersionHelper.ToInt64(sh.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(sh))));
            }

            foreach (var pl in await inventoryDb.ProductLocations.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.InventoryProductLocationUpserted, pl.Id, RowVersionHelper.ToInt64(pl.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(pl))));
            }

            foreach (var pc in await inventoryDb.PriceChanges.IgnoreQueryFilters().AsNoTracking().Include(x => x.Lines).Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.InventoryPriceChangeUpserted, pc.Id, RowVersionHelper.ToInt64(pc.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(pc, pc.Lines))));
            }

            foreach (var po in await purchasingDb.PurchaseOrders.IgnoreQueryFilters().AsNoTracking().Include(x => x.Lines).Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.PurchasingOrderUpserted, po.Id, RowVersionHelper.ToInt64(po.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(po, po.Lines))));
            }

            foreach (var pi in await purchasingDb.PurchaseInvoices.IgnoreQueryFilters().AsNoTracking().Include(x => x.Lines).Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.PurchasingInvoiceUpserted, pi.Id, RowVersionHelper.ToInt64(pi.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(pi, pi.Lines))));
            }

            foreach (var pr in await purchasingDb.PurchaseReturns.IgnoreQueryFilters().AsNoTracking().Include(x => x.Lines).Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.PurchasingReturnUpserted, pr.Id, RowVersionHelper.ToInt64(pr.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(pr, pr.Lines))));
            }

            foreach (var sp in await purchasingDb.SupplierPayments.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.PurchasingSupplierPaymentUpserted, sp.Id, RowVersionHelper.ToInt64(sp.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(sp))));
            }

            foreach (var si in await salesDb.SalesInvoices.IgnoreQueryFilters().AsNoTracking().Include(x => x.Lines).Include(x => x.Payments).Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.SalesInvoicePosted, si.Id, RowVersionHelper.ToInt64(si.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(si, si.Lines, si.Payments))));
            }

            var refundsByReturn = (await salesDb.Payments.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.TenantId == tenantId && x.BranchId == branchId && x.ReturnId != null)
                .ToListAsync(ct))
                .ToLookup(x => x.ReturnId!.Value);
            foreach (var sr in await salesDb.SalesReturns.IgnoreQueryFilters().AsNoTracking().Include(x => x.Lines).Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.SalesReturnPosted, sr.Id, RowVersionHelper.ToInt64(sr.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(sr, sr.Lines, refundsByReturn[sr.Id]))));
            }

            foreach (var cp in await customersDb.CustomerPayments.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.CustomersPaymentUpserted, cp.Id, RowVersionHelper.ToInt64(cp.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(cp))));
            }

            foreach (var sc in await inventoryDb.StockCounts.IgnoreQueryFilters().AsNoTracking().Include(x => x.Lines).Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.InventoryStockCountUpserted, sc.Id, RowVersionHelper.ToInt64(sc.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(sc, sc.Lines))));
            }

            foreach (var sa in await inventoryDb.Adjustments.IgnoreQueryFilters().AsNoTracking().Include(x => x.Lines).Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.InventoryStockAdjustmentUpserted, sa.Id, RowVersionHelper.ToInt64(sa.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(sa, sa.Lines))));
            }

            foreach (var sm in await inventoryDb.StockMovements.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.InventoryStockMovementInserted, sm.Id, RowVersionHelper.ToInt64(sm.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(sm))));
            }

            foreach (var sle in await purchasingDb.SupplierLedger.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.PurchasingSupplierLedgerInserted, sle.Id, RowVersionHelper.ToInt64(sle.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(sle))));
            }

            foreach (var cm in await treasuryDb.CashMovements.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.TreasuryCashMovementInserted, cm.Id, RowVersionHelper.ToInt64(cm.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(cm))));
            }

            foreach (var cle in await customersDb.CustomerLedger.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.CustomersCustomerLedgerInserted, cle.Id, RowVersionHelper.ToInt64(cle.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(cle))));
            }

            foreach (var order in await salesDb.DeliveryOrders.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.SalesDeliveryOrderUpserted, order.Id, RowVersionHelper.ToInt64(order.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(order))));
            }

            foreach (var refill in await customersDb.Refills.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.CustomersRefillUpserted, refill.Id, RowVersionHelper.ToInt64(refill.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(refill))));
            }

            foreach (var loyalty in await customersDb.LoyaltyLedger.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.CustomersLoyaltyLedgerInserted, loyalty.Id, RowVersionHelper.ToInt64(loyalty.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(loyalty))));
            }

            foreach (var act in await identityDb.ActivityLog.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == tenantId && x.BranchId == branchId).ToListAsync(ct))
            {
                items.Add(new(SyncMessageTypes.IdentityActivityInserted, act.Id, RowVersionHelper.ToInt64(act.RowVersion), SyncJson.Serialize(SyncPayloadMapper.ToPayload(act))));
            }
        }
        else
        {
            return Error.Validation("sync.invalid_bootstrap_part", "جزء التهيئة غير صحيح");
        }

        return new BootstrapApiResponse(part, items, currentCursor, clock.GetUtcNow());
    }

    private async Task<(string Token, string PublicKeyPem, DateTimeOffset ValidUntil)> IssueLicenceAsync(
        Guid tenantId,
        Guid branchId,
        Guid nodeId,
        CancellationToken ct)
    {
        var (priv, pub) = await keyProvider.GetKeysAsync(ct);
        var now = clock.GetUtcNow();
        var validUntil = now.AddDays(syncOptions.Value.LicenceGraceDays);

        var sub = await platformDb.Subscriptions.AsNoTracking()
            .Include(s => s.Plan)
            .Where(s => s.TenantId == tenantId && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Trial))
            .OrderByDescending(s => s.CurrentPeriodEnd)
            .FirstOrDefaultAsync(ct);

        var payload = new LicencePayload(
            tenantId,
            branchId,
            nodeId,
            sub?.Plan?.Code ?? "standard",
            sub?.Plan?.Features ?? "{}",
            now,
            validUntil);

        string token = LicenceTokenService.Sign(payload, priv);
        return (token, pub, validUntil);
    }

    private async Task<long> GetSafePullCeilingAsync(CancellationToken ct)
    {
        var conn = syncDb.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(ct);
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT CAST(MIN_ACTIVE_ROWVERSION() AS bigint)";
        object? scalar = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt64(scalar, System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task RecordRejectedInboxSafeAsync(
        SyncEnvelope msg,
        Guid nodeId,
        Guid tenantId,
        string error,
        DateTimeOffset now,
        CancellationToken ct)
    {
        try
        {
            if (await syncDb.Inbox.AsNoTracking().AnyAsync(i => i.MessageId == msg.MessageId, ct))
            {
                return;
            }

            syncDb.Inbox.Add(new InboxMessage
            {
                MessageId = msg.MessageId,
                NodeId = nodeId,
                TenantId = tenantId,
                Type = msg.Type,
                ReceivedAt = now,
                Result = InboxResult.Rejected,
                Error = error.Length > 950 ? error[..950] : error,
            });
            await syncDb.SaveChangesAsync(ct);
        }
        catch
        {
            syncDb.ChangeTracker.Clear();
        }
    }

    private void ClearChangeTrackers()
    {
        platformDb.ChangeTracker.Clear();
        identityDb.ChangeTracker.Clear();
        catalogDb.ChangeTracker.Clear();
        inventoryDb.ChangeTracker.Clear();
        purchasingDb.ChangeTracker.Clear();
        treasuryDb.ChangeTracker.Clear();
        customersDb.ChangeTracker.Clear();
        salesDb.ChangeTracker.Clear();
        syncDb.ChangeTracker.Clear();
    }

    private static bool IsForeignKeyViolation(Exception ex)
    {
        Exception? cur = ex;
        while (cur is not null)
        {
            if (cur is SqlException sql && sql.Number == 547)
            {
                return true;
            }

            cur = cur.InnerException;
        }

        return false;
    }

    private static List<Medix.Modules.Catalog.Domain.Category> OrderCategoriesHierarchically(
        List<Medix.Modules.Catalog.Domain.Category> categories)
    {
        var result = new List<Medix.Modules.Catalog.Domain.Category>(categories.Count);
        var byId = categories.ToDictionary(c => c.Id);
        var added = new HashSet<Guid>();

        void Visit(Medix.Modules.Catalog.Domain.Category c)
        {
            if (!added.Add(c.Id)) return;
            if (c.ParentId is { } pid && byId.TryGetValue(pid, out var parent))
            {
                Visit(parent);
            }

            result.Add(c);
        }

        foreach (var c in categories) Visit(c);
        return result;
    }
}
