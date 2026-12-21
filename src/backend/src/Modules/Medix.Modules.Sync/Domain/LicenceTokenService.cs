using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Medix.SharedKernel;

namespace Medix.Modules.Sync.Domain;

public sealed record LicencePayload(
    Guid TenantId,
    Guid BranchId,
    Guid NodeId,
    string PlanCode,
    string Features,
    DateTimeOffset IssuedAt,
    DateTimeOffset ValidUntil);

/// <summary>
/// Signs (Cloud) and verifies (Edge offline) 14-day grace-period licence tokens using ECDSA P-256 (SHA-256).
/// Token format: base64url(json).base64url(signature).
/// </summary>
public static class LicenceTokenService
{
    public static (string PrivateKeyPem, string PublicKeyPem) GenerateKeyPair()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportPkcs8PrivateKeyPem(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    public static string Sign(LicencePayload payload, string privateKeyPem)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privateKeyPem);

        byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        byte[] sigBytes = ecdsa.SignData(jsonBytes, HashAlgorithmName.SHA256);
        return $"{Base64UrlEncode(jsonBytes)}.{Base64UrlEncode(sigBytes)}";
    }

    public static bool TryVerify(string? token, string? publicKeyPem, out LicencePayload? payload)
    {
        payload = null;
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(publicKeyPem))
        {
            return false;
        }

        string[] parts = token.Split('.');
        if (parts.Length != 2)
        {
            return false;
        }

        try
        {
            byte[] jsonBytes = Base64UrlDecode(parts[0]);
            byte[] sigBytes = Base64UrlDecode(parts[1]);

            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(publicKeyPem);

            if (!ecdsa.VerifyData(jsonBytes, sigBytes, HashAlgorithmName.SHA256))
            {
                return false;
            }

            payload = JsonSerializer.Deserialize<LicencePayload>(jsonBytes);
            return payload is not null;
        }
        catch
        {
            return false;
        }
    }

    public static (EdgeLicenceStatus Status, int? DaysRemaining) EvaluateStatus(
        DateTimeOffset? validUntil,
        DateTimeOffset now,
        DateTimeOffset? lastSeenUtc,
        int warningThresholdDays)
    {
        if (validUntil is null)
        {
            return (EdgeLicenceStatus.None, null);
        }

        // Guard against manual clock rollback on Edge PC.
        DateTimeOffset effectiveNow = lastSeenUtc is { } seen && seen > now ? seen : now;
        if (effectiveNow > validUntil.Value)
        {
            return (EdgeLicenceStatus.Expired, 0);
        }

        double remainingTotalDays = (validUntil.Value - effectiveNow).TotalDays;
        int daysRemaining = (int)Math.Ceiling(remainingTotalDays);
        if (remainingTotalDays <= warningThresholdDays)
        {
            return (EdgeLicenceStatus.Warning, Math.Max(0, daysRemaining));
        }

        return (EdgeLicenceStatus.Valid, Math.Max(1, daysRemaining));
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        string padded = value.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }

        return Convert.FromBase64String(padded);
    }
}
