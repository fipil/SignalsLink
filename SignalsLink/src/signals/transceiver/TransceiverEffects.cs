using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// Client: while the block transmits, temporal motes come loose from the antenna tips, float straight up through
/// anything and fade out two metres above the block's bottom, a metre over the top of the transceiver.
/// </summary>
public sealed class TransceiverEffects
{
    public const float RiseSpeed = 0.125f;    // blocks per second
    /// <summary>Where the motes die: this far above the block's bottom, whatever tier they left.</summary>
    public const float DieHeight = 2f;
    private static readonly int Mote = Motes.Colour(70);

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
        float life = rise / RiseSpeed / Motes.LifeStretch(capi);
        float size = 0.08f + 0.06f * (float)random.NextDouble();

        var p = new SimpleParticleProperties(1, 1, Mote, at, at.AddCopy(.02, .02, .02),
            new Vec3f(-.02f, RiseSpeed, -.02f), new Vec3f(.02f, RiseSpeed, .02f),
            life, 0, size, size, EnumParticleModel.Quad)
        {
            WithTerrainCollision = false, SelfPropelled = true, GravityEffect = 0, VertexFlags = 120
        };
        Motes.FadeAndShrink(p, size);
        capi.World.SpawnParticles(p);
    }
}
