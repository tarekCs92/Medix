using Medix.Modules.Catalog.Domain;

namespace Medix.UnitTests;

public sealed class DrugAlternativeMatcherTests
{
    [Fact]
    public void Normalizes_synonyms_and_salt_forms()
    {
        Assert.Equal("paracetamol", DrugAlternativeMatcher.NormalizeIngredient("Acetaminophen"));
        Assert.Equal("salbutamol", DrugAlternativeMatcher.NormalizeIngredient("Albuterol"));
        Assert.Equal("diclofenac", DrugAlternativeMatcher.NormalizeIngredient("Diclofenac Potassium"));
        Assert.Equal("diclofenac", DrugAlternativeMatcher.NormalizeIngredient("Diclofenac Sodium"));
    }

    [Fact]
    public void Matches_exact_generics_regardless_of_ingredient_order_or_synonyms()
    {
        Assert.True(DrugAlternativeMatcher.IsExactGenericMatch(
            "Acetaminophen + Caffeine",
            "Caffeine + Paracetamol"));
        Assert.True(DrugAlternativeMatcher.IsExactGenericMatch(
            "Amoxycillin / Clavulanate",
            "Amoxicillin + Clavulanic Acid"));
        Assert.False(DrugAlternativeMatcher.IsExactGenericMatch(
            "Paracetamol",
            "Paracetamol + Caffeine"));
    }

    [Fact]
    public void Matches_therapeutic_class_case_insensitively()
    {
        Assert.True(DrugAlternativeMatcher.IsTherapeuticClassMatch("Antibiotic", "  antibiotic "));
        Assert.False(DrugAlternativeMatcher.IsTherapeuticClassMatch("Antibiotic", "NSAID"));
        Assert.False(DrugAlternativeMatcher.IsTherapeuticClassMatch(null, "Antibiotic"));
    }
}
