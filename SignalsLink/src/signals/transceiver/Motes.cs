using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.transceiver;

/// <summary>What the transceiver's and the mold's temporal motes share.</summary>
public static class Motes
{
    /// <summary>The temporal hue, as the crafting machine's leak: ToRgba(alpha, r, g, b).</summary>
    public static int Colour(int alpha) => ColorUtil.ToRgba(alpha, 90, 230, 210);

    /// <summary>
    /// The particle pool stretches every lifetime by 5 / sqrt(gamespeed) (ParticlePoolQuads.SpawnParticles,
    /// gamespeed = SpeedOfTime / 60) while the velocity stays. Divide a wanted lifetime by this so a mote dies
    /// where it should.
    /// </summary>
    public static float LifeStretch(ICoreClientAPI capi) =>
        5f / (float)Math.Sqrt(Math.Max(0.01, capi.World.Calendar.SpeedOfTime / 60.0));

    /// <summary>Fades in and out (the game's one such curve) and shrinks to a third: the size curve is additive.</summary>
    public static void FadeAndShrink(SimpleParticleProperties p, float size)
    {
        p.OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.CLAMPEDPOSITIVESINUS, (float)Math.PI);
        p.SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -size * 2f / 3f);
    }
}
