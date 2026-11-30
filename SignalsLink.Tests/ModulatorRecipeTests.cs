using SignalsLink.src.signals.transceiver;
using Xunit;

namespace SignalsLink.Tests;

/// <summary>Twenty pieces in the crucible: 3 silver, 2 nickel, 15 pigment or borax. The pigments are the channel.</summary>
public class ModulatorRecipeTests
{
    private static (string, int)[] Load(int r, int g, int b, int borax, int silver = 3, int nickel = 2) => new[]
    {
        ("game:nugget-nativesilver", silver), ("game:nugget-pentlandite", nickel),
        ("game:crushed-cinnabar", r), ("game:crushed-olivine", g), ("game:crushed-lapislazuli", b), ("game:powder-borax", borax),
    };

    [Fact]
    public void Pure_blue_is_five_lapis_and_ten_borax()
    {
        Assert.True(ModulatorRecipe.TryMatch(Load(0, 0, 5, 10), out var channel));
        Assert.Equal(new Channel(0, 0, 5), channel);
    }

    [Fact]
    public void Full_pigments_need_no_borax()
    {
        Assert.True(ModulatorRecipe.TryMatch(Load(6, 6, 3, 0), out var channel));
        Assert.Equal(new Channel(6, 6, 3), channel);
    }

    [Fact]
    public void Split_stacks_are_added_up()
    {
        var stacks = new[] { ("nugget-nativesilver", 1), ("nugget-nativesilver", 2), ("nugget-pentlandite", 2), ("crushed-cinnabar", 3), ("crushed-cinnabar", 3), ("powder-borax", 9) };
        Assert.True(ModulatorRecipe.TryMatch(stacks, out var channel));
        Assert.Equal(new Channel(6, 0, 0), channel);
    }

    [Theory]
    [InlineData(0, 0, 0, 15)]     // black
    [InlineData(0, 0, 5, 9)]      // short of twenty
    [InlineData(0, 0, 5, 11)]     // over twenty
    [InlineData(7, 0, 0, 8)]      // more than six of one pigment
    public void Wrong_counts_do_not_melt(int r, int g, int b, int borax)
    {
        Assert.False(ModulatorRecipe.TryMatch(Load(r, g, b, borax), out _));
    }

    [Fact]
    public void Wrong_metals_or_a_stranger_do_not_melt()
    {
        Assert.False(ModulatorRecipe.TryMatch(Load(0, 0, 5, 10, silver: 2, nickel: 3), out _));
        Assert.False(ModulatorRecipe.TryMatch(Load(0, 0, 5, 10, silver: 4), out _));
        var withCopper = Load(0, 0, 5, 10).Append(("game:nugget-nativecopper", 1)).ToArray();
        Assert.False(ModulatorRecipe.TryMatch(withCopper, out _));
        Assert.False(ModulatorRecipe.TryMatch(new (string, int)[0], out _));
    }
}
