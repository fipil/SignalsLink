using SignalsLink.src.signals.transceiver;
using Xunit;

namespace SignalsLink.Tests;

/// <summary>A channel carries the highest value any transceiver on it transmits.</summary>
public class ChannelNetworkTests
{
    private static readonly Channel Red = new(6, 0, 0), Blue = new(0, 0, 6);

    [Fact]
    public void The_highest_value_wins_and_a_leaver_is_forgotten()
    {
        var net = new ChannelNetwork<int>();
        Assert.True(net.Set(Red, 1, 3));
        Assert.True(net.Set(Red, 2, 9));
        Assert.False(net.Set(Red, 3, 5));
        Assert.Equal(9, net.Max(Red));
        Assert.Equal(3, net.Members(Red).Count());

        var (channel, changed) = net.Remove(2);
        Assert.Equal(Red, channel);
        Assert.True(changed);
        Assert.Equal(5, net.Max(Red));
        Assert.False(net.Remove(2).changed);   // already gone
    }

    [Fact]
    public void Channels_do_not_hear_each_other()
    {
        var net = new ChannelNetwork<int>();
        net.Set(Red, 1, 15);
        net.Set(Blue, 2, 0);
        Assert.Equal(0, net.Max(Blue));
        Assert.Equal(0, net.Max(new Channel(1, 1, 1)));
        Assert.Single(net.Members(Blue));
    }

    [Fact]
    public void A_transceiver_that_switches_channel_leaves_the_old_one()
    {
        var net = new ChannelNetwork<int>();
        net.Set(Red, 1, 7);
        net.Set(Blue, 1, 2);
        Assert.Equal(0, net.Max(Red));
        Assert.Empty(net.Members(Red));
        Assert.Equal(2, net.Max(Blue));
    }

    [Fact]
    public void Lowering_the_top_value_changes_the_channel()
    {
        var net = new ChannelNetwork<int>();
        net.Set(Red, 1, 9);
        net.Set(Red, 2, 4);
        Assert.True(net.Set(Red, 1, 1));
        Assert.Equal(4, net.Max(Red));
        Assert.False(net.Set(Red, 1, 0));
        Assert.True(net.Contains(1));
    }
}
