using System.Text;

namespace Medix.Web.Services;

/// <summary>
/// Pure-C# ISO/IEC 18004 QR Code encoder (Byte mode UTF-8, ECC Level M, Versions 1–10).
/// Zero external packages and zero CDN dependencies.
/// </summary>
public static class QrCodeSvgGenerator
{
    private readonly record struct VersionSpec(
        int Version,
        int Size,
        int TotalCodewords,
        int EcCodewordsPerBlock,
        int Group1Blocks,
        int Group1DataCodewords,
        int Group2Blocks,
        int Group2DataCodewords,
        int[] AlignmentCenters)
    {
        public int DataCapacityBytes =>
            (Group1Blocks * Group1DataCodewords) + (Group2Blocks * Group2DataCodewords);
    }

    // ISO/IEC 18004 Table 9 (ECC Level M, Versions 1–10).
    private static readonly VersionSpec[] Specs =
    [
        new(1, 21, 26, 10, 1, 16, 0, 0, []),
        new(2, 25, 44, 16, 1, 28, 0, 0, [6, 18]),
        new(3, 29, 70, 26, 1, 44, 0, 0, [6, 22]),
        new(4, 33, 100, 18, 2, 32, 0, 0, [6, 26]),
        new(5, 37, 134, 24, 2, 43, 0, 0, [6, 30]),
        new(6, 41, 172, 16, 4, 27, 0, 0, [6, 34]),
        new(7, 45, 196, 18, 4, 31, 0, 0, [6, 22, 38]),
        new(8, 49, 242, 22, 2, 38, 2, 39, [6, 24, 42]),
        new(9, 53, 292, 22, 3, 36, 2, 37, [6, 26, 46]),
        new(10, 57, 346, 26, 4, 43, 1, 44, [6, 28, 50]),
    ];

    private static readonly byte[] GfExp = new byte[512];
    private static readonly byte[] GfLog = new byte[256];

    static QrCodeSvgGenerator()
    {
        int x = 1;
        for (int i = 0; i < 255; i++)
        {
            GfExp[i] = (byte)x;
            GfLog[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0)
            {
                x ^= 0x11d;
            }
        }

        for (int i = 255; i < 512; i++)
        {
            GfExp[i] = GfExp[i - 255];
        }
    }

    public static bool[,] EncodeMatrix(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] payload = Encoding.UTF8.GetBytes(text);

        VersionSpec spec = SelectVersion(payload.Length);
        byte[] dataCodewords = BuildDataCodewords(payload, spec);
        byte[] finalCodewords = BuildInterleavedCodewords(dataCodewords, spec);

        int size = spec.Size;
        var modules = new bool[size, size];
        var isFunction = new bool[size, size];

        DrawFinderPattern(modules, isFunction, 0, 0);
        DrawFinderPattern(modules, isFunction, size - 7, 0);
        DrawFinderPattern(modules, isFunction, 0, size - 7);
        DrawSeparators(isFunction, size);
        DrawAlignmentPatterns(modules, isFunction, spec.AlignmentCenters);
        DrawTimingPatterns(modules, isFunction, size);

        // Dark module at (4*v + 9, 8).
        modules[size - 8, 8] = true;
        isFunction[size - 8, 8] = true;

        ReserveFormatInfo(isFunction, size);
        if (spec.Version >= 7)
        {
            DrawVersionInfo(modules, isFunction, spec.Version, size);
        }

        PlaceCodewords(modules, isFunction, finalCodewords, size);

        // Evaluate all 8 mask patterns and pick the lowest penalty.
        int bestMask = 0;
        int bestPenalty = int.MaxValue;
        bool[,]? bestMatrix = null;

        for (int mask = 0; mask < 8; mask++)
        {
            var candidate = (bool[,])modules.Clone();
            ApplyMask(candidate, isFunction, size, mask);
            DrawFormatInfo(candidate, size, mask);
            int penalty = ComputePenalty(candidate, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestMask = mask;
                bestMatrix = candidate;
            }
        }

