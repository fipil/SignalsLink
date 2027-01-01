using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Xunit;

namespace SignalsLink.Tests;

public class EntityClassifierTests
{
    [Theory]
    [InlineData("game:tameddeer-elk-male-adult", true)]
    [InlineData("game:tameddeer-albinoelk-female-adult", true)]
    [InlineData("othermod:tameddeer-elk-male-adult", false)]
    [InlineData("game:semitameddeer-elk-male-adult", false)]
    [InlineData("game:tameddeerish-elk-male-adult", false)]
    public void TamedElkPrefixIsScopedToVanilla(string code, bool expected)
    {
        var entity = new EntityAgent { Code = new AssetLocation(code) };
        Assert.Equal(expected, EntityClassifier.IsAnimal(entity));
        Assert.False(EntityClassifier.IsWildAnimal(entity));
    }

    [Fact]
    public void PlayerKeepsPlayerCategory()
    {
        var player = new EntityPlayer { Code = new AssetLocation("game:player") };
        Assert.True(EntityClassifier.IsPlayer(player));
        Assert.False(EntityClassifier.IsAnimal(player));
    }
}
