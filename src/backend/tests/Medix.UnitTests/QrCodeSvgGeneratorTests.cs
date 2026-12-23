using Medix.Web.Services;

namespace Medix.UnitTests;

public sealed class QrCodeSvgGeneratorTests
{
    [Theory]
    [InlineData("http://localhost:5080/p/alpha/B01", 29)] // 33 bytes -> Version 3-M (29x29)
    [InlineData("https://medix.eg/p/shifa/B01", 29)]        // 28 bytes (+12 header bits) -> Version 3-M (29x29)
    [InlineData("hi", 21)]                                  // 2 bytes  -> Version 1-M (21x21)
    public void EncodeMatrix_GeneratesExpectedVersionSizeAndFinderPatterns(string text, int expectedSize)
    {
        bool[,] matrix = QrCodeSvgGenerator.EncodeMatrix(text);
        Assert.Equal(expectedSize, matrix.GetLength(0));
        Assert.Equal(expectedSize, matrix.GetLength(1));

        // Verify all 3 finder patterns (outer 7x7 border + inner 3x3 dark square).
        AssertFinder(matrix, 0, 0);
        AssertFinder(matrix, expectedSize - 7, 0);
        AssertFinder(matrix, 0, expectedSize - 7);
    }

    [Fact]
    public void RenderSvg_ProducesValidDeterministicSvgWithQuietZone()
    {
        string svg1 = QrCodeSvgGenerator.RenderSvg("https://medix.eg/p/alpha/B01", quietZone: 3, cssClass: "medix-qr-svg");
        string svg2 = QrCodeSvgGenerator.RenderSvg("https://medix.eg/p/alpha/B01", quietZone: 3, cssClass: "medix-qr-svg");

        Assert.Equal(svg1, svg2);
        Assert.StartsWith("<svg ", svg1);
        Assert.EndsWith("</svg>", svg1);
        Assert.Contains("viewBox=\"0 0 35 35\"", svg1); // 29 + 3*2
        Assert.Contains("class=\"medix-qr-svg\"", svg1);
        Assert.Contains("<path d=\"", svg1);
    }

    private static void AssertFinder(bool[,] m, int left, int top)
    {
        for (int dy = 0; dy < 7; dy++)
        {
            for (int dx = 0; dx < 7; dx++)
            {
                bool expected = dx is 0 or 6 || dy is 0 or 6 || (dx is >= 2 and <= 4 && dy is >= 2 and <= 4);
                Assert.Equal(expected, m[top + dy, left + dx]);
            }
        }
    }
}
