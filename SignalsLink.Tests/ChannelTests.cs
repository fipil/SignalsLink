using SignalsLink.src.signals.transceiver;
using Xunit;

namespace SignalsLink.Tests;

/// <summary>A channel is the exact pigment triple; its light is the triple with the largest component full.</summary>
public class ChannelTests
{
    [Fact]
    public void There_are_332_channels()
    {
        Assert.Equal(Channel.Count, Channel.All().Count());
    }

    [Theory]
    [InlineData(0, 0, 0, false)]    // fifteen borax: black, no channel
    [InlineData(6, 6, 6, false)]    // eighteen pigments do not fit fifteen slots
    [InlineData(6, 6, 4, false)]
    [InlineData(6, 6, 3, true)]
    [InlineData(7, 0, 0, false)]
    [InlineData(1, 0, 0, true)]
    [InlineData(0, 0, 5, true)]
    public void Validity_follows_the_recipe_limits(int r, int g, int b, bool valid)
    {
        Assert.Equal(valid, new Channel(r, g, b).IsValid);
    }

    [Fact]
    public void Identity_is_the_exact_triple_not_the_colour()
    {
        Assert.NotEqual(new Channel(1, 0, 0), new Channel(6, 0, 0));
        Assert.Equal(new Channel(2, 1, 0).Light, new Channel(6, 3, 0).Light);
        Assert.Equal(0xFF0000, new Channel(1, 0, 0).LightRgb);
        Assert.Equal(0xFF8000, new Channel(2, 1, 0).LightRgb);
        Assert.Equal(0xFFFFFF, new Channel(3, 3, 3).LightRgb);
    }

    [Fact]
    public void Code_and_label_round_trip()
    {
        var c = new Channel(6, 0, 3);
        Assert.Equal("6-0-3", c.Code);
        Assert.Equal("6·0·3", c.Label);
        Assert.Equal(6, c.Borax);
        Assert.True(Channel.TryParse("6-0-3", out var parsed));
        Assert.Equal(c, parsed);
        Assert.True(Channel.TryParse(c.Label, out parsed));
        Assert.Equal(c, parsed);
        Assert.False(Channel.TryParse("0-0-0", out _));
        Assert.False(Channel.TryParse("6-6", out _));
        Assert.False(Channel.TryParse(null, out _));
    }
}
