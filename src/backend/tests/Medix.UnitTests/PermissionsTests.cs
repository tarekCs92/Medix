using Medix.SharedKernel;

namespace Medix.UnitTests;

public class PermissionsTests
{
    [Fact]
    public void All_definitions_have_unique_non_empty_codes_and_labels()
    {
        Assert.NotEmpty(Permissions.Definitions);
        Assert.Equal(Permissions.Definitions.Count, Permissions.AllCodes.Count);

        foreach (var def in Permissions.Definitions)
        {
            Assert.False(string.IsNullOrWhiteSpace(def.Code));
            Assert.False(string.IsNullOrWhiteSpace(def.NameAr));
            Assert.False(string.IsNullOrWhiteSpace(def.GroupAr));
            Assert.True(Permissions.IsValid(def.Code));
        }

        Assert.False(Permissions.IsValid("unknown.perm"));
        Assert.False(Permissions.IsValid(""));
    }
}
