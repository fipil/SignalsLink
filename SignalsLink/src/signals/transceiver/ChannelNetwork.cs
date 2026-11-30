using System.Collections.Generic;
using System.Linq;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// What is on air per channel: every loaded, charged transceiver with the value it transmits (0 included, so
/// that it is listed and receives). The channel's value is the highest transmitted one. Keyed by whatever
/// identifies a transceiver (its position in the game, anything in a test).
/// </summary>
public sealed class ChannelNetwork<TKey> where TKey : notnull
{
    private readonly Dictionary<Channel, Dictionary<TKey, int>> onAir = new();
    private readonly Dictionary<TKey, Channel> channelOf = new();

    public int Max(Channel channel) =>
        onAir.TryGetValue(channel, out var members) && members.Count > 0 ? members.Values.Max() : 0;

    public IEnumerable<TKey> Members(Channel channel) =>
        onAir.TryGetValue(channel, out var members) ? members.Keys : Enumerable.Empty<TKey>();

    public bool Contains(TKey key) => channelOf.ContainsKey(key);

    /// <summary>Puts <paramref name="value"/> on air for <paramref name="key"/>; returns true when the channel's value changed.</summary>
    public bool Set(Channel channel, TKey key, int value)
    {
        if (channelOf.TryGetValue(key, out var old) && old != channel) Remove(key);
        int before = Max(channel);
        if (!onAir.TryGetValue(channel, out var members)) onAir[channel] = members = new Dictionary<TKey, int>();
        members[key] = value;
        channelOf[key] = channel;
        return Max(channel) != before;
    }

    /// <summary>Takes <paramref name="key"/> off air; returns its channel and whether that channel's value changed.</summary>
    public (Channel channel, bool changed) Remove(TKey key)
    {
        if (!channelOf.TryGetValue(key, out var channel)) return (default, false);
        int before = Max(channel);
        channelOf.Remove(key);
        if (onAir.TryGetValue(channel, out var members))
        {
            members.Remove(key);
            if (members.Count == 0) onAir.Remove(channel);
        }
        return (channel, Max(channel) != before);
    }
}
