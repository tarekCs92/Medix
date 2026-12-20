using Medix.SharedKernel;

namespace Medix.UnitTests;

public class CatalogUnitTemplateTests
{
    [Fact]
    public void Build_from_shorthand_handles_box_strip_and_tablet()
    {
        var full = UnitTemplateHelper.BuildFromShorthand("علبة", 3, 10);
        Assert.Equal(3, full.Count);
        Assert.Equal(30, full[0].Factor);
        Assert.Equal(10, full[1].Factor);
        Assert.Equal(1, full[2].Factor);
        Assert.Null(UnitTemplateHelper.Validate(full));

        var single = UnitTemplateHelper.BuildFromShorthand(null, null, null);
        Assert.Single(single);
        Assert.Equal(1, single[0].Factor);
        Assert.Null(UnitTemplateHelper.Validate(single));
    }

    [Fact]
    public void Validate_rejects_missing_or_duplicate_base_unit()
    {
        Assert.NotNull(UnitTemplateHelper.Validate([]));
        Assert.NotNull(UnitTemplateHelper.Validate([new("علبة", 10)]));
        Assert.NotNull(UnitTemplateHelper.Validate([new("علبة", 1), new("شريط", 1)]));
        Assert.NotNull(UnitTemplateHelper.Validate([new("", 1)]));
    }

    [Fact]
    public void Serialize_and_deserialize_round_trip()
    {
        var units = UnitTemplateHelper.BuildFromShorthand("علبة", 2, 12);
        string json = UnitTemplateHelper.Serialize(units);
        var restored = UnitTemplateHelper.Deserialize(json);
        Assert.Equal(units, restored);
    }
}
