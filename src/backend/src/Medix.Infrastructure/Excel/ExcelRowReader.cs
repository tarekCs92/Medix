using System.Globalization;
using MiniExcelLibs;

namespace Medix.Infrastructure.Excel;

public static class ExcelRowReader
{
    public const long MaxImportBytes = 15 * 1024 * 1024; // 15 MB

    public static bool TryResolveExcelType(string fileName, out ExcelType excelType)
    {
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext == ".xlsx")
        {
            excelType = ExcelType.XLSX;
            return true;
        }

        if (ext == ".csv")
        {
            excelType = ExcelType.CSV;
            return true;
        }

        excelType = ExcelType.UNKNOWN;
        return false;
    }

    public static IReadOnlyList<Dictionary<string, string?>> ReadRows(Stream stream, ExcelType excelType)
    {
        var result = new List<Dictionary<string, string?>>();
        foreach (var raw in stream.Query(useHeaderRow: true, excelType: excelType))
        {
            if (raw is not IDictionary<string, object?> dict)
            {
                continue;
            }

            var row = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            bool anyValue = false;
            foreach (var (key, value) in dict)
            {
                if (string.IsNullOrWhiteSpace(key))
                {
                    continue;
                }

                string normalizedKey = NormalizeHeader(key);
                string? text = FormatValue(value);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    anyValue = true;
                }

                row[normalizedKey] = text;
            }

            if (anyValue)
            {
                result.Add(row);
            }
        }

        return result;
    }

    public static string? GetString(IReadOnlyDictionary<string, string?> row, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (row.TryGetValue(NormalizeHeader(key), out string? val) && !string.IsNullOrWhiteSpace(val))
            {
                return val.Trim();
            }
        }

        return null;
    }

    public static decimal? GetDecimal(IReadOnlyDictionary<string, string?> row, params string[] keys)
    {
        string? raw = GetString(row, keys);
        if (raw is null)
        {
            return null;
        }

        return decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal value)
            ? value
            : null;
    }

    public static int? GetInt(IReadOnlyDictionary<string, string?> row, params string[] keys)
    {
        string? raw = GetString(row, keys);
        if (raw is null)
        {
            return null;
        }

        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int intVal))
        {
            return intVal;
        }

        if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal decVal)
            && decVal == Math.Truncate(decVal))
        {
            return (int)decVal;
        }

        return null;
    }

    public static bool? GetBool(IReadOnlyDictionary<string, string?> row, params string[] keys)
    {
        string? raw = GetString(row, keys);
        if (raw is null)
        {
            return null;
        }

        return raw.ToLowerInvariant() switch
        {
            "1" or "true" or "yes" or "y" or "نعم" or "اه" or "صح" => true,
            "0" or "false" or "no" or "n" or "لا" or "غلط" => false,
            _ => null,
        };
    }

    private static string NormalizeHeader(string header) =>
        header.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');

    private static string? FormatValue(object? value) => value switch
    {
        null => null,
        string s => string.IsNullOrWhiteSpace(s) ? null : s.Trim(),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()?.Trim(),
    };
}
