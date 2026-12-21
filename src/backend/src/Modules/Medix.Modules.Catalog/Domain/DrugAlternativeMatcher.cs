using System.Text.RegularExpressions;

namespace Medix.Modules.Catalog.Domain;

/// <summary>
/// Pure matcher distinguishing Exact Generics (same normalized active ingredient(s))
/// from Therapeutic Alternatives (same therapeutic class, different active ingredient).
/// </summary>
public static partial class DrugAlternativeMatcher
{
    private static readonly Dictionary<string, string> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["acetaminophen"] = "paracetamol",
        ["albuterol"] = "salbutamol",
        ["amoxycillin"] = "amoxicillin",
        ["clavulanate"] = "clavulanic acid",
        ["clavulanate potassium"] = "clavulanic acid",
        ["diclofenac potassium"] = "diclofenac",
        ["diclofenac sodium"] = "diclofenac",
        ["diclofenac diethylamine"] = "diclofenac",
        ["esomeprazole magnesium"] = "esomeprazole",
        ["pantoprazole sodium"] = "pantoprazole",
        ["bisoprolol fumarate"] = "bisoprolol",
        ["metformin hcl"] = "metformin",
        ["metformin hydrochloride"] = "metformin",
        ["cetirizine hcl"] = "cetirizine",
        ["cetirizine dihydrochloride"] = "cetirizine",
        ["fexofenadine hcl"] = "fexofenadine",
        ["xylometazoline hcl"] = "xylometazoline",
        ["azithromycin dihydrate"] = "azithromycin",
        ["ciprofloxacin hcl"] = "ciprofloxacin",
        ["clopidogrel bisulfate"] = "clopidogrel",
        ["atorvastatin calcium"] = "atorvastatin",
        ["chlorpheniramine maleate"] = "chlorpheniramine",
        ["brompheniramine maleate"] = "brompheniramine",
        ["pseudoephedrine hcl"] = "pseudoephedrine",
        ["fusidic acid"] = "fusidic acid",
    };

    public static string NormalizeIngredient(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string cleaned = raw.Trim().ToLowerInvariant();
        cleaned = NonWordSpace().Replace(cleaned, " ").Trim();

        if (Synonyms.TryGetValue(cleaned, out string? mapped))
        {
            return mapped;
        }

        return cleaned;
    }

    public static IReadOnlyList<string> SplitIngredients(string? genericName)
    {
        if (string.IsNullOrWhiteSpace(genericName))
        {
            return [];
        }

        return genericName
            .Split(['+', '/', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NormalizeIngredient)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string CanonicalGenericKey(string? genericName)
    {
        var parts = SplitIngredients(genericName);
        return parts.Count == 0 ? string.Empty : string.Join("+", parts);
    }

    public static bool IsExactGenericMatch(string? sourceGeneric, string? candidateGeneric)
    {
        string srcKey = CanonicalGenericKey(sourceGeneric);
        string candKey = CanonicalGenericKey(candidateGeneric);
        if (srcKey.Length == 0 || candKey.Length == 0)
        {
            return false;
        }

        return string.Equals(srcKey, candKey, StringComparison.OrdinalIgnoreCase);
    }

    public static bool MatchesAnyIngredientSet(IReadOnlyCollection<string> sourceIngredients, string? candidateGeneric)
    {
        if (sourceIngredients.Count == 0)
        {
            return false;
        }

        var candParts = SplitIngredients(candidateGeneric);
        if (candParts.Count == 0)
        {
            return false;
        }

        string normSrcKey = string.Join("+", sourceIngredients
            .Select(NormalizeIngredient)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase));

        string candKey = string.Join("+", candParts);
        if (string.Equals(normSrcKey, candKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // For a single-ingredient query (e.g., "Paracetamol"), also surface combinations? No — keep Exact Generics strictly exact.
        return false;
    }

    public static bool IsTherapeuticClassMatch(string? sourceClass, string? candidateClass)
    {
        if (string.IsNullOrWhiteSpace(sourceClass) || string.IsNullOrWhiteSpace(candidateClass))
        {
            return false;
        }

        return string.Equals(sourceClass.Trim(), candidateClass.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"[^a-z0-9\u0600-\u06FF\s]+")]
    private static partial Regex NonWordSpace();
}
