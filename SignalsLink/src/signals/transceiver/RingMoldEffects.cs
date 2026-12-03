using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// Client effects of a ring mold: powder falling from the thrower's hand into the mold on every throw, and while a
/// cast cools, temporal motes creeping low out of the mold's block into the eight around it and dying at their
/// outer edge, fewer and fainter as the metal cools.
/// </summary>
public sealed class RingMoldEffects
{
    public const float FumeSpeedMin = 0.06f, FumeSpeedMax = 0.12f;
    /// <summary>Half the width of the fumed area: the mold's block plus one on each side.</summary>
    public const float FumeReach = 1.5f;
    /// <summary>Nominal flight time of a thrown grain, settled in game 2026-12-03.</summary>
    public const float ThrowSeconds = 0.12f;

    private readonly BERingMold be;
    private readonly ICoreClientAPI capi;
    private readonly Random random = new();
    private int seenPulse = -1;

    public RingMoldEffects(BERingMold be, ICoreClientAPI capi)
    {
        this.be = be;
        this.capi = capi;
    }

    public void Tick(float dt)
    {
        if (capi == null) return;
        Throws();
        Fumes();
    }

    // ---------------------------------------------------------------- powder from the hand

    /// <summary>The local player's own throw: spawned at the click, before the server has even heard of it.</summary>
    public void ThrowNow(IPlayer thrower, Pigment pigment, int pieces)
    {
        seenPulse = -2;   // the sync of this throw must not spawn it a second time
        Emit(thrower?.Entity, pigment, pieces);
    }

    private void Throws()
    {
        int pulse = be.ThrowPulse;
        if (seenPulse == -1) { seenPulse = pulse; return; }   // the first value from the server is not a throw
        if (seenPulse == -2) { seenPulse = pulse; return; }   // our own throw, already in the air
        if (pulse == seenPulse) return;
        seenPulse = pulse;
        if (be.ThrowerUid == capi.World.Player?.PlayerUID) return;
        Emit(capi.World.PlayerByUid(be.ThrowerUid)?.Entity, be.LastThrown, be.LastThrownPieces);
    }

    // A handful at once, every grain on its own line to its own spot in the mold at its own speed on a real arc, so
    // the cloud spreads in the air and lands scattered.
    private void Emit(EntityAgent thrower, Pigment pigment, int pieces)
    {
        Vec3d throwFrom = be.Pos.ToVec3d().Add(0.5, 1.2, 0.5);
        if (thrower != null)
        {
            // where the right hand is, near enough: the same guess the crucible makes for its pouring smoke
            throwFrom = thrower.Pos.XYZ.Ahead(0.1f, thrower.Pos.Pitch, thrower.Pos.Yaw).Ahead(0.6f, thrower.Pos.Pitch, thrower.Pos.Yaw - GameMath.PIHALF);
            throwFrom.Y += thrower.LocalEyePos.Y - 0.4;
        }
        int count = Math.Clamp(pieces * 4, 12, 60);
        int colour = Pigments.PowderColour[(int)pigment];
        // The pool stretches the lifetime (Motes.LifeStretch) but not the velocity: keep the nominal flight time and
        // fly at a stretched-down speed and gravity, so the arc is a real throw under 9.81 in nominal seconds.
        float stretch = Motes.LifeStretch(capi);
        const float g = 9.81f;
        float gp = g / (stretch * stretch);                                                    // per particle second squared
        float gravityEffect = gp / (GlobalConstants.GravityStrengthParticle * 40f);          // what the pool multiplies into it
        for (int i = 0; i < count; i++)
        {
            var from = throwFrom.AddCopy((random.NextDouble() - .5) * .16, (random.NextDouble() - .5) * .12, (random.NextDouble() - .5) * .16);
            var target = be.Pos.ToVec3d().Add(0.2 + random.NextDouble() * 0.6, 0.12 + random.NextDouble() * 0.1, 0.2 + random.NextDouble() * 0.6);
            float t = ThrowSeconds * (0.8f + 0.5f * (float)random.NextDouble());
            float T = t * stretch;                                                              // flight in particle seconds
            var v = new Vec3f((float)((target.X - from.X) / T), (float)((target.Y - from.Y) / T + 0.5f * gp * T), (float)((target.Z - from.Z) / T));
            float size = 0.06f + 0.08f * (float)random.NextDouble();
            var p = new SimpleParticleProperties(1, 1, colour, from, from, v, v, t, gravityEffect, size, size, EnumParticleModel.Cube)
            {
                WithTerrainCollision = false, SelfPropelled = false
            };
            capi.World.SpawnParticles(p);
        }
    }

    // ---------------------------------------------------------------- fumes of the cooling cast

    // Like the crafting machine's leak: in every block of the nine, motes surface now and then (the hotter the cast,
    // the more often and the bigger), crawl outwards low over the ground and die at the edge of the nine.
    private void Fumes()
    {
        float f = be.FumeIntensity;
        if (f <= 0.02f) return;
        double cx = be.Pos.X + 0.5, cz = be.Pos.Z + 0.5;
        float stretch = Motes.LifeStretch(capi);
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (random.NextDouble() > 0.2 + 0.5 * f) continue;
                var at = new Vec3d(be.Pos.X + dx + 0.15 + random.NextDouble() * 0.7, be.Pos.Y + 0.05 + random.NextDouble() * 0.45, be.Pos.Z + dz + 0.15 + random.NextDouble() * 0.7);
                // away from the mold, with a little sideways wander
                double ax = at.X - cx, az = at.Z - cz;
                double len = Math.Sqrt(ax * ax + az * az);
                double angle = len < 0.05 ? random.NextDouble() * Math.PI * 2 : Math.Atan2(az, ax) + (random.NextDouble() - 0.5) * 0.8;
                float speed = FumeSpeedMin + (FumeSpeedMax - FumeSpeedMin) * (float)random.NextDouble();
                float vx = (float)Math.Cos(angle) * speed, vz = (float)Math.Sin(angle) * speed;
                double tx = Math.Abs(vx) < 1e-3 ? 999 : (vx > 0 ? cx + FumeReach - at.X : at.X - (cx - FumeReach)) / Math.Abs(vx);
                double tz = Math.Abs(vz) < 1e-3 ? 999 : (vz > 0 ? cz + FumeReach - at.Z : at.Z - (cz - FumeReach)) / Math.Abs(vz);
                float life = (float)Math.Max(0.5, Math.Min(tx, tz)) / stretch;
                float size = 0.2f + 0.3f * f + (0.2f + 0.1f * f) * (float)random.NextDouble();

                var p = new SimpleParticleProperties(1, 1, Motes.Colour(150), at, at.AddCopy(.001, .001, .001),
                    new Vec3f(vx - .02f, -0.01f, vz - .02f), new Vec3f(vx + .02f, 0.02f, vz + .02f), life, 0, size, size, EnumParticleModel.Quad)
                {
                    WithTerrainCollision = false, SelfPropelled = true, GravityEffect = 0, VertexFlags = (byte)(40 + 100 * f)
                };
                p.OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.CLAMPEDPOSITIVESINUS, (float)Math.PI);
                capi.World.SpawnParticles(p);
            }
    }
}
