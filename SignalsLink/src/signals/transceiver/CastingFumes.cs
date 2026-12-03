using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// Both sides: the ring molds loaded here. A mold with hot alloy in it gives off temporal fumes into its own block
/// and the eight around it, nowhere further, as strong as a rift while the pour is fresh and fading with the
/// metal's temperature until it is gone below 100 degrees. The server drains a player's stability by it, the
/// client turns the gear; the motes are drawn by <see cref="RingMoldEffects"/>.
/// </summary>
public class CastingFumes : ModSystem
{
    /// <summary>At full fume the stability is pulled to the floor a rift reaches.</summary>
    public const float Floor = -20f;
    public const float MaxPull = 21f;

    private readonly HashSet<BERingMold> molds = new();

    public override void AssetsFinalize(ICoreAPI api)
    {
        var stability = api.ModLoader.GetModSystem<Vintagestory.GameContent.SystemTemporalStability>();
        if (stability == null) { api.Logger.Warning("[signalslink] no temporal stability system: casting fumes will not disturb stability"); return; }
        stability.OnGetTemporalStability -= LowerNearCasting;
        stability.OnGetTemporalStability += LowerNearCasting;
        api.Logger.Notification("[signalslink] casting fumes hooked into temporal stability ({0})", api.Side);
        // Once every mod has hooked in (the world is loaded), fold all handlers into one chain: see ChainHandlers.
        if (api is ICoreServerAPI sapi) sapi.Event.SaveGameLoaded += () => ChainHandlers(api);
        if (api is ICoreClientAPI capi) capi.Event.LevelFinalize += () => ChainHandlers(api);
    }

    /// <summary>
    /// The game's OnGetTemporalStability is an event with a return value: every handler gets the SAME input and only
    /// the LAST subscriber's result is used, so whichever mod hooked in last (Signals Machines loads after Signals
    /// Link) silently throws away everybody else's pull. This takes every handler off the event and puts one back
    /// that runs them in turn, each on the previous one's result, so the pulls of all mods compose.
    /// </summary>
    public static void ChainHandlers(ICoreAPI api)
    {
        var stability = api.ModLoader.GetModSystem<Vintagestory.GameContent.SystemTemporalStability>();
        if (stability == null) return;
        var field = typeof(Vintagestory.GameContent.SystemTemporalStability).GetField("OnGetTemporalStability",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (field?.GetValue(stability) is not Vintagestory.GameContent.GetTemporalStabilityDelegate current)
        {
            api.Logger.Warning("[signalslink] could not read the temporal stability handlers; only the last mod's instability will count");
            return;
        }
        var handlers = current.GetInvocationList().Cast<Vintagestory.GameContent.GetTemporalStabilityDelegate>().ToArray();
        if (handlers.Length <= 1) return;
        foreach (var h in handlers) stability.OnGetTemporalStability -= h;
        stability.OnGetTemporalStability += (s, x, y, z) =>
        {
            foreach (var h in handlers) s = h(s, x, y, z);
            return s;
        };
        api.Logger.Notification("[signalslink] {0} temporal stability handlers chained ({1})", handlers.Length, api.Side);
    }

    public void Add(BERingMold mold) { lock (molds) molds.Add(mold); }
    public void Remove(BERingMold mold) { lock (molds) molds.Remove(mold); }

    private float LowerNearCasting(float stability, double x, double y, double z)
    {
        if (molds.Count == 0) return stability;
        int bx = (int)Math.Floor(x), by = (int)Math.Floor(y), bz = (int)Math.Floor(z);
        float pull = 0;
        lock (molds)
        {
            foreach (var mold in molds)
            {
                float f = mold.FumeIntensity;
                if (f <= 0) continue;
                var p = mold.Pos;
                // the game asks at the feet: beside the mold, a step below it or on the block it sits in
                if (Math.Abs(p.X - bx) <= 1 && Math.Abs(p.Z - bz) <= 1 && Math.Abs(p.Y - by) <= 1) pull = Math.Max(pull, MaxPull * f);
            }
        }
        return pull == 0 ? stability : Math.Max(Floor, Math.Min(stability, 1 - pull));
    }
}
