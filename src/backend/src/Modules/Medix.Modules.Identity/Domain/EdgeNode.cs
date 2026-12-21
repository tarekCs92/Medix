using System.Security.Cryptography;
using System.Text;
using Medix.SharedKernel;

namespace Medix.Modules.Identity.Domain;

public static class EdgeNodeStatus
{
    public const string Pending = "pending";
    public const string Active = "active";
    public const string Revoked = "revoked";

    public static readonly string[] All = [Pending, Active, Revoked];
}

/// <summary>An activated (or pending activation) Edge server installation (identity.nodes, Cloud only).</summary>
public sealed class EdgeNode : Entity
{
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public Guid TenantId { get; set; }
    public Guid BranchId { get; set; }
    public required string Name { get; set; }
    public string? ActivationCodeHash { get; set; }
    public DateTimeOffset? ActivationExpiresAt { get; set; }
    public string? SecretHash { get; set; }
    public string Status { get; set; } = EdgeNodeStatus.Pending;
    public string? AppVersion { get; set; }
    public int ClockOffsetMs { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public DateTimeOffset? LastPushAt { get; set; }
    public DateTimeOffset? LastPullAt { get; set; }
    public int PendingOutboxCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }

    public static string GenerateActivationCode()
    {
        Span<byte> random = stackalloc byte[12];
        RandomNumberGenerator.Fill(random);
        Span<char> chars = stackalloc char[14];
        int pos = 0;
        for (int i = 0; i < 12; i++)
        {
            if (i is 4 or 8)
            {
                chars[pos++] = '-';
            }

            chars[pos++] = CodeAlphabet[random[i] % CodeAlphabet.Length];
        }

        return new string(chars);
    }

    public static string NormalizeActivationCode(string code) =>
        new(code.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    public static string GenerateSecret()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static string HashSecret(string raw)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexStringLower(hash);
    }

    public static bool VerifyHash(string raw, string? storedHash)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(storedHash))
        {
            return false;
        }

        byte[] actual = Encoding.UTF8.GetBytes(HashSecret(raw));
        byte[] expected = Encoding.UTF8.GetBytes(storedHash);
        return actual.Length == expected.Length && CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
