using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Medix.Modules.Sync.Domain;
using Medix.Modules.Sync.Infrastructure;
using Medix.Modules.Treasury.Domain;
using Medix.Modules.Treasury.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Sync.Features;

/// <summary>Cloud-side release manifest &amp; safe package resolution for Edge auto-updates.</summary>
public sealed class CloudReleaseService(IOptions<AutoUpdateOptions> options, TimeProvider clock)
{
    public string ResolveReleasesDirectory()
    {
        string configured = string.IsNullOrWhiteSpace(options.Value.ReleasesDirectory) ? "releases" : options.Value.ReleasesDirectory.Trim();
        return Path.GetFullPath(Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(AppContext.BaseDirectory, configured));
    }

    public ReleaseManifestDto? GetLatestManifest()
    {
        string dir = ResolveReleasesDirectory();
        string manifestPath = Path.Combine(dir, "latest.json");
        if (File.Exists(manifestPath))
        {
            try
            {
                string json = File.ReadAllText(manifestPath);
                var parsed = JsonSerializer.Deserialize<ReleaseManifestDto>(json, SyncJson.Options);
                if (parsed is not null
                    && !string.IsNullOrWhiteSpace(parsed.Version)
                    && SafeFilePathHelper.IsSafeSingleFileName(parsed.FileName, ".zip"))
                {
                    return parsed;
                }
            }
            catch
            {
                return null;
            }
        }

        var opts = options.Value;
        if (!string.IsNullOrWhiteSpace(opts.LatestVersion)
            && SafeFilePathHelper.IsSafeSingleFileName(opts.LatestPackageFile, ".zip")
            && !string.IsNullOrWhiteSpace(opts.LatestPackageSha256))
        {
            return new ReleaseManifestDto(
                opts.LatestVersion.Trim(),
                opts.LatestPackageFile!.Trim(),
                opts.LatestPackageSha256!.Trim().ToLowerInvariant(),
                opts.LatestReleaseNotes,
                null,
                clock.GetUtcNow());
        }

        return null;
    }

    public bool TryResolvePackagePath(string? fileName, out string fullPath)
    {
        fullPath = string.Empty;
        if (!SafeFilePathHelper.IsSafeSingleFileName(fileName, ".zip"))
        {
            return false;
        }

        string dir = ResolveReleasesDirectory();
        string prefix = dir.EndsWith(Path.DirectorySeparatorChar) ? dir : dir + Path.DirectorySeparatorChar;
        string candidate = Path.GetFullPath(Path.Combine(dir, fileName!.Trim()));
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        fullPath = candidate;
        return true;
    }
}

