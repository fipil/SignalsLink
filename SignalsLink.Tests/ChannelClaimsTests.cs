using SignalsLink.src.signals.transceiver;
using Xunit;

namespace SignalsLink.Tests;

/// <summary>The first pourer owns a channel; others are refused; the limit per player comes from the server.</summary>
public class ChannelClaimsTests
{
    private static readonly Channel Red = new(6, 0, 0), Blue = new(0, 0, 6), Teal = new(0, 4, 4);

    [Fact]
    public void First_pourer_gets_the_channel_and_keeps_it()
    {
        var claims = new ChannelClaims();
        Assert.Equal(ChannelClaims.Verdict.Granted, claims.TryClaim(Red, "a", "Alice", 1, 10));
        Assert.Equal(ChannelClaims.Verdict.Owned, claims.TryClaim(Red, "a", "Alice", 1, 11));
        Assert.Equal(ChannelClaims.Verdict.Taken, claims.TryClaim(Red, "b", "Bob", 1, 12));
        Assert.Equal("Alice", claims.Of(Red).PlayerName);
        Assert.Equal(10, claims.Of(Red).ClaimedAtHours);
    }

    [Fact]
    public void The_limit_counts_channels_per_player()
    {
        var claims = new ChannelClaims();
        Assert.Equal(ChannelClaims.Verdict.Granted, claims.TryClaim(Red, "a", "Alice", 1, 0));
        Assert.Equal(ChannelClaims.Verdict.OverLimit, claims.TryClaim(Blue, "a", "Alice", 1, 0));
        Assert.Equal(ChannelClaims.Verdict.Granted, claims.TryClaim(Blue, "a", "Alice", 2, 0));
        Assert.Equal(2, claims.CountOf("a"));
        Assert.Equal(0, claims.CountOf("b"));
    }

    [Fact]
    public void Release_frees_and_assign_ignores_the_limit()
    {
        var claims = new ChannelClaims();
        claims.TryClaim(Red, "a", "Alice", 1, 0);
        Assert.True(claims.Release(Red));
        Assert.False(claims.Release(Red));
        Assert.Equal(ChannelClaims.Verdict.Granted, claims.TryClaim(Red, "b", "Bob", 1, 0));
        claims.Assign(Teal, "b", "Bob", 5);
        Assert.Equal(2, claims.CountOf("b"));
        Assert.Equal(ChannelClaims.Verdict.Owned, claims.TryClaim(Teal, "b", "Bob", 1, 0));
    }

    [Fact]
    public void Claims_survive_a_round_trip()
    {
        var claims = new ChannelClaims();
        claims.TryClaim(Red, "a", "Alice", 2, 1.5);
        claims.TryClaim(Teal, "a", "Alice", 2, 2.5);
        claims.TryClaim(Blue, "b", "Bob", 2, 3.5);
        var back = ChannelClaims.FromBytes(claims.ToBytes());
        Assert.Equal(3, back.Count);
        Assert.Equal("Bob", back.Of(Blue).PlayerName);
        Assert.Equal("b", back.Of(Blue).PlayerUid);
        Assert.Equal(2.5, back.Of(Teal).ClaimedAtHours);
        Assert.Empty(ChannelClaims.FromBytes(null).All);
        Assert.Null(ChannelClaims.FromBytes(new byte[] { 99, 0, 0, 0 }));
    }
    [Fact]
    public void Preview_tells_the_verdict_without_claiming()
    {
        var claims = new ChannelClaims();
        Assert.Equal(ChannelClaims.Verdict.Granted, claims.Preview(Red, "a", 1));
        Assert.Equal(0, claims.Count);
        claims.TryClaim(Red, "a", "Alice", 1, 0);
        Assert.Equal(ChannelClaims.Verdict.Owned, claims.Preview(Red, "a", 1));
        Assert.Equal(ChannelClaims.Verdict.Taken, claims.Preview(Red, "b", 1));
        Assert.Equal(ChannelClaims.Verdict.OverLimit, claims.Preview(Blue, "a", 1));
        Assert.Equal(ChannelClaims.Verdict.Granted, claims.Preview(Blue, "a", 2));
    }
}
