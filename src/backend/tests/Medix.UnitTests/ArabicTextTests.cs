using Medix.SharedKernel;

namespace Medix.UnitTests;

public class ArabicTextTests
{
    [Theory]
    [InlineData("أموكسيسيلين", "اموكسيسيلين")]
    [InlineData("إبوبروفين", "ابوبروفين")]
    [InlineData("آمن", "امن")]
    [InlineData("مستشفى", "مستشفي")]
    [InlineData("صيدلية", "صيدليه")]
    [InlineData("بَنَادُول", "بنادول")]
    [InlineData("بـــنادول", "بنادول")]
    [InlineData("كونجستال ٥٠٠", "كونجستال 500")]
    [InlineData("  Panadol   EXTRA ", "panadol extra")]
    public void Normalize_unifies_spelling_variants(string input, string expected) =>
        Assert.Equal(expected, ArabicText.Normalize(input));

    [Fact]
    public void Normalize_handles_null_and_blank() =>
        Assert.Equal(string.Empty, ArabicText.Normalize("   "));

    [Fact]
    public void BuildSearchText_joins_non_empty_parts() =>
        Assert.Equal("بنادول panadol باراسيتامول", ArabicText.BuildSearchText("بنادول", null, "Panadol", "باراسيتامول"));
}
