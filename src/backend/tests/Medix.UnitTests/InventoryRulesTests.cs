using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Domain;

namespace Medix.UnitTests;

public class InventoryRulesTests
{
    [Fact]
    public void Classify_expiry_distinguishes_expired_near_ok_and_none()
    {
        var today = new DateOnly(2026, 12, 20);

        Assert.Equal((ExpiryStatus.None, (int?)null), InventoryRules.ClassifyExpiry(null, today, 60));
        Assert.Equal((ExpiryStatus.Expired, -1), InventoryRules.ClassifyExpiry(today.AddDays(-1), today, 60));
        Assert.Equal((ExpiryStatus.NearExpiry, 0), InventoryRules.ClassifyExpiry(today, today, 60));
        Assert.Equal((ExpiryStatus.NearExpiry, 60), InventoryRules.ClassifyExpiry(today.AddDays(60), today, 60));
        Assert.Equal((ExpiryStatus.Ok, 61), InventoryRules.ClassifyExpiry(today.AddDays(61), today, 60));
    }

    [Fact]
    public void Branch_settings_parse_defaults_and_custom_json()
    {
        var def = BranchSettings.Parse(null);
        Assert.Equal(60, def.NearExpiryDays);
        Assert.False(def.AllowNegativeStock);

        var invalid = BranchSettings.Parse("{not-json");
        Assert.Equal(60, invalid.NearExpiryDays);

        var custom = BranchSettings.Parse("""{"nearExpiryDays":90,"priceRounding":0.5,"allowNegativeStock":true}""");
        Assert.Equal(90, custom.NearExpiryDays);
        Assert.Equal(0.5m, custom.PriceRounding);
        Assert.True(custom.AllowNegativeStock);
    }
}
