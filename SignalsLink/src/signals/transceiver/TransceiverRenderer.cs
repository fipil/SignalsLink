using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// Draws the glass ring of every loaded transceiver: dark glass while uncharged, glowing in the channel colour
/// while charged. The ring is not part of the block shape, so its colour can follow the channel without a
/// variant per colour. One renderer and one mesh serve all transceivers, like the clock lights.
/// </summary>
public sealed class TransceiverRenderer : ModSystem, IRenderer
{
    private static readonly Vec4f Dark = new(.09f, .09f, .11f, 1f);
    // settled in game 2026-12-03: lit, no colour added to the glow, the glass slightly darkened so its pattern shows
    private const int GlowStrength = 205;
    private const float GlowAlpha = 0f;
    private const float TintScale = .6f;

    public double RenderOrder => .5;
    public int RenderRange => 48;

    private ICoreClientAPI capi;
    private readonly HashSet<BETransceiver> transceivers = new();
    private MultiTextureMeshRef mesh;
    private bool meshFailed;
    private readonly Matrixf model = new();

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

    public override void StartClientSide(ICoreClientAPI api)
    {
        capi = api;
        api.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "signalslink-transceiver");
    }

    public void Add(BETransceiver be) => transceivers.Add(be);
    public void Remove(BETransceiver be) => transceivers.Remove(be);

    public void OnRenderFrame(float dt, EnumRenderStage stage)
    {
        if (transceivers.Count == 0) return;
        if (mesh == null && !LoadMesh()) return;
        var render = capi.Render;
        var camera = capi.World.Player.Entity.CameraPos;
        var accessor = capi.World.BlockAccessor;
        foreach (var be in transceivers.ToArray())
        {
            var pos = be.Pos;
            if (pos == null || be.Block is not BlockTransceiver || !ReferenceEquals(accessor.GetBlockEntity(pos), be))
            {
                transceivers.Remove(be);
                continue;
            }
            if (camera.SquareDistanceTo(pos.X + .5, pos.Y + .5, pos.Z + .5) > RenderRange * RenderRange) continue;

            var prog = render.PreparedStandardShader(pos.X, pos.Y, pos.Z);
            prog.ViewMatrix = render.CameraMatrixOriginf;
            prog.ProjectionMatrix = render.CurrentProjectionMatrix;
            if (be.Charged && be.Channel is Channel channel)
            {
                var (r, g, b) = channel.Light;
                // lit from within, but not so hard that the glass pattern washes out to one flat colour
                prog.RgbaTint = new Vec4f(r * TintScale, g * TintScale, b * TintScale, 1f);
                prog.RgbaGlowIn = new Vec4f(r, g, b, GlowAlpha);
                prog.ExtraGlow = GlowStrength;
            }
            else
            {
                prog.RgbaTint = Dark;
                prog.ExtraGlow = 0;
            }
            var shape = be.Block?.Shape;
            float rx = shape?.rotateX ?? 0, ry = shape?.rotateY ?? 0, rz = shape?.rotateZ ?? 0;
            prog.ModelMatrix = model.Identity()
                .Translate(pos.X - camera.X, pos.Y - camera.Y, pos.Z - camera.Z)
                .Translate(.5f, .5f, .5f).RotateXDeg(rx).RotateYDeg(ry).RotateZDeg(rz).Translate(-.5f, -.5f, -.5f)
                .Values;
            render.RenderMultiTextureMesh(mesh, "tex");
            prog.ExtraGlow = 0;
            prog.RgbaTint = new Vec4f(1, 1, 1, 1);
            prog.Stop();
        }
    }

    private bool LoadMesh()
    {
        if (meshFailed) return false;
        var block = capi.World.GetBlock(new AssetLocation("signalslink", "transceiver-off-north-down"));
        var shape = capi.Assets.TryGet(new AssetLocation("signalslink", "shapes/block/transceiver/ring.json"))?.ToObject<Shape>();
        if (block == null || shape == null)
        {
            capi.Logger.Error("[signalslink] Transceiver ring shape or block missing; the rings are not drawn.");
            meshFailed = true;
            return false;
        }
        capi.Tesselator.TesselateShape(block, shape, out MeshData data);
        mesh = capi.Render.UploadMultiTextureMesh(data);
        return true;
    }

    public override void Dispose()
    {
        mesh?.Dispose();
        mesh = null;
        transceivers.Clear();
        capi?.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
        base.Dispose();
    }
}
