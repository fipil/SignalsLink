using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// The loaded transceivers of this side. On the server it is also the air: every charged transceiver puts its
/// input on its channel and every transceiver of that channel is handed the channel's highest value. A
/// transceiver in an unloaded chunk is not on air (chunk anchors keep one there). On both sides a transmitting
/// transceiver pulls the temporal stability down in its block and the 26 around it, like a crafting machine at work.
/// </summary>
public class Transceivers : ModSystem
{
    private ICoreAPI api;
    private readonly HashSet<BETransceiver> loaded = new();
    private readonly Dictionary<BlockPos, BETransceiver> byPos = new();
    private readonly ChannelNetwork<BlockPos> network = new();

    /// <summary>The stability is pulled to this (1 = untouched): a plain unstable area, the gear barely moves.</summary>
    public const float Pull = 1f;

    public override void Start(ICoreAPI api)
    {
        this.api = api;
    }

    // Hooked once every mod has started: SignalsLink starts before the survival mod that owns the stability system.
    public override void AssetsFinalize(ICoreAPI api)
    {
        var stability = api.ModLoader.GetModSystem<Vintagestory.GameContent.SystemTemporalStability>();
        if (stability == null) { api.Logger.Warning("[signalslink] no temporal stability system: transceivers will not disturb stability"); return; }
        stability.OnGetTemporalStability -= LowerNearTransmitters;
        stability.OnGetTemporalStability += LowerNearTransmitters;
        api.Logger.Notification("[signalslink] transceivers hooked into temporal stability ({0})", api.Side);
    }

    public void Add(BETransceiver be)
    {
        lock (loaded)
        {
            loaded.Add(be);
            byPos[be.Pos] = be;
        }
    }

    public void Remove(BETransceiver be)
    {
        lock (loaded)
        {
            loaded.Remove(be);
            if (byPos.TryGetValue(be.Pos, out var there) && ReferenceEquals(there, be)) byPos.Remove(be.Pos);
        }
        if (api.Side == EnumAppSide.Server) Silence(be);
    }

    /// <summary>Server: <paramref name="be"/> is charged and transmits <paramref name="value"/> on its channel.</summary>
    public void Publish(BETransceiver be, Channel channel, int value)
    {
        bool changed = network.Set(channel, be.Pos, value);
        if (changed) Broadcast(channel);
        else be.Receive(network.Max(channel));
    }

    /// <summary>Server: <paramref name="be"/> left the air (uncharged, unloaded, broken).</summary>
    public void Silence(BETransceiver be)
    {
        var (channel, changed) = network.Remove(be.Pos);
        be.Receive(0);
        if (changed) Broadcast(channel);
    }

    private void Broadcast(Channel channel)
    {
        int max = network.Max(channel);
        foreach (var pos in network.Members(channel))
            if (byPos.TryGetValue(pos, out var be)) be.Receive(max);
    }

    private float LowerNearTransmitters(float stability, double x, double y, double z)
    {
        if (loaded.Count == 0) return stability;
        int bx = (int)Math.Floor(x), by = (int)Math.Floor(y), bz = (int)Math.Floor(z);
        bool near = false;
        lock (loaded)
        {
            foreach (var be in loaded)
            {
                if (!be.Transmitting) continue;
                var p = be.Pos;
                if (Math.Abs(p.X - bx) <= 1 && Math.Abs(p.Y - by) <= 1 && Math.Abs(p.Z - bz) <= 1) { near = true; break; }
            }
        }
        return near ? Math.Min(stability, 1 - Pull) : stability;
    }
}
