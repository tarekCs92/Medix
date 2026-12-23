namespace Medix.SharedKernel;

/// <summary>Bound from the "Backup" configuration section.</summary>
public sealed class BackupOptions
{
    public const string Section = "Backup";

    public bool Enabled { get; set; }
    public string Directory { get; set; } = "backups";
    public int RunAtLocalHour { get; set; } = 3;
    public int RetentionDays { get; set; } = 14;
    public bool CopyOnly { get; set; }
}

/// <summary>Bound from the "AutoUpdate" configuration section.</summary>
public sealed class AutoUpdateOptions
{
    public const string Section = "AutoUpdate";

    public bool Enabled { get; set; }
    public int CheckIntervalMinutes { get; set; } = 60;
    public string ReleasesDirectory { get; set; } = "releases";
    public string StagingDirectory { get; set; } = "updates/staging";
    public string? ApplyScriptPath { get; set; }
    public bool AutoApplyWhenIdle { get; set; }
    public string? LatestVersion { get; set; }
    public string? LatestPackageFile { get; set; }
    public string? LatestPackageSha256 { get; set; }
    public string? LatestReleaseNotes { get; set; }
}

public sealed record BackupFileDto(
    string FileName,
    long SizeBytes,
    DateTimeOffset CreatedAtUtc,
    string? Sha256);

public sealed record BackupStatusDto(
    bool Enabled,
    string Directory,
    int RunAtLocalHour,
    int RetentionDays,
    DateTimeOffset? LastBackupAtUtc,
    string? LastError,
    IReadOnlyList<BackupFileDto> Files);

public sealed record ReleaseManifestDto(
    string Version,
    string FileName,
    string Sha256,
    string? ReleaseNotes,
    string? MinSupportedVersion,
    DateTimeOffset PublishedAtUtc);

public sealed record EdgeUpdateStatusDto(
    string CurrentVersion,
    string? AvailableVersion,
    bool UpdateAvailable,
    bool Staged,
    bool HasOpenShift,
    bool CanApplyNow,
    string? StagedFilePath,
    string? ReleaseNotes,
    DateTimeOffset? LastCheckedAtUtc,
    string? Message);

/// <summary>Strict single-file-name validator to prevent path traversal on download/release endpoints.</summary>
public static class SafeFilePathHelper
{
    public static bool IsSafeSingleFileName(string? name, string expectedExtension)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        string trimmed = name.Trim();
        if (trimmed.Contains('/') || trimmed.Contains('\\') || trimmed.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        if (Path.IsPathRooted(trimmed) || !string.Equals(trimmed, Path.GetFileName(trimmed), StringComparison.Ordinal))
        {
            return false;
        }

        if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return false;
        }

        return string.IsNullOrEmpty(expectedExtension)
               || trimmed.EndsWith(expectedExtension, StringComparison.OrdinalIgnoreCase);
    }
}
