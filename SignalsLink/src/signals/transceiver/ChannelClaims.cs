using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// Who owns which channel. A channel is claimed by the first player who pours a modulator alloy of that colour
/// into a ring mold; from then on only that player casts it. Each player may hold a limited number of channels
/// (server config). Claims never expire by themselves; an admin releases or assigns them by command.
/// </summary>
public sealed class ChannelClaims
{
    public sealed record Claim(string PlayerUid, string PlayerName, double ClaimedAtHours);

    public enum Verdict
    {
        /// <summary>The channel was free and is now this player's.</summary>
        Granted,
        /// <summary>The player already owns it.</summary>
        Owned,
        /// <summary>Another player owns it.</summary>
        Taken,
        /// <summary>Free, but the player holds as many channels as the server allows.</summary>
        OverLimit,
    }

    private const int Format = 1;
    private readonly Dictionary<Channel, Claim> claims = new();

    public int Count => claims.Count;
    public IEnumerable<KeyValuePair<Channel, Claim>> All => claims.OrderBy(c => c.Key.R).ThenBy(c => c.Key.G).ThenBy(c => c.Key.B);
    public Claim Of(Channel channel) => claims.TryGetValue(channel, out var c) ? c : null;
    public int CountOf(string playerUid) => claims.Values.Count(c => c.PlayerUid == playerUid);
    public IEnumerable<KeyValuePair<Channel, Claim>> OfPlayer(string playerUid) => All.Where(c => c.Value.PlayerUid == playerUid);

    public Verdict TryClaim(Channel channel, string playerUid, string playerName, int limit, double nowHours)
    {
        var verdict = Preview(channel, playerUid, limit);
        if (verdict == Verdict.Granted) claims[channel] = new Claim(playerUid, playerName, nowHours);
        return verdict;
    }

    /// <summary>What a claim would come to, without making it: how the bed knows when to turn grey.</summary>
    public Verdict Preview(Channel channel, string playerUid, int limit)
    {
        if (claims.TryGetValue(channel, out var existing))
            return existing.PlayerUid == playerUid ? Verdict.Owned : Verdict.Taken;
        return CountOf(playerUid) >= limit ? Verdict.OverLimit : Verdict.Granted;
    }

    /// <summary>Admin: the channel is this player's regardless of the limit.</summary>
    public void Assign(Channel channel, string playerUid, string playerName, double nowHours)
    {
        claims[channel] = new Claim(playerUid, playerName, nowHours);
    }

    public bool Release(Channel channel) => claims.Remove(channel);

    public byte[] ToBytes()
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(Format);
        writer.Write(claims.Count);
        foreach (var (channel, claim) in claims)
        {
            writer.Write((byte)channel.R); writer.Write((byte)channel.G); writer.Write((byte)channel.B);
            writer.Write(claim.PlayerUid ?? "");
            writer.Write(claim.PlayerName ?? "");
            writer.Write(claim.ClaimedAtHours);
        }
        writer.Flush();
        return buffer.ToArray();
    }

    /// <summary>Null for data this build cannot read, so that it is not saved over.</summary>
    public static ChannelClaims FromBytes(byte[] data)
    {
        var result = new ChannelClaims();
        if (data == null || data.Length == 0) return result;
        using var reader = new BinaryReader(new MemoryStream(data));
        int format = reader.ReadInt32();
        if (format != Format) return null;
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            var channel = new Channel(reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
            string uid = reader.ReadString();
            string name = reader.ReadString();
            double at = reader.ReadDouble();
            result.claims[channel] = new Claim(uid, name, at);
        }
        return result;
    }
}
