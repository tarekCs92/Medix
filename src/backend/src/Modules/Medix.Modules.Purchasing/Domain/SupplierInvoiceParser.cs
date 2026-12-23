using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Medix.SharedKernel;

namespace Medix.Modules.Purchasing.Domain;

public static class ImportFields
{
    public const string Code = "code";
    public const string Barcode = "barcode";
    public const string Name = "name";
    public const string Qty = "qty";
    public const string Bonus = "bonus";
    public const string SellPrice = "sell_price";
    public const string UnitCost = "unit_cost";
    public const string NetCost = "net_cost";
    public const string DiscountPct = "discount_pct";
    public const string TaxRate = "tax_rate";
    public const string LineTotal = "line_total";
    public const string BatchNo = "batch_no";
    public const string Expiry = "expiry";

    public static readonly string[] All =
        [Code, Barcode, Name, Qty, Bonus, SellPrice, UnitCost, NetCost, DiscountPct, TaxRate, LineTotal, BatchNo, Expiry];
}

public sealed record ParsedInvoiceRow(
    int RowNo,
    string? Code,
    string? Barcode,
    string? Name,
    decimal Qty,
    decimal BonusQty,
    decimal? UnitCost,
    decimal DiscountPct,
    decimal? TaxRate,
    string? BatchNo,
    DateOnly? ExpiryDate,
    bool ExpiryUnreadable,
    decimal? SellPrice);

public sealed record ParsedInvoice(IReadOnlyList<ParsedInvoiceRow> Rows, IReadOnlyList<int> SkippedRows);

/// <summary>Reads the grid of a supplier's invoice file: finds the header, guesses the columns, parses the values.</summary>
public static partial class SupplierInvoiceParser
{
    private const int HeaderSearchRows = 30;

    // Longer phrases win, so "سعر الجمهور" is not taken for "سعر". An empty field means "known, but not ours".
    private static readonly (string Field, string[] Phrases)[] Synonyms =
    [
        (ImportFields.Barcode, ["باركود", "الباركود", "barcode", "gtin", "الكود الدولي"]),
        (ImportFields.Code, ["كود الصنف", "رقم الصنف", "الكود", "كود", "item code", "item no", "code"]),
        (ImportFields.Name, ["اسم الصنف", "الصنف", "اسم المنتج", "المنتج", "البيان", "الاسم", "item name", "product name", "product", "description", "item", "name"]),
        (ImportFields.Bonus, ["بونص", "البونص", "كميه مجانيه", "كميه البونص", "مجاني", "هديه", "bonus", "bonus qty", "free", "foc"]),
        (ImportFields.Qty, ["الكميه", "كميه", "العدد", "عدد", "qty", "quantity"]),
        (ImportFields.SellPrice, ["سعر الجمهور", "سعر جمهور", "جمهور", "الجمهور", "سعر البيع", "public price", "retail price", "selling price"]),
        (ImportFields.NetCost, ["صافي السعر", "السعر الصافي", "سعر الصافي", "صافي سعر الوحده", "السعر بعد الخصم", "سعر بعد الخصم", "net price", "net unit price"]),
        (ImportFields.UnitCost, ["سعر الصيدلي", "سعر الشراء", "سعر الوحده", "التكلفه", "تكلفه", "السعر", "سعر", "unit price", "unit cost", "price", "cost"]),
        (ImportFields.DiscountPct, ["نسبه الخصم", "الخصم", "خصم", "discount", "discount percent", "disc"]),
        (ImportFields.TaxRate, ["نسبه الضريبه", "الضريبه", "ضريبه", "tax", "vat"]),
        (ImportFields.LineTotal, ["القيمه", "قيمه", "الاجمالي", "اجمالي", "صافي القيمه", "الصافي", "صافي", "total", "line total", "amount", "net"]),
        (ImportFields.BatchNo, ["رقم التشغيله", "التشغيله", "تشغيله", "الباتش", "batch no", "batch", "lot", "lot no"]),
        (ImportFields.Expiry, ["تاريخ الصلاحيه", "الصلاحيه", "صلاحيه", "تاريخ الانتهاء", "الانتهاء", "expiry date", "expiry", "exp date", "exp"]),
        ("", ["قيمه الخصم", "مبلغ الخصم", "discount value", "discount amount", "قيمه الضريبه", "tax amount", "vat amount", "الوحده", "تاريخ الانتاج"]),
    ];

