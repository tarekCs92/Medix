using System.Data;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Features;
using Medix.Modules.Sync.Domain;
using Medix.Modules.Sync.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Sync.Features;

public sealed record SyncCycleSummary(
    bool Succeeded,
    int PushedCount,
    int PulledCount,
    int SkippedCount,
    string? Error);

/// <summary>
/// Edge-side sync orchestrator: Activation, Bootstrap (with balance + document sequence rebuild),
/// Heartbeat (clock offset + signed 14-day licence renewal), Outbox Push, and Cursor Pull.
/// </summary>
public sealed class EdgeSyncCoordinator(
    SyncDbContext syncDb,
    SyncApplier applier,
    ISharedSqlSession sqlSession,
    RebuildStockBalancesHandler rebuildBalances,
    IEdgeRuntimeState edgeState,
    IHttpClientFactory httpClientFactory,
    IOptions<MedixOptions> medixOptions,
    IOptions<SyncOptions> syncOptions,
    TimeProvider clock,
    ILogger<EdgeSyncCoordinator> logger)
{
    public const string HttpClientName = "MedixSyncCloud";
    private const string ProtocolHeader = "X-Medix-Sync-Version";
    private static readonly SemaphoreSlim CycleLock = new(1, 1);

    private string CurrentAppVersion =>
        typeof(EdgeSyncCoordinator).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    public async Task<Result> ActivateAndBootstrapAsync(
        string cloudUrl,
        string activationCode,
        string? nodeName,
        CancellationToken ct)
    {
        if (medixOptions.Value.Mode != AppMode.Edge)
        {
            return Error.Validation("sync.edge_only", "تفعيل الجهاز متاح في وضع Edge فقط");
        }

        if (string.IsNullOrWhiteSpace(cloudUrl))
        {
            return Error.Validation("sync.cloud_url_required", "أدخل رابط السحابة");
        }

        string baseUrl = cloudUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return Error.Validation("sync.cloud_url_invalid", "رابط السحابة غير صحيح");
        }

        await CycleLock.WaitAsync(ct);
        try
        {
            var client = CreateClient(baseUrl);
            var clientNow = clock.GetUtcNow();

            using var actReq = CreateRequest(HttpMethod.Post, "/api/sync/activate", new ActivateNodeApiRequest(
                activationCode,
                string.IsNullOrWhiteSpace(nodeName) ? Environment.MachineName : nodeName.Trim(),
                CurrentAppVersion));

            HttpResponseMessage actResp;
            try
            {
                actResp = await client.SendAsync(actReq, ct);
            }
            catch (Exception ex)
            {
                return Error.Validation("sync.cloud_unreachable", $"تعذر الاتصال بالسحابة: {ex.Message}");
            }

            if (!actResp.IsSuccessStatusCode)
            {
                string detail = await ReadErrorAsync(actResp, ct);
                return Error.Unauthorized("sync.activation_failed", string.IsNullOrWhiteSpace(detail) ? "فشل تفعيل الجهاز" : detail);
            }

            var act = await actResp.Content.ReadFromJsonAsync<ActivateNodeApiResponse>(SyncJson.Options, ct)
                      ?? throw new InvalidOperationException("Invalid activation response from Cloud.");

            // Verify initial licence signature offline.
            if (!LicenceTokenService.TryVerify(act.LicenceToken, act.LicencePublicKeyPem, out var licPayload))
            {
                return Error.Validation("sync.invalid_licence_signature", "توقيع الرخصة الراجع من السحابة غير صالح");
            }

            long offsetMs = (long)(act.ServerTimeUtc - clientNow).TotalMilliseconds;

            var cfg = await syncDb.EdgeConfigs.FirstOrDefaultAsync(e => e.Id == EdgeConfig.SingletonId, ct);
            if (cfg is null)
            {
                cfg = new EdgeConfig { Id = EdgeConfig.SingletonId };
                syncDb.EdgeConfigs.Add(cfg);
            }

            cfg.NodeId = act.NodeId;
            cfg.TenantId = act.TenantId;
            cfg.TenantSlug = act.TenantSlug;
            cfg.TenantNameAr = act.TenantNameAr;
            cfg.BranchId = act.BranchId;
            cfg.BranchCode = act.BranchCode;
            cfg.BranchName = act.BranchName;
            cfg.CloudUrl = baseUrl;
            cfg.NodeSecret = act.NodeSecret;
            cfg.LicencePublicKeyPem = act.LicencePublicKeyPem;
            cfg.LicenceToken = act.LicenceToken;
            cfg.LicenceValidUntil = licPayload!.ValidUntil;
            cfg.ClockOffsetMs = offsetMs;
            cfg.IsOnline = true;
            cfg.LastHeartbeatAt = act.ServerTimeUtc;
            cfg.LastSeenUtc = act.ServerTimeUtc;
            cfg.LastError = null;
            cfg.UpdateRequired = false;
            await syncDb.SaveChangesAsync(ct);

            edgeState.InvalidateCache();
            await edgeState.EnsureLoadedAsync(ct);

            string? token = await FetchNodeTokenAsync(client, act.NodeId, act.NodeSecret, ct);
            if (token is null)
            {
                return Error.Unauthorized("sync.token_failed", "تعذر الحصول على تصريح المزامنة من السحابة");
            }

            long platformCursor = 0;
            long sharedCursor = 0;

            foreach (string part in new[] { "platform", "shared", "branch" })
            {
                using var req = CreateRequest(HttpMethod.Get, $"/api/sync/bootstrap?part={part}", token: token);
                using var resp = await client.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    string err = await ReadErrorAsync(resp, ct);
                    return Error.Validation("sync.bootstrap_failed", $"فشل تحميل بيانات ({part}): {err}");
                }

                var data = await resp.Content.ReadFromJsonAsync<BootstrapApiResponse>(SyncJson.Options, ct)
                           ?? throw new InvalidOperationException($"Empty bootstrap response for {part}.");

                using var tenantScope = TenantScope.Begin(act.TenantId);
                await using var tx = await sqlSession.BeginTransactionAsync(ct);
                foreach (var item in data.Items)
                {
                    await applier.ApplyAsync(item.Type, item.Payload, isBootstrap: true, updateStockBalanceOnMovement: false, ct);
                }

                await tx.CommitAsync(ct);

                if (part == "platform") platformCursor = data.CurrentCursor;
                if (part == "shared") sharedCursor = data.CurrentCursor;
            }

            await UpsertCursorAsync(SyncStreams.Platform, platformCursor, act.ServerTimeUtc, ct);
            await UpsertCursorAsync(SyncStreams.Shared, sharedCursor, act.ServerTimeUtc, ct);

            // Rebuild derived local caches after bootstrap.
            using (TenantScope.Begin(act.TenantId))
            {
                await rebuildBalances.Handle(act.BranchId, ct);
                await RebuildDocumentSequencesAsync(act.BranchId, act.BranchCode, ct);
            }

            cfg.LastPullAt = act.ServerTimeUtc;
            await syncDb.SaveChangesAsync(ct);
            edgeState.InvalidateCache();
            await edgeState.EnsureLoadedAsync(ct);

            logger.LogInformation("Edge node {NodeId} activated and bootstrapped for {Tenant}/{Branch}",
                act.NodeId, act.TenantSlug, act.BranchCode);
            return Result.Success();
        }
        finally
        {
            CycleLock.Release();
        }
    }

    public async Task<SyncCycleSummary> RunSyncCycleAsync(CancellationToken ct)
    {
        if (medixOptions.Value.Mode != AppMode.Edge)
        {
            return new(false, 0, 0, 0, "Not in Edge mode.");
        }

        if (!await CycleLock.WaitAsync(0, ct))
        {
            return new(true, 0, 0, 0, null); // Another sync cycle is already running.
        }

        int pushed = 0;
        int pulled = 0;
        int skipped = 0;

        try
        {
            var cfg = await syncDb.EdgeConfigs.FirstOrDefaultAsync(e => e.Id == EdgeConfig.SingletonId, ct);
            if (cfg?.NodeId is not { } nodeId
                || cfg.TenantId is not { } tenantId
                || string.IsNullOrWhiteSpace(cfg.CloudUrl)
                || string.IsNullOrWhiteSpace(cfg.NodeSecret))
            {
                return new(false, 0, 0, 0, "Edge node is not activated.");
            }

            var client = CreateClient(cfg.CloudUrl);
            string? token = await FetchNodeTokenAsync(client, nodeId, cfg.NodeSecret, ct);
            if (token is null)
            {
                return await MarkOfflineAsync(cfg, "تعذر تجديد تصريح المزامنة من السحابة", ct);
            }

            // 1. Heartbeat (clock offset + licence renewal + version check).
            int pendingCount = await syncDb.Outbox.AsNoTracking()
                .CountAsync(o => o.Status == OutboxStatus.Pending, ct);
            var clientNow = clock.GetUtcNow();
            string hbUrl =
                $"/api/sync/heartbeat?appVersion={Uri.EscapeDataString(CurrentAppVersion)}" +
                $"&pendingOutboxCount={pendingCount}" +
                $"&clientTimeUtc={Uri.EscapeDataString(clientNow.ToString("O", CultureInfo.InvariantCulture))}";

            using (var hbReq = CreateRequest(HttpMethod.Get, hbUrl, token: token))
            using (var hbResp = await client.SendAsync(hbReq, ct))
            {
                if (!hbResp.IsSuccessStatusCode)
                {
                    return await MarkOfflineAsync(cfg, $"فشل نبض الاتصال: {(int)hbResp.StatusCode}", ct);
                }

                var hb = await hbResp.Content.ReadFromJsonAsync<HeartbeatApiResponse>(SyncJson.Options, ct);
                if (hb is not null)
                {
                    cfg.ClockOffsetMs = hb.ClockOffsetMs;
                    cfg.LastHeartbeatAt = hb.ServerTimeUtc;
                    if (cfg.LastSeenUtc is null || hb.ServerTimeUtc > cfg.LastSeenUtc)
                    {
                        cfg.LastSeenUtc = hb.ServerTimeUtc;
                    }

                    cfg.MinSupportedVersion = hb.MinSupportedEdgeVersion;
                    cfg.UpdateRequired = hb.UpdateRequired;
                    cfg.IsOnline = true;
                    cfg.LastError = null;

                    if (LicenceTokenService.TryVerify(hb.LicenceToken, hb.LicencePublicKeyPem, out var lic))
                    {
                        cfg.LicencePublicKeyPem = hb.LicencePublicKeyPem;
                        cfg.LicenceToken = hb.LicenceToken;
                        cfg.LicenceValidUntil = lic!.ValidUntil;
                    }

                    await syncDb.SaveChangesAsync(ct);
                    edgeState.InvalidateCache();
                    await edgeState.EnsureLoadedAsync(ct);
                }
            }

            // 2. Push outbox strictly in seq order.
            if (cfg.UpdateRequired)
            {
                cfg.LastError = $"تحديث البرنامج مطلوب (الحد الأدنى: {cfg.MinSupportedVersion}) قبل إرسال بيانات جديدة";
                await syncDb.SaveChangesAsync(ct);
                edgeState.InvalidateCache();
                await edgeState.EnsureLoadedAsync(ct);
            }
            else if (await syncDb.Outbox.AsNoTracking().AnyAsync(o => o.Status == OutboxStatus.Rejected, ct))
            {
                cfg.LastError = "قائمة المزامنة متوقفة لوجود رسائل مرفوضة تحتاج مراجعة";
                await syncDb.SaveChangesAsync(ct);
                edgeState.InvalidateCache();
                await edgeState.EnsureLoadedAsync(ct);
            }
            else
            {
                int batchSize = Math.Max(1, syncOptions.Value.PushBatchSize);
                while (!ct.IsCancellationRequested)
                {
                    var batch = await syncDb.Outbox
                        .Where(o => o.Status == OutboxStatus.Pending)
                        .OrderBy(o => o.Seq)
                        .Take(batchSize)
                        .ToListAsync(ct);

                    if (batch.Count == 0)
                    {
                        break;
                    }

                    var envelopes = batch.Select(o => new SyncEnvelope(
                        o.MessageId,
                        cfg.NodeId,
                        tenantId,
                        cfg.BranchId,
                        o.Type,
                        o.AggregateId,
                        o.SchemaVersion,
                        o.CreatedAt,
                        o.Payload)).ToList();

                    using var pushReq = CreateRequest(HttpMethod.Post, "/api/sync/push", new PushBatchApiRequest(envelopes), token);
                    using var pushResp = await client.SendAsync(pushReq, ct);
                    if (!pushResp.IsSuccessStatusCode)
                    {
                        return await MarkOfflineAsync(cfg, $"فشل إرسال البيانات للسحابة: {(int)pushResp.StatusCode}", ct);
                    }

                    var pushResult = await pushResp.Content.ReadFromJsonAsync<PushBatchApiResponse>(SyncJson.Options, ct);
                    if (pushResult is null)
                    {
                        break;
                    }

                    var byId = batch.ToDictionary(o => o.MessageId);
                    bool stopPushing = false;
                    foreach (var outcome in pushResult.Outcomes)
                    {
                        if (!byId.TryGetValue(outcome.MessageId, out var row)) continue;
                        row.Attempts++;
                        if (outcome.Result is PushResultCodes.Applied or PushResultCodes.Duplicate)
                        {
                            row.Status = OutboxStatus.Sent;
                            row.SentAt = pushResult.ServerTimeUtc;
                            row.LastError = null;
                            pushed++;
                        }
                        else if (outcome.Result == PushResultCodes.Rejected)
                        {
                            row.Status = OutboxStatus.Rejected;
                            row.LastError = outcome.Error;
                            cfg.LastError = $"رُفضت رسالة ({row.Type}): {outcome.Error}";
                            stopPushing = true;
                            break;
                        }
                        else
                        {
                            row.LastError = outcome.Error;
                            stopPushing = true;
                            break;
                        }
                    }

                    cfg.LastPushAt = pushResult.ServerTimeUtc;
                    await syncDb.SaveChangesAsync(ct);

                    if (stopPushing || batch.Count < batchSize)
                    {
                        break;
                    }
                }
            }

            // 3. Pull platform & shared streams using cursor.
            int pullLimit = Math.Max(1, syncOptions.Value.PullPageSize);
            foreach (string stream in SyncStreams.All)
            {
                var state = await syncDb.States.FirstOrDefaultAsync(s => s.Stream == stream, ct);
                long cursor = state?.Cursor ?? 0;

                while (!ct.IsCancellationRequested)
                {
                    string pullUrl = $"/api/sync/pull?stream={stream}&cursor={cursor}&limit={pullLimit}";
                    using var pullReq = CreateRequest(HttpMethod.Get, pullUrl, token: token);
                    using var pullResp = await client.SendAsync(pullReq, ct);
                    if (!pullResp.IsSuccessStatusCode)
                    {
                        return await MarkOfflineAsync(cfg, $"فشل سحب التحديثات ({stream}): {(int)pullResp.StatusCode}", ct);
                    }

                    var page = await pullResp.Content.ReadFromJsonAsync<PullStreamApiResponse>(SyncJson.Options, ct);
                    if (page is null)
                    {
                        break;
                    }

                    if (page.Items.Count > 0)
                    {
                        HashSet<Guid> pendingAggIds = stream == SyncStreams.Shared
                            ? (await syncDb.Outbox.AsNoTracking()
                                .Where(o => o.Status == OutboxStatus.Pending)
                                .Select(o => o.AggregateId)
                                .Distinct()
                                .ToListAsync(ct)).ToHashSet()
                            : [];

                        using var tenantScope = TenantScope.Begin(tenantId);
                        foreach (var item in page.Items)
                        {
                            if (stream == SyncStreams.Shared && pendingAggIds.Contains(item.AggregateId))
                            {
                                skipped++;
                                continue;
                            }

                            await using var tx = await sqlSession.BeginTransactionAsync(ct);
                            await applier.ApplyAsync(item.Type, item.Payload, isBootstrap: false, updateStockBalanceOnMovement: false, ct);
                            await tx.CommitAsync(ct);
                            pulled++;
                        }
                    }

                    cursor = page.NextCursor;
                    await UpsertCursorAsync(stream, cursor, page.ServerTimeUtc, ct);
                    cfg.LastPullAt = page.ServerTimeUtc;
                    await syncDb.SaveChangesAsync(ct);

                    if (!page.HasMore)
                    {
                        break;
                    }
                }
            }

            // 4. Purge sent outbox rows older than 30 days.
            var cutoff = clock.GetUtcNow().AddDays(-30);
            await syncDb.Outbox
                .Where(o => o.Status == OutboxStatus.Sent && o.SentAt < cutoff)
                .ExecuteDeleteAsync(ct);

            edgeState.InvalidateCache();
            await edgeState.EnsureLoadedAsync(ct);
            return new(true, pushed, pulled, skipped, cfg.LastError);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Edge sync cycle failed");
            var cfg = await syncDb.EdgeConfigs.FirstOrDefaultAsync(e => e.Id == EdgeConfig.SingletonId, ct);
            if (cfg is not null)
            {
                return await MarkOfflineAsync(cfg, ex.GetBaseException().Message, ct);
            }

            return new(false, pushed, pulled, skipped, ex.GetBaseException().Message);
        }
        finally
        {
            CycleLock.Release();
        }
    }

    private async Task<SyncCycleSummary> MarkOfflineAsync(EdgeConfig cfg, string error, CancellationToken ct)
    {
        cfg.IsOnline = false;
        cfg.LastError = error.Length > 950 ? error[..950] : error;
        await syncDb.SaveChangesAsync(ct);
        edgeState.InvalidateCache();
        await edgeState.EnsureLoadedAsync(ct);
        return new(false, 0, 0, 0, cfg.LastError);
    }

    private async Task<string?> FetchNodeTokenAsync(HttpClient client, Guid nodeId, string nodeSecret, CancellationToken ct)
    {
        using var req = CreateRequest(HttpMethod.Post, "/api/sync/token", new NodeTokenApiRequest(nodeId, nodeSecret));
        using var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        var token = await resp.Content.ReadFromJsonAsync<NodeTokenApiResponse>(SyncJson.Options, ct);
        return token?.AccessToken;
    }

    private async Task UpsertCursorAsync(string stream, long cursor, DateTimeOffset now, CancellationToken ct)
    {
        var state = await syncDb.States.FirstOrDefaultAsync(s => s.Stream == stream, ct);
        if (state is null)
        {
            state = new SyncState { Stream = stream, Cursor = cursor, LastPullAt = now };
            syncDb.States.Add(state);
        }
        else
        {
            state.Cursor = cursor;
            state.LastPullAt = now;
        }

        await syncDb.SaveChangesAsync(ct);
    }

    private async Task RebuildDocumentSequencesAsync(Guid branchId, string branchCode, CancellationToken ct)
    {
        var conn = syncDb.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(ct);
        }

        (string Table, string DocType)[] sources =
        [
            ("[sales].[sales_invoices]", DocumentTypes.Sale),
            ("[sales].[sales_returns]", DocumentTypes.SaleReturn),
            ("[purchasing].[purchase_invoices]", DocumentTypes.Purchase),
            ("[purchasing].[purchase_returns]", DocumentTypes.PurchaseReturn),
            ("[purchasing].[supplier_payments]", DocumentTypes.SupplierPayment),
            ("[customers].[customer_payments]", DocumentTypes.CustomerPayment),
            ("[inventory].[stock_counts]", DocumentTypes.Count),
            ("[inventory].[adjustments]", DocumentTypes.Adjustment),
            ("[treasury].[shifts]", DocumentTypes.Shift),
            ("[purchasing].[purchase_orders]", DocumentTypes.PurchaseOrder),
            ("[inventory].[price_changes]", DocumentTypes.PriceChange),
        ];

        var maxByKey = new Dictionary<(string DocType, int Year), int>();
        foreach (var (table, docType) in sources)
        {
            string prefix = $"{branchCode}-{DocumentTypes.PrefixFor(docType)}";
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT [number] FROM {table} WHERE [branch_id] = @branchId AND [number] LIKE @pattern";
            var pBranch = cmd.CreateParameter();
            pBranch.ParameterName = "@branchId";
            pBranch.Value = branchId;
            cmd.Parameters.Add(pBranch);

            var pPat = cmd.CreateParameter();
            pPat.ParameterName = "@pattern";
            pPat.Value = $"{prefix}%";
            cmd.Parameters.Add(pPat);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                string number = reader.GetString(0);
                // Format: {branchCode}-{prefix}{yy}-{seq:000000}
                string tail = number[prefix.Length..];
                int dash = tail.IndexOf('-');
                if (dash != 2) continue;
                if (!int.TryParse(tail[..2], NumberStyles.None, CultureInfo.InvariantCulture, out int yy)) continue;
                if (!int.TryParse(tail[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int seq)) continue;
                int year = 2000 + yy;
                var key = (docType, year);
                if (!maxByKey.TryGetValue(key, out int cur) || seq > cur)
                {
                    maxByKey[key] = seq;
                }
            }
        }

        foreach (var ((docType, year), maxSeq) in maxByKey)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                MERGE [identity].[document_sequences] WITH (HOLDLOCK) AS target
                USING (SELECT @branchId AS branch_id, @docType AS doc_type, @year AS [year]) AS src
                   ON target.branch_id = src.branch_id
                  AND target.doc_type = src.doc_type
                  AND target.[year] = src.[year]
                WHEN MATCHED AND target.next_value < @maxSeq THEN
                    UPDATE SET target.next_value = @maxSeq
                WHEN NOT MATCHED THEN
                    INSERT (branch_id, doc_type, [year], next_value)
                    VALUES (src.branch_id, src.doc_type, src.[year], @maxSeq);
                """;
            AddParam(cmd, "@branchId", branchId);
            AddParam(cmd, "@docType", docType);
            AddParam(cmd, "@year", year);
            AddParam(cmd, "@maxSeq", maxSeq);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private HttpClient CreateClient(string baseUrl)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        client.BaseAddress = new Uri(baseUrl + "/");
        client.Timeout = TimeSpan.FromSeconds(30);
        return client;
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativeUrl, object? body = null, string? token = null)
    {
        var req = new HttpRequestMessage(method, relativeUrl.TrimStart('/'));
        req.Headers.Add(ProtocolHeader, syncOptions.Value.ProtocolVersion.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(token))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            req.Content = JsonContent.Create(body, options: SyncJson.Options);
        }

        return req;
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        try
        {
            var problem = await resp.Content.ReadFromJsonAsync<ProblemTitleOnly>(SyncJson.Options, ct);
            return problem?.Title ?? problem?.Detail ?? resp.ReasonPhrase ?? "";
        }
        catch
        {
            return resp.ReasonPhrase ?? "";
        }
    }

    private sealed record ProblemTitleOnly(string? Title, string? Detail);

    private static void AddParam(System.Data.Common.DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }
}
