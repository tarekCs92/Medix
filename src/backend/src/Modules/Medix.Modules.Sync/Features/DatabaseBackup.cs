using System.Security.Cryptography;
using Medix.Infrastructure.Persistence;
using Medix.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Medix.Modules.Sync.Features;

/// <summary>
/// Creates SQL Server Express-safe local .bak files (no COMPRESSION flag), writes a .sha256 sidecar,
/// and prunes backups older than <see cref="BackupOptions.RetentionDays"/>.
/// </summary>
public sealed class DatabaseBackupService(
    IConfiguration configuration,
    IOptions<BackupOptions> options,
    TimeProvider clock,
    ILogger<DatabaseBackupService> logger)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private DateTimeOffset? _lastBackupAtUtc;
    private string? _lastError;

    public string ResolveDirectory()
    {
        string configured = string.IsNullOrWhiteSpace(options.Value.Directory) ? "backups" : options.Value.Directory.Trim();
        return Path.GetFullPath(Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(AppContext.BaseDirectory, configured));
    }

    public BackupStatusDto GetStatus()
    {
        var opts = options.Value;
        string dir = ResolveDirectory();
        var files = ListBackupFiles(dir);
        return new BackupStatusDto(
            opts.Enabled,
            dir,
            opts.RunAtLocalHour,
            opts.RetentionDays,
            _lastBackupAtUtc ?? files.FirstOrDefault()?.CreatedAtUtc,
            _lastError,
            files);
    }

    public async Task<Result<BackupFileDto>> RunBackupAsync(CancellationToken ct)
    {
        if (!await _lock.WaitAsync(0, ct))
        {
            return Error.Conflict("backup.already_running", "عملية النسخ الاحتياطي شغّالة بالفعل حاليًا");
        }

        try
        {
            string? connString = configuration.GetConnectionString(PersistenceExtensions.ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connString))
            {
                return Error.Validation("backup.no_connection", "إعداد الاتصال بقاعدة البيانات غير موجود");
            }

            var builder = new SqlConnectionStringBuilder(connString);
            string dbName = builder.InitialCatalog;
            if (string.IsNullOrWhiteSpace(dbName))
            {
                return Error.Validation("backup.no_db_name", "اسم قاعدة البيانات غير محدد في connection string");
            }

            string dir = ResolveDirectory();
            Directory.CreateDirectory(dir);

            var nowUtc = clock.GetUtcNow();
            var cairoNow = CairoTime.ToCairo(nowUtc);
            string safeFilePrefix = new(dbName.Where(c => char.IsLetterOrDigit(c) || c is '_' or '-').ToArray());
            if (string.IsNullOrWhiteSpace(safeFilePrefix))
            {
                safeFilePrefix = "medix";
            }

            string fileName = $"{safeFilePrefix}_{cairoNow:yyyyMMdd_HHmmss}.bak";
            string fullPath = Path.Combine(dir, fileName);

            // Escape closing bracket to prevent identifier injection.
            string safeDbIdentifier = dbName.Replace("]", "]]", StringComparison.Ordinal);
            string copyOnlyClause = options.Value.CopyOnly ? ", COPY_ONLY" : "";
            string sql = $"BACKUP DATABASE [{safeDbIdentifier}] TO DISK = @path WITH INIT, STATS = 10{copyOnlyClause};";

            // Connect to master so BACKUP works cleanly even if database pool holds connections.
            builder.InitialCatalog = "master";
            await using (var conn = new SqlConnection(builder.ConnectionString))
            {
                await conn.OpenAsync(ct);
                await using var cmd = conn.CreateCommand();
                cmd.CommandTimeout = 300;
                cmd.CommandText = sql;
                var pPath = cmd.CreateParameter();
                pPath.ParameterName = "@path";
                pPath.Value = fullPath;
                cmd.Parameters.Add(pPath);
                await cmd.ExecuteNonQueryAsync(ct);
            }

            string? sha256 = await ComputeAndWriteSha256Async(fullPath, ct);
            PruneOldBackups(dir, nowUtc, Math.Max(1, options.Value.RetentionDays));

            long size = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0;
            _lastBackupAtUtc = nowUtc;
            _lastError = null;

            logger.LogInformation("Database backup created: {FileName} ({Bytes} bytes)", fileName, size);
            return new BackupFileDto(fileName, size, nowUtc, sha256);
        }
        catch (Exception ex)
        {
            _lastError = ex.GetBaseException().Message;
            logger.LogError(ex, "Database backup failed");
            return Error.Validation("backup.failed", $"فشل النسخ الاحتياطي: {_lastError}");
        }
        finally
        {
            _lock.Release();
        }
    }

    public bool HasBackupForCairoDate(DateOnly cairoDate)
    {
        string dir = ResolveDirectory();
        if (!Directory.Exists(dir))
        {
            return false;
        }

        string token = $"_{cairoDate:yyyyMMdd}_";
        return Directory.EnumerateFiles(dir, "*.bak")
            .Any(f => Path.GetFileName(f).Contains(token, StringComparison.Ordinal));
    }

    private static List<BackupFileDto> ListBackupFiles(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return [];
        }

        return Directory.EnumerateFiles(dir, "*.bak")
            .Select(path =>
            {
                var info = new FileInfo(path);
                string shaPath = path + ".sha256";
                string? sha = File.Exists(shaPath) ? File.ReadAllText(shaPath).Trim() : null;
                return new BackupFileDto(
                    info.Name,
                    info.Length,
                    new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero),
                    string.IsNullOrWhiteSpace(sha) ? null : sha);
            })
            .OrderByDescending(f => f.CreatedAtUtc)
            .Take(50)
            .ToList();
    }

    private static async Task<string?> ComputeAndWriteSha256Async(string bakPath, CancellationToken ct)
    {
        if (!File.Exists(bakPath))
        {
            return null;
        }

        await using var stream = File.OpenRead(bakPath);
        byte[] hash = await SHA256.HashDataAsync(stream, ct);
        string hex = Convert.ToHexStringLower(hash);
        await File.WriteAllTextAsync(bakPath + ".sha256", hex, ct);
        return hex;
    }

    private void PruneOldBackups(string dir, DateTimeOffset nowUtc, int retentionDays)
    {
        var cutoffUtc = nowUtc.UtcDateTime.AddDays(-retentionDays);
        foreach (string path in Directory.EnumerateFiles(dir, "*.bak"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(path) >= cutoffUtc)
                {
                    continue;
                }

                File.Delete(path);
                string shaPath = path + ".sha256";
                if (File.Exists(shaPath))
                {
                    File.Delete(shaPath);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not prune old backup {Path}", path);
            }
        }
    }
}

internal sealed class DatabaseBackupWorker(
    DatabaseBackupService backupService,
    IOptions<MedixOptions> medixOptions,
    IOptions<BackupOptions> backupOptions,
    TimeProvider clock,
    ILogger<DatabaseBackupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (medixOptions.Value.Mode != AppMode.Edge || !backupOptions.Value.Enabled)
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var cairoNow = CairoTime.ToCairo(clock.GetUtcNow());
                var today = DateOnly.FromDateTime(cairoNow.Date);
                if (cairoNow.Hour >= backupOptions.Value.RunAtLocalHour && !backupService.HasBackupForCairoDate(today))
                {
                    await backupService.RunBackupAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Unhandled exception in DatabaseBackupWorker");
            }

            try
            {
                await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