    private static readonly string[] ExpiryFullFormats =
        ["yyyy-M-d", "yyyy/M/d", "d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "M/d/yyyy", "M-d-yyyy", "d/M/yy", "d-M-yy", "yyyyMMdd"];

    private static readonly string[] ExpiryMonthFormats =
        ["M/yyyy", "M-yyyy", "M.yyyy", "yyyy/M", "yyyy-M", "M/yy", "M-yy", "MMM-yy", "MMM yy", "MMM-yyyy", "MMM yyyy", "MMMM yyyy", "yyyyMM"];

    /// <summary>Lower case, one spelling per Arabic letter, punctuation as spaces.</summary>
    public static string NormalizeWords(string? text)
    {
        var sb = new StringBuilder();
        foreach (char c in ArabicText.Normalize(text))
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
            }
            else if (sb.Length > 0 && sb[^1] != ' ')
            {
                sb.Append(' ');
            }
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>Index of the header row and field → column. The first row with content when nothing looks like a header.</summary>
    public static (int HeaderRow, Dictionary<string, int> Mapping) Detect(IReadOnlyList<string?[]> rows)
    {
        int bestRow = -1;
        var best = new Dictionary<string, int>();
        for (int r = 0; r < Math.Min(rows.Count, HeaderSearchRows); r++)
        {
            var map = GuessColumns(rows[r]);
            if (map.Count >= 2 && map.Count > best.Count)
            {
                (bestRow, best) = (r, map);
            }
        }

        return bestRow >= 0
            ? (bestRow, best)
            : (Math.Max(0, rows.ToList().FindIndex(r => r.Count(c => !string.IsNullOrWhiteSpace(c)) >= 2)), best);
    }

    public static Dictionary<string, int> GuessColumns(IReadOnlyList<string?> header)
    {
        var hits = new List<(int Score, int Column, string Field)>();
        for (int c = 0; c < header.Count; c++)
        {
            string text = $" {NormalizeWords(header[c])} ";
            foreach (var (field, phrases) in Synonyms)
            {
                int score = phrases.Where(p => text.Contains($" {p} ", StringComparison.Ordinal))
                    .Select(p => p.Length + (text.Length == p.Length + 2 ? 1000 : 0))
                    .DefaultIfEmpty(0).Max();
                if (score > 0)
                {
                    hits.Add((score, c, field));
                }
            }
        }

        var map = new Dictionary<string, int>();
        var usedColumns = new HashSet<int>();
        foreach (var (_, column, field) in hits.OrderByDescending(h => h.Score).ThenBy(h => h.Column))
        {
            if (usedColumns.Contains(column) || (field.Length > 0 && map.ContainsKey(field)))
            {
                continue;
            }

            usedColumns.Add(column);
            if (field.Length > 0)
            {
                map[field] = column;
            }
        }

        return map;
    }

    /// <summary>
    /// Values below the header. Rows without a quantity (titles, totals) are reported as skipped.
    /// The cost is the net price when the file has one, else the price before discount, else the public price;
    /// the discount applies to the last two only.
    /// </summary>
    public static ParsedInvoice Parse(IReadOnlyList<string?[]> rows, int headerRow, IReadOnlyDictionary<string, int> mapping)
    {
        string? Cell(string?[] row, string field) =>
            mapping.TryGetValue(field, out int c) && c >= 0 && c < row.Length && !string.IsNullOrWhiteSpace(row[c]) ? row[c]!.Trim() : null;

        // Excel stores a cell formatted as 25% as 0.25.
        bool AsFraction(string field)
        {
            var values = rows.Skip(headerRow + 1).Select(r => Cell(r, field)).Where(v => v is not null && !v.Contains('%'))
                .Select(ParseNumber).Where(v => v > 0m).ToList();
            return values.Count > 0 && values.All(v => v < 1m);
        }

        bool discountIsFraction = AsFraction(ImportFields.DiscountPct);
        bool taxIsFraction = AsFraction(ImportFields.TaxRate);
        decimal? Percent(string? cell, bool fraction) =>
            ParseNumber(cell) is { } v ? Math.Clamp(fraction && !cell!.Contains('%') ? v * 100m : v, 0m, 100m) : null;

        var parsed = new List<ParsedInvoiceRow>();
        var skipped = new List<int>();
        for (int r = headerRow + 1; r < rows.Count; r++)
        {
            var row = rows[r];
            if (row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            string? code = Cell(row, ImportFields.Code);
            string? barcode = Cell(row, ImportFields.Barcode);
            string? name = Cell(row, ImportFields.Name);
            var (qty, qtyBonus) = ParseQty(Cell(row, ImportFields.Qty));
            decimal bonus = Math.Max(0m, ParseNumber(Cell(row, ImportFields.Bonus)) ?? qtyBonus);
            if ((code ?? barcode ?? name) is null || qty + bonus <= 0m)
            {
                skipped.Add(r + 1);
                continue;
            }

            decimal? sell = Positive(ParseNumber(Cell(row, ImportFields.SellPrice)));
            decimal? net = Positive(ParseNumber(Cell(row, ImportFields.NetCost)));
            decimal? gross = Positive(ParseNumber(Cell(row, ImportFields.UnitCost))) ?? sell;
            decimal discount = Percent(Cell(row, ImportFields.DiscountPct), discountIsFraction) ?? 0m;
            if (net is not null)
            {
                (gross, discount) = (net, 0m);
            }
            else if (gross is null && qty > 0m && Positive(ParseNumber(Cell(row, ImportFields.LineTotal))) is { } total)
            {
                (gross, discount) = (total / qty, 0m);
            }

            string? expiryText = Cell(row, ImportFields.Expiry);
            var expiry = ParseExpiry(expiryText);
            parsed.Add(new ParsedInvoiceRow(
                r + 1, code, barcode, name, qty, bonus,
                gross is { } g ? decimal.Round(g, 4, MidpointRounding.AwayFromZero) : null,
                decimal.Round(discount, 2, MidpointRounding.AwayFromZero),
                Percent(Cell(row, ImportFields.TaxRate), taxIsFraction),
                Cell(row, ImportFields.BatchNo), expiry, expiryText is not null && expiry is null,
                sell is { } s ? PurchaseCalculator.RoundMoney(s) : null));
        }

        return new ParsedInvoice(parsed, skipped);
    }

    public static decimal? ParseNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string s = CurrencyPattern().Replace(ArabicText.Normalize(text), "")
            .Replace("%", "").Replace("٪", "").Replace(" ", "").Replace('٫', '.').Replace("٬", "").Replace('،', ',');
        int comma = s.LastIndexOf(','), dot = s.LastIndexOf('.');
        if (comma >= 0 && (dot > comma || ThousandsPattern().IsMatch(s)))
        {
            s = s.Replace(",", "");
        }
        else if (comma >= 0)
        {
            s = s.Replace(".", "").Replace(',', '.');
        }

        return decimal.TryParse(s, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out decimal value) ? value : null;
    }

    /// <summary>"10" or the common "10+1" (paid + bonus).</summary>
    public static (decimal Qty, decimal Bonus) ParseQty(string? text)
    {
        string[] parts = (text ?? "").Split('+');
        return parts.Length == 2 && ParseNumber(parts[0]) is { } q && ParseNumber(parts[1]) is { } b
            ? (Math.Max(0m, q), Math.Max(0m, b))
            : (Math.Max(0m, ParseNumber(text) ?? 0m), 0m);
    }

    /// <summary>
    /// Packs carry month and year, valid to the end of that month. Excel turns "5/2027" into 2027-05-01, so day 1 also
    /// means the whole month.
    /// </summary>
    public static DateOnly? ParseExpiry(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string s = ArabicText.Normalize(text);
        int time = s.IndexOf(" 0", StringComparison.Ordinal);
        if (time > 0 && s.Contains(':'))
        {
            s = s[..time];
        }

        foreach (string format in ExpiryFullFormats)
        {
            if (DateOnly.TryParseExact(s, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var full) && IsPlausible(full))
            {
                return full.Day == 1 ? EndOfMonth(full) : full;
            }
        }

        foreach (string format in ExpiryMonthFormats)
        {
            if (DateOnly.TryParseExact(s, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) && IsPlausible(month))
            {
                return EndOfMonth(month);
            }
        }

        if (double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double serial) && serial is > 36526 and < 73050)
        {
            var date = DateOnly.FromDateTime(DateTime.FromOADate(serial));
            return date.Day == 1 ? EndOfMonth(date) : date;
        }

        return null;
    }

