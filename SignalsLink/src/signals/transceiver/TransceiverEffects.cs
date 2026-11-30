using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// Client: while the block transmits, temporal motes come loose from the antenna tips, float straight up through
/// anything and fade out two metres above the block's bottom, a metre over the top of the transceiver. Same hue as
/// the crafting machine's leak.
/// </summary>
public sealed class TransceiverEffects
{
    public const float RiseSpeed = 0.125f;    // blocks per second
    /// <summary>Where the motes die: this far above the block's bottom, whatever tier they left.</summary>
    public const float DieHeight = 2f;
    private static readonly int Mote = ColorUtil.ToRgba(70, 90, 230, 210);   // faint: alpha 70 of the machine's 150

    /// <summary>Antenna tips in the unrotated shape, block units: three tiers of four, 3 voxels long, mast at 7..9 voxels.</summary>
    public static readonly Vec3f[] Tips = BuildTips();

    private static Vec3f[] BuildTips()
    {
        var tips = new Vec3f[12];
        float[] tiers = { 7.5f / 16, 10f / 16, 12.5f / 16 };
        int i = 0;
        foreach (float y in tiers)
        {
            tips[i++] = new Vec3f(12f / 16, y, 8f / 16);
            tips[i++] = new Vec3f(4f / 16, y, 8f / 16);
            tips[i++] = new Vec3f(8f / 16, y, 4f / 16);
            tips[i++] = new Vec3f(8f / 16, y, 12f / 16);
        }
        return tips;
    }

    private readonly BETransceiver be;
    private readonly ICoreClientAPI capi;
    private readonly Random random = new();
    private readonly Matrixf rotation = new();

    public TransceiverEffects(BETransceiver be, ICoreClientAPI capi)
    {
        this.be = be;
        this.capi = capi;
    }

    public void Tick(float dt)
    {
        if (capi == null || !be.Transmitting) return;
        if (random.NextDouble() > 0.6) return;   // about six motes a second over twelve tips

        var shape = be.Block?.Shape;
        float rx = shape?.rotateX ?? 0, ry = shape?.rotateY ?? 0, rz = shape?.rotateZ ?? 0;
        rotation.Identity().Translate(.5f, .5f, .5f).RotateXDeg(rx).RotateYDeg(ry).RotateZDeg(rz).Translate(-.5f, -.5f, -.5f);
        var tip = Tips[random.Next(Tips.Length)];
        var local = rotation.TransformVector(new Vec4f(tip.X, tip.Y, tip.Z, 1f));
        var at = new Vec3d(be.Pos.X + local.X, be.Pos.Y + local.Y, be.Pos.Z + local.Z);
        float rise = Math.Max(0.5f, (float)(be.Pos.Y + DieHeight - at.Y));
        // The particle pool stretches every lifetime by 5 / sqrt(gamespeed) (ParticlePoolQuads.SpawnParticles,
        // gamespeed = SpeedOfTime / 60) while the velocity stays; divide it out so the motes die where they should.
        float stretch = 5f / (float)Math.Sqrt(Math.Max(0.01, capi.World.Calendar.SpeedOfTime / 60.0));
        float life = rise / RiseSpeed / stretch;

        // one size per mote, because the size curve below is additive, not a factor
        float size = 0.08f + 0.06f * (float)random.NextDouble();
        var p = new SimpleParticleProperties(1, 1, Mote, at, at.AddCopy(.02, .02, .02),
            new Vec3f(-.02f, RiseSpeed, -.02f), new Vec3f(.02f, RiseSpeed, .02f),
            life, 0, size, size, EnumParticleModel.Quad)
        {
            WithTerrainCollision = false, SelfPropelled = true, GravityEffect = 0, VertexFlags = 120
        };
        p.OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.CLAMPEDPOSITIVESINUS, (float)Math.PI);
        // LINEAR adds factor * progress to the value: -2/3 of the size leaves a third at the end
        p.SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -size * 2f / 3f);
        capi.World.SpawnParticles(p);
    }
}
