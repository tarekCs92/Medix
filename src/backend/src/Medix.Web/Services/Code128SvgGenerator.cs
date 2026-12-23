using System.Text;

namespace Medix.Web.Services;

/// <summary>
/// Code 128 (set B) barcode for the invoice number on receipts: inline SVG for the browser, bar widths for the
/// Print Agent (which compiles this same file). No external packages.
/// </summary>
public static class Code128SvgGenerator
{
    private const int StartB = 104;
    private const int Stop = 106;
    private const int QuietZoneModules = 10;

    // Bar/space widths of symbols 0-106 (ISO/IEC 15417).
    private static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
    ];

    /// <summary>Symbol values including start, checksum, and stop. Null when the text has characters outside ASCII 32-126.</summary>
    public static IReadOnlyList<int>? Encode(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Any(c => c is < ' ' or > '~'))
        {
            return null;
        }

        var symbols = new List<int> { StartB };
        symbols.AddRange(text.Select(c => c - ' '));
        int checksum = StartB + text.Select((c, i) => (c - ' ') * (i + 1)).Sum();
        symbols.Add(checksum % 103);
        symbols.Add(Stop);
        return symbols;
    }

    /// <summary>Alternating bar/space widths in modules, bar first. Null when the text cannot be encoded.</summary>
    public static IReadOnlyList<int>? Widths(string text) =>
        Encode(text)?.SelectMany(s => Patterns[s]).Select(c => c - '0').ToList();

    /// <summary>Empty string when the text cannot be encoded.</summary>
    public static string ToSvg(string text, int height = 40)
    {
        if (Encode(text) is not { } symbols)
        {
            return string.Empty;
        }

        var bars = new StringBuilder();
        int x = QuietZoneModules;
        foreach (string pattern in symbols.Select(s => Patterns[s]))
        {
            for (int i = 0; i < pattern.Length; i++)
            {
                int width = pattern[i] - '0';
                if (i % 2 == 0)
                {
                    bars.Append($"M{x} 0h{width}v{height}h-{width}z");
                }

                x += width;
            }
        }

        int total = x + QuietZoneModules;
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {total} {height}\" preserveAspectRatio=\"none\" "
            + $"shape-rendering=\"crispEdges\" role=\"img\"><path d=\"{bars}\" fill=\"#000\"/></svg>";
    }
}