    private static bool IsPlausible(DateOnly date) => date.Year is >= 2000 and < 2100;

    private static DateOnly EndOfMonth(DateOnly date) => new(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month));

    private static decimal? Positive(decimal? value) => value > 0m ? value : null;

    [GeneratedRegex(@"ج\.?\s?م\.?|جنيه|egp|l\.?e\.?")]
    private static partial Regex CurrencyPattern();

    [GeneratedRegex(@"^-?\d{1,3}(,\d{3})+$")]
    private static partial Regex ThousandsPattern();
}

/// <summary>Finds the product whose name is closest to a supplier's wording; the result is a suggestion to confirm.</summary>
public sealed class ProductNameMatcher
{
    private const double MinScore = 0.5;
    private readonly Dictionary<string, List<int>> _index = new(StringComparer.Ordinal);
    private readonly List<(Guid Id, string Name, int Words)> _names = [];

    public ProductNameMatcher(IEnumerable<(Guid Id, string? NameAr, string? NameEn)> products)
    {
        foreach (var (id, ar, en) in products)
        {
            foreach (string name in new[] { ar, en }.Select(Prepare).Where(n => n.Length > 0).Distinct())
            {
                string[] words = name.Split(' ').Distinct().ToArray();
                foreach (string word in words)
                {
                    if (!_index.TryGetValue(word, out var list))
                    {
                        _index[word] = list = [];
                    }

                    list.Add(_names.Count);
                }

                _names.Add((id, name, words.Length));
            }
        }
    }