/// <summary>
/// Edge-side safe auto-updater: downloads updates into staging, verifies SHA-256,
/// and blocks apply while any shift is open.
/// </summary>
public sealed class EdgeUpdateService(
    SyncDbContext syncDb,
    TreasuryDbContext treasuryDb,
    IHttpClientFactory httpClientFactory,
    IOptions<MedixOptions> medixOptions,
    IOptions<SyncOptions> syncOptions,
    IOptions<AutoUpdateOptions> updateOptions,
    TimeProvider clock,
    ILogger<EdgeUpdateService> logger)
{
    private const string ProtocolHeader = "X-Medix-Sync-Version";

    private static string CurrentVersion =>
        typeof(EdgeUpdateService).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    private string ResolveStagingDirectory()
    {
        string configured = string.IsNullOrWhiteSpace(updateOptions.Value.StagingDirectory)
            ? "updates/staging"
            : updateOptions.Value.StagingDirectory.Trim();
        return Path.GetFullPath(Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(AppContext.BaseDirectory, configured));
    }

    public async Task<EdgeUpdateStatusDto> GetStatusAsync(CancellationToken ct)
    {
        if (medixOptions.Value.Mode != AppMode.Edge)
        {
            return new EdgeUpdateStatusDto(CurrentVersion, null, false, false, false, false, null, null, null, "وضع Cloud لا يحتاج تحديث تلقائي.");
        }

        bool hasOpenShift = await treasuryDb.Shifts.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(s => s.Status == ShiftStatuses.Open && !s.IsDeleted, ct);

        string stagingDir = ResolveStagingDirectory();
        string metaPath = Path.Combine(stagingDir, "staged.json");
        if (File.Exists(metaPath))
        {
            try
            {
                var staged = JsonSerializer.Deserialize<StagedUpdateInfo>(await File.ReadAllTextAsync(metaPath, ct), SyncJson.Options);
                if (staged is not null && File.Exists(staged.ZipPath) && VersionComparer.IsOutdated(CurrentVersion, staged.Version))
                {
                    return new EdgeUpdateStatusDto(
                        CurrentVersion,
                        staged.Version,
                        true,
                        true,
                        hasOpenShift,
                        !hasOpenShift,
                        staged.ZipPath,
                        staged.ReleaseNotes,
                        staged.CheckedAtUtc,
                        hasOpenShift
                            ? "التحديث جاهز ومحمل — لن يُطبَّق إلا بعد إغلاق الورديات المفتوحة."
                            : "التحديث جاهز للتطبيق.");
                }
            }
            catch
            {
                // Ignore corrupted metadata file.
            }
        }

        return new EdgeUpdateStatusDto(CurrentVersion, null, false, false, hasOpenShift, false, null, null, null, null);
    }

    public async Task<Result<EdgeUpdateStatusDto>> CheckAndStageAsync(CancellationToken ct)
    {
        if (medixOptions.Value.Mode != AppMode.Edge)
        {
            return await GetStatusAsync(ct);
        }

        var cfg = await syncDb.EdgeConfigs.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == EdgeConfig.SingletonId, ct);

        if (cfg?.NodeId is not { } nodeId
            || string.IsNullOrWhiteSpace(cfg.CloudUrl)
            || string.IsNullOrWhiteSpace(cfg.NodeSecret))
        {
            return Error.Validation("update.not_activated", "الجهاز غير مفعّل بعد على السحابة");
        }

        var now = clock.GetUtcNow();
        var client = httpClientFactory.CreateClient(EdgeSyncCoordinator.HttpClientName);
        client.BaseAddress = new Uri(cfg.CloudUrl.TrimEnd('/') + "/");
        client.Timeout = TimeSpan.FromMinutes(2);

        string? token = await FetchNodeTokenAsync(client, nodeId, cfg.NodeSecret, ct);
        if (token is null)
        {
            return Error.Unauthorized("update.token_failed", "تعذر الاتصال بالسحابة لفحص التحديثات");
        }

        using var latestReq = CreateRequest(HttpMethod.Get, "/api/sync/releases/latest", token);
        using var latestResp = await client.SendAsync(latestReq, ct);
        if (latestResp.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return new EdgeUpdateStatusDto(CurrentVersion, null, false, false,
                await HasOpenShiftAsync(ct), false, null, null, now, "لا توجد تحديثات منشورة حاليًا.");
        }

        if (!latestResp.IsSuccessStatusCode)
        {
            return Error.Validation("update.check_failed", $"فشل فحص التحديثات: {(int)latestResp.StatusCode}");
        }

        var manifest = await latestResp.Content.ReadFromJsonAsync<ReleaseManifestDto>(SyncJson.Options, ct);
        if (manifest is null || !VersionComparer.IsOutdated(CurrentVersion, manifest.Version))
        {
            return new EdgeUpdateStatusDto(CurrentVersion, manifest?.Version, false, false,
                await HasOpenShiftAsync(ct), false, null, manifest?.ReleaseNotes, now, "أنت تعمل على أحدث إصدار.");
        }

        if (!SafeFilePathHelper.IsSafeSingleFileName(manifest.FileName, ".zip"))
        {
            return Error.Validation("update.invalid_manifest", "اسم ملف التحديث غير آمن");
        }

        string stagingDir = ResolveStagingDirectory();
        Directory.CreateDirectory(stagingDir);
        string targetPath = Path.Combine(stagingDir, manifest.FileName);

        using var dlReq = CreateRequest(HttpMethod.Get, $"/api/sync/releases/download/{Uri.EscapeDataString(manifest.FileName)}", token);
        using var dlResp = await client.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!dlResp.IsSuccessStatusCode)
        {
            return Error.Validation("update.download_failed", $"تعذر تحميل ملف التحديث: {(int)dlResp.StatusCode}");
        }

        await using (var source = await dlResp.Content.ReadAsStreamAsync(ct))
        await using (var dest = File.Create(targetPath))
        {
            await source.CopyToAsync(dest, ct);
        }

        string actualHash;
        await using (var verifyStream = File.OpenRead(targetPath))
        {
            actualHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(verifyStream, ct));
        }

        if (!string.Equals(actualHash, manifest.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(targetPath); } catch { }
            return Error.Validation("update.hash_mismatch", "بصمة SHA-256 لملف التحديث غير مطابقة — تم إلغاء التحديث للحماية.");
        }

        var staged = new StagedUpdateInfo(manifest.Version, targetPath, actualHash, manifest.ReleaseNotes, now);
        await File.WriteAllTextAsync(Path.Combine(stagingDir, "staged.json"), JsonSerializer.Serialize(staged, SyncJson.Options), ct);

        bool hasOpenShift = await HasOpenShiftAsync(ct);
        logger.LogInformation("Edge update {Version} downloaded & SHA-256 verified (openShift={OpenShift})", manifest.Version, hasOpenShift);

        return new EdgeUpdateStatusDto(
            CurrentVersion,
            manifest.Version,
            true,
            true,
            hasOpenShift,
            !hasOpenShift,
            targetPath,
            manifest.ReleaseNotes,
            now,
            hasOpenShift
                ? "تم تحميل التحديث والتحقق منه — سيتم تطبيقه بعد إغلاق الورديات المفتوحة."
                : "تم تحميل التحديث والتحقق منه وجاهز للتطبيق عبر سكريبت deploy/apply-update.ps1.");
    }

    private Task<bool> HasOpenShiftAsync(CancellationToken ct) =>
        treasuryDb.Shifts.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(s => s.Status == ShiftStatuses.Open && !s.IsDeleted, ct);

    private async Task<string?> FetchNodeTokenAsync(HttpClient client, Guid nodeId, string nodeSecret, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "api/sync/token")
        {
            Content = JsonContent.Create(new NodeTokenApiRequest(nodeId, nodeSecret), options: SyncJson.Options),
        };
        req.Headers.Add(ProtocolHeader, syncOptions.Value.ProtocolVersion.ToString(CultureInfo.InvariantCulture));
        using var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        var token = await resp.Content.ReadFromJsonAsync<NodeTokenApiResponse>(SyncJson.Options, ct);
        return token?.AccessToken;
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativeUrl, string token)
    {
        var req = new HttpRequestMessage(method, relativeUrl.TrimStart('/'));
        req.Headers.Add(ProtocolHeader, syncOptions.Value.ProtocolVersion.ToString(CultureInfo.InvariantCulture));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private sealed record StagedUpdateInfo(
        string Version,
        string ZipPath,
        string Sha256,
        string? ReleaseNotes,
        DateTimeOffset CheckedAtUtc);
}

internal sealed class AutoUpdateWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<MedixOptions> medixOptions,
    IOptions<AutoUpdateOptions> updateOptions,
    ILogger<AutoUpdateWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (medixOptions.Value.Mode != AppMode.Edge || !updateOptions.Value.Enabled)
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var interval = TimeSpan.FromMinutes(Math.Max(5, updateOptions.Value.CheckIntervalMinutes));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var updater = scope.ServiceProvider.GetRequiredService<EdgeUpdateService>();
                await updater.CheckAndStageAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Unhandled exception in AutoUpdateWorker");
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
