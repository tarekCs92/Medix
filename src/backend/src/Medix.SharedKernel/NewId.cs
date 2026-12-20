using System.Security.Cryptography;

namespace Medix.SharedKernel;

/// <summary>
/// Sequential GUIDs for SQL Server (ADR-005). Random bytes plus a 48-bit big-endian
/// UTC millisecond timestamp in bytes 10..15, the bytes SQL Server compares first,
/// so new rows land at the end of clustered indexes. Generated in the app, so offline
/// Edge nodes never collide.
/// </summary>
public static class NewId
{
    public static Guid Next() => Next(DateTimeOffset.UtcNow);

    public static Guid Next(DateTimeOffset timestamp)
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);

        long ms = timestamp.ToUnixTimeMilliseconds();
        bytes[10] = (byte)(ms >> 40);
        bytes[11] = (byte)(ms >> 32);
        bytes[12] = (byte)(ms >> 24);
        bytes[13] = (byte)(ms >> 16);
        bytes[14] = (byte)(ms >> 8);
        bytes[15] = (byte)ms;

        return new Guid(bytes);
    }
}
