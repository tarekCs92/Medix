using Medix.Modules.Catalog.Domain;
using Medix.Modules.Platform.Domain;
using Medix.SharedKernel;

namespace Medix.UnitTests;

public class SearchTextTests
{
    [Fact]
    public void Master_drug_and_product_normalize_arabic_search_text()
    {
        var drug = new MasterDrug
        {
            Code = "med-1",
            TradeNameAr = "أُوجْمِنتين ١ جم",
            TradeNameEn = "Augmentin 1g",
            GenericName = "Amoxicillin + Clavulanic Acid",
            Manufacturer = "GSK",
        };
        drug.RebuildSearchText();

        Assert.Contains(ArabicText.Normalize("اوجمنتين"), drug.SearchText);
        Assert.Contains("augmentin", drug.SearchText);
        Assert.Contains("1", drug.SearchText);
        Assert.Contains("amoxicillin", drug.SearchText);

        var product = new Product
        {
            Code = "p-1",
            NameAr = "إسبرين أطفال",
            NameEn = "Aspirin Protect",
            GenericName = "Acetylsalicylic Acid",
        };
        product.RebuildSearchText();

        Assert.Contains(ArabicText.Normalize("اسبرين"), product.SearchText);
        Assert.Contains("aspirin", product.SearchText);
        Assert.Contains("acetylsalicylic", product.SearchText);
    }
}
