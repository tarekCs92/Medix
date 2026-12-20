using System.Text.Json;

namespace Medix.SharedKernel;

public static class ProductTypes
{
    public const string Drug = "drug";
    public const string Cosmetic = "cosmetic";
    public const string Supplement = "supplement";
    public const string Device = "device";
    public const string Other = "other";

    public static readonly string[] All = [Drug, Cosmetic, Supplement, Device, Other];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim().ToLowerInvariant());

    public static string Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Drug : value.Trim().ToLowerInvariant();

    public static string ArabicLabel(string? value) => value?.ToLowerInvariant() switch
    {
        Drug => "دواء",
        Cosmetic => "مستحضر تجميل",
        Supplement => "مكمل غذائي",
        Device => "جهاز طبي",
        Other => "أخرى",
        _ => value ?? "دواء",
    };

    public static string EnglishLabel(string? value) => value?.ToLowerInvariant() switch
    {
        Drug => "Drug",
        Cosmetic => "Cosmetic",
        Supplement => "Supplement",
        Device => "Device",
        Other => "Other",
        _ => value ?? "Drug",
    };
}

public sealed record UnitTemplateItem(string Name, int Factor);

public static class UnitTemplateHelper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public static IReadOnlyList<UnitTemplateItem> Default => [new("علبة", 1)];

    public static IReadOnlyList<UnitTemplateItem> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Default;
        }

        try
        {
            var items = JsonSerializer.Deserialize<List<UnitTemplateItem>>(json, JsonOptions);
            return items is { Count: > 0 } ? items : Default;
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    public static string Serialize(IReadOnlyList<UnitTemplateItem> units) =>
        JsonSerializer.Serialize(units, JsonOptions);

    public static string? Validate(IReadOnlyList<UnitTemplateItem>? units)
    {
        if (units is null || units.Count == 0)
        {
            return "لازم تضيف وحدة واحدة على الأقل";
        }

        var factors = new HashSet<int>();
        int baseCount = 0;

        foreach (var unit in units)
        {
            if (string.IsNullOrWhiteSpace(unit.Name))
            {
                return "اسم الوحدة مطلوب";
            }

            if (unit.Factor < 1)
            {
                return "معامل الوحدة لازم يكون 1 أو أكبر";
            }

            if (!factors.Add(unit.Factor))
            {
                return $"معامل الوحدة ({unit.Factor}) متكرر";
            }

            if (unit.Factor == 1)
            {
                baseCount++;
            }
        }

        if (baseCount != 1)
        {
            return "لازم يكون في وحدة أساسية واحدة بالظبط معاملها = 1";
        }

        return null;
    }

    /// <summary>
    /// Builds a unit hierarchy from simple Excel columns (strip_count, strip_units).
    /// </summary>
    public static IReadOnlyList<UnitTemplateItem> BuildFromShorthand(string? packName, int? stripCount, int? stripUnits)
    {
        string pack = string.IsNullOrWhiteSpace(packName) ? "علبة" : packName.Trim();

        if (stripCount is > 1 && stripUnits is > 1)
        {
            return
            [
                new(pack, stripCount.Value * stripUnits.Value),
                new("شريط", stripUnits.Value),
                new("قرص", 1),
            ];
        }

        if (stripCount is > 1)
        {
            return
            [
                new(pack, stripCount.Value),
                new("شريط", 1),
            ];
        }

        if (stripUnits is > 1)
        {
            return
            [
                new(pack, stripUnits.Value),
                new("قرص", 1),
            ];
        }

        return [new(pack, 1)];
    }
}