        _ = bestMask;
        return bestMatrix!;
    }

    public static string RenderSvg(string text, int quietZone = 3, string? cssClass = null)
    {
        bool[,] matrix = EncodeMatrix(text);
        int size = matrix.GetLength(0);
        int viewSize = size + (quietZone * 2);

        var path = new StringBuilder(size * size * 4);
        for (int y = 0; y < size; y++)
        {
            int runStart = -1;
            for (int x = 0; x <= size; x++)
            {
                bool dark = x < size && matrix[y, x];
                if (dark && runStart < 0)
                {
                    runStart = x;
                }
                else if (!dark && runStart >= 0)
                {
                    int runLen = x - runStart;
                    path.Append('M').Append(runStart + quietZone).Append(',').Append(y + quietZone)
                        .Append('h').Append(runLen).Append("v1h-").Append(runLen).Append('z');
                    runStart = -1;
                }
            }
        }

        string classAttr = string.IsNullOrWhiteSpace(cssClass) ? "" : $" class=\"{System.Net.WebUtility.HtmlEncode(cssClass)}\"";
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {viewSize} {viewSize}\" shape-rendering=\"crispEdges\" role=\"img\" aria-label=\"QR Code\"{classAttr}>" +
               $"<rect width=\"{viewSize}\" height=\"{viewSize}\" fill=\"#fff\"/>" +
               $"<path d=\"{path}\" fill=\"#0f172a\"/>" +
               "</svg>";
    }

    private static VersionSpec SelectVersion(int byteLength)
    {
        foreach (var spec in Specs)
        {
            int countBits = spec.Version <= 9 ? 8 : 16;
            int neededBits = 4 + countBits + (byteLength * 8);
            if (neededBits <= spec.DataCapacityBytes * 8)
            {
                return spec;
            }
        }

        throw new ArgumentException($"QR payload ({byteLength} bytes) exceeds supported max capacity (Version 10-M).");
    }

    private static byte[] BuildDataCodewords(byte[] payload, VersionSpec spec)
    {
        int totalBits = spec.DataCapacityBytes * 8;
        var bits = new List<bool>(totalBits);

        // Mode indicator: Byte mode = 0100.
        AppendBits(bits, 0b0100, 4);

        // Character count indicator.
        int countBits = spec.Version <= 9 ? 8 : 16;
        AppendBits(bits, payload.Length, countBits);

        foreach (byte b in payload)
        {
            AppendBits(bits, b, 8);
        }

        // Terminator (up to 4 zero bits).
        int terminator = Math.Min(4, totalBits - bits.Count);
        AppendBits(bits, 0, terminator);

        // Byte boundary padding.
        while (bits.Count % 8 != 0)
        {
            bits.Add(false);
        }

        var codewords = new byte[spec.DataCapacityBytes];
        int idx = 0;
        for (int i = 0; i < bits.Count; i += 8)
        {
            byte val = 0;
            for (int j = 0; j < 8; j++)
            {
                val = (byte)((val << 1) | (bits[i + j] ? 1 : 0));
            }

            codewords[idx++] = val;
        }

        // Alternating pad codewords: 0xEC, 0x11.
        bool padToggle = true;
        while (idx < codewords.Length)
        {
            codewords[idx++] = padToggle ? (byte)0xEC : (byte)0x11;
            padToggle = !padToggle;
        }

        return codewords;
    }

    private static byte[] BuildInterleavedCodewords(byte[] data, VersionSpec spec)
    {
        int totalBlocks = spec.Group1Blocks + spec.Group2Blocks;
        var dataBlocks = new byte[totalBlocks][];
        var ecBlocks = new byte[totalBlocks][];
        byte[] generator = BuildRsGenerator(spec.EcCodewordsPerBlock);

        int offset = 0;
        int maxDataLen = 0;
        for (int b = 0; b < totalBlocks; b++)
        {
            int len = b < spec.Group1Blocks ? spec.Group1DataCodewords : spec.Group2DataCodewords;
            dataBlocks[b] = data[offset..(offset + len)];
            ecBlocks[b] = ComputeRsRemainder(dataBlocks[b], generator, spec.EcCodewordsPerBlock);
            offset += len;
            if (len > maxDataLen)
            {
                maxDataLen = len;
            }
        }

        var result = new List<byte>(spec.TotalCodewords);
        for (int i = 0; i < maxDataLen; i++)
        {
            for (int b = 0; b < totalBlocks; b++)
            {
                if (i < dataBlocks[b].Length)
                {
                    result.Add(dataBlocks[b][i]);
                }
            }
        }

        for (int i = 0; i < spec.EcCodewordsPerBlock; i++)
        {
            for (int b = 0; b < totalBlocks; b++)
            {
                result.Add(ecBlocks[b][i]);
            }
        }

        return [.. result];
    }

    private static byte[] BuildRsGenerator(int degree)
    {
        var poly = new byte[degree];
        poly[degree - 1] = 1;
        int root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                poly[j] = GfMul(poly[j], (byte)root);
                if (j + 1 < degree)
                {
                    poly[j] ^= poly[j + 1];
                }
            }

            root = GfMul((byte)root, 0x02);
        }

        return poly;
    }

    private static byte[] ComputeRsRemainder(byte[] data, byte[] generator, int ecCount)
    {
        var rem = new byte[ecCount];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, ecCount - 1);
            rem[ecCount - 1] = 0;
            for (int i = 0; i < ecCount; i++)
            {
                rem[i] ^= GfMul(generator[i], factor);
            }
        }

        return rem;
    }

    private static byte GfMul(byte a, byte b) =>
        a == 0 || b == 0 ? (byte)0 : GfExp[GfLog[a] + GfLog[b]];

    private static void AppendBits(List<bool> bits, int value, int length)
    {
        for (int i = length - 1; i >= 0; i--)
        {
            bits.Add(((value >> i) & 1) != 0);
        }
    }

    private static void DrawFinderPattern(bool[,] modules, bool[,] isFunction, int left, int top)
    {
        for (int dy = 0; dy < 7; dy++)
        {
            for (int dx = 0; dx < 7; dx++)
            {
                int x = left + dx;
                int y = top + dy;
                bool dark = dx is 0 or 6 || dy is 0 or 6 || (dx is >= 2 and <= 4 && dy is >= 2 and <= 4);
                modules[y, x] = dark;
                isFunction[y, x] = true;
            }
        }
    }

    private static void DrawSeparators(bool[,] isFunction, int size)
    {
        for (int i = 0; i < 8; i++)
        {
            // Top-left
            isFunction[7, i] = true;
            isFunction[i, 7] = true;
            // Top-right
            isFunction[7, size - 1 - i] = true;
            isFunction[i, size - 8] = true;
            // Bottom-left
            isFunction[size - 8, i] = true;
            isFunction[size - 1 - i, 7] = true;
        }
    }

    private static void DrawAlignmentPatterns(bool[,] modules, bool[,] isFunction, int[] centers)
    {
        foreach (int cy in centers)
        {
            foreach (int cx in centers)
            {
                // Skip corners overlapping finder patterns.
                if (isFunction[cy, cx])
                {
                    continue;
                }

                for (int dy = -2; dy <= 2; dy++)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        bool dark = Math.Max(Math.Abs(dx), Math.Abs(dy)) is 0 or 2;
                        modules[cy + dy, cx + dx] = dark;
                        isFunction[cy + dy, cx + dx] = true;
                    }
                }
            }
        }
    }

    private static void DrawTimingPatterns(bool[,] modules, bool[,] isFunction, int size)
    {
        for (int i = 8; i < size - 8; i++)
        {
            bool dark = (i & 1) == 0;
            modules[6, i] = dark;
            isFunction[6, i] = true;
            modules[i, 6] = dark;
            isFunction[i, 6] = true;
        }
    }

    private static void ReserveFormatInfo(bool[,] isFunction, int size)
    {
        for (int i = 0; i <= 8; i++)
        {
            isFunction[8, i] = true;
            isFunction[i, 8] = true;
        }

        for (int i = 0; i < 8; i++)
        {
            isFunction[8, size - 1 - i] = true;
            isFunction[size - 1 - i, 8] = true;
        }
    }

    private static void DrawFormatInfo(bool[,] modules, int size, int mask)
    {
        // ECC Level M indicator = 00.
        int data = mask & 0b111;
        int rem = data << 10;
        for (int i = 0; i < 5; i++)
        {
            if (((rem >> (14 - i)) & 1) != 0)
            {
                rem ^= 0x537 << (4 - i);
            }
        }

        int bits = ((data << 10) | rem) ^ 0x5412;

        // Top-left copy.
        for (int i = 0; i <= 5; i++)
        {
            modules[8, i] = GetBit(bits, 14 - i);
        }

        modules[8, 7] = GetBit(bits, 8);
        modules[8, 8] = GetBit(bits, 7);
        modules[7, 8] = GetBit(bits, 6);
        for (int i = 0; i <= 5; i++)
        {
            modules[5 - i, 8] = GetBit(bits, 5 - i);
        }

        // Bottom-left & top-right split copy.
        for (int i = 0; i <= 6; i++)
        {
            modules[size - 1 - i, 8] = GetBit(bits, 14 - i);
        }

        for (int i = 0; i <= 7; i++)
        {
            modules[8, size - 8 + i] = GetBit(bits, 7 - i);
        }
    }

    private static void DrawVersionInfo(bool[,] modules, bool[,] isFunction, int version, int size)
    {
        int rem = version << 12;
        for (int i = 0; i < 6; i++)
        {
            if (((rem >> (17 - i)) & 1) != 0)
            {
                rem ^= 0x1F25 << (5 - i);
            }
        }

        int bits = (version << 12) | rem;
        for (int i = 0; i < 18; i++)
        {
            bool dark = GetBit(bits, i);
            int a = size - 11 + (i % 3);
            int b = i / 3;
            modules[a, b] = dark;
            isFunction[a, b] = true;
            modules[b, a] = dark;
            isFunction[b, a] = true;
        }
    }

    private static void PlaceCodewords(bool[,] modules, bool[,] isFunction, byte[] data, int size)
    {
        int bitIdx = 0;
        int totalBits = data.Length * 8;
        bool upward = true;

        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            for (int step = 0; step < size; step++)
            {
                int y = upward ? size - 1 - step : step;
                for (int dx = 0; dx < 2; dx++)
                {
                    int x = right - dx;
                    if (isFunction[y, x])
                    {
                        continue;
                    }

                    bool dark = false;
                    if (bitIdx < totalBits)
                    {
                        dark = ((data[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) != 0;
                        bitIdx++;
                    }

                    modules[y, x] = dark;
                }
            }

            upward = !upward;
        }
    }

    private static void ApplyMask(bool[,] modules, bool[,] isFunction, int size, int mask)
    {
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (isFunction[y, x])
                {
                    continue;
                }

                bool invert = mask switch
                {
                    0 => ((y + x) & 1) == 0,
                    1 => (y & 1) == 0,
                    2 => x % 3 == 0,
                    3 => (y + x) % 3 == 0,
                    4 => (((y / 2) + (x / 3)) & 1) == 0,
                    5 => ((y * x) % 2) + ((y * x) % 3) == 0,
                    6 => (((y * x) % 2) + ((y * x) % 3)) % 2 == 0,
                    7 => (((y + x) % 2) + ((y * x) % 3)) % 2 == 0,
                    _ => false,
                };

                if (invert)
                {
                    modules[y, x] = !modules[y, x];
                }
            }
        }
    }

    private static int ComputePenalty(bool[,] m, int size)
    {
        int penalty = 0;

        // Rule 1: runs of 5+ same-color modules in rows & cols.
        for (int i = 0; i < size; i++)
        {
            int rowRun = 1;
            int colRun = 1;
            for (int j = 1; j < size; j++)
            {
                if (m[i, j] == m[i, j - 1])
                {
                    rowRun++;
                    if (rowRun == 5) penalty += 3;
                    else if (rowRun > 5) penalty += 1;
                }
                else rowRun = 1;

                if (m[j, i] == m[j - 1, i])
                {
                    colRun++;
                    if (colRun == 5) penalty += 3;
                    else if (colRun > 5) penalty += 1;
                }
                else colRun = 1;
            }
        }

        // Rule 2: 2x2 blocks.
        for (int y = 0; y < size - 1; y++)
        {
            for (int x = 0; x < size - 1; x++)
            {
                bool c = m[y, x];
                if (m[y, x + 1] == c && m[y + 1, x] == c && m[y + 1, x + 1] == c)
                {
                    penalty += 3;
                }
            }
        }

        // Rule 4: dark ratio deviation from 50%.
        int darkCount = 0;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (m[y, x]) darkCount++;

        int total = size * size;
        int pct = (darkCount * 100) / total;
        penalty += (Math.Abs(pct - 50) / 5) * 10;
        return penalty;
    }

    private static bool GetBit(int value, int bitIndex) => ((value >> bitIndex) & 1) != 0;
}