    /// <summary>Exact = same name (one product only has it). Otherwise the best shared-word score, first word included.</summary>
    public (Guid ProductId, bool Exact)? Find(string? text)
    {
        string name = Prepare(text);
        if (name.Length == 0)
        {
            return null;
        }

        string[] words = name.Split(' ').Distinct().ToArray();
        var shared = new Dictionary<int, int>();
        foreach (string word in words)
        {
            foreach (int i in _index.GetValueOrDefault(word) ?? [])
            {
                shared[i] = shared.GetValueOrDefault(i) + 1;
            }
        }

        var exact = shared.Keys.Where(i => _names[i].Name == name).Select(i => _names[i].Id).Distinct().ToList();
        if (exact.Count == 1)
        {
            return (exact[0], true);
        }

        var best = shared
            .Select(kv => (Entry: _names[kv.Key], Score: 2.0 * kv.Value / (words.Length + _names[kv.Key].Words)))
            .Where(x => x.Score >= MinScore && x.Entry.Name.Split(' ')[0] == words[0])
            .OrderByDescending(x => x.Score).ThenBy(x => x.Entry.Name, StringComparer.Ordinal)
            .FirstOrDefault();
        return best.Entry.Id == Guid.Empty ? null : (best.Entry.Id, false);
    }

    // "500mg" and "500 mg" are the same words.
    private static string Prepare(string? text)
    {
        string s = SupplierInvoiceParser.NormalizeWords(text);
        var sb = new StringBuilder(s.Length + 4);
        for (int i = 0; i < s.Length; i++)
        {
            if (i > 0 && s[i] != ' ' && s[i - 1] != ' ' && char.IsDigit(s[i]) != char.IsDigit(s[i - 1]))
            {
                sb.Append(' ');
            }

            sb.Append(s[i]);
        }

        return sb.ToString();
    }
}
