using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// Draws the pigment bed of every loaded ring mold: a plate on each cavity floor in the colour the thrown pigments
/// mix to, grey when that channel is not the thrower's to take. One mesh for all molds, tinted per mold.
/// </summary>
public sealed class RingMoldRenderer : ModSystem, IRenderer
{
    private static readonly Vec4f Grey = new(.38f, .38f, .38f, 1f);

    public double RenderOrder => .5;
    public int RenderRange => 32;

    private ICoreClientAPI capi;
    private readonly HashSet<BERingMold> molds = new();
    private MultiTextureMeshRef mesh;
    private bool meshFailed;
    private readonly Matrixf model = new();

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

    public override void StartClientSide(ICoreClientAPI api)
    {
        capi = api;
        api.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "signalslink-ringmold");
    }

    public void Add(BERingMold mold) => molds.Add(mold);
    public void Remove(BERingMold mold) => molds.Remove(mold);

    public void OnRenderFrame(float dt, EnumRenderStage stage)
    {
        if (molds.Count == 0) return;
        if (mesh == null && !LoadMesh()) return;
        var render = capi.Render;
        var camera = capi.World.Player.Entity.CameraPos;
        var accessor = capi.World.BlockAccessor;
        foreach (var mold in molds.ToArray())
        {
            var pos = mold.Pos;
            if (pos == null || mold.Block is not BlockRingMold || !ReferenceEquals(accessor.GetBlockEntity(pos), mold))
            {
                molds.Remove(mold);
                continue;
            }
            var (bed, grey) = mold.Displayed(capi.World.ElapsedMilliseconds);
            if (bed.IsEmpty || mold.FillLevel > 0 || mold.Shattered) continue;
            if (camera.SquareDistanceTo(pos.X + .5, pos.Y + .5, pos.Z + .5) > RenderRange * RenderRange) continue;

            var prog = render.PreparedStandardShader(pos.X, pos.Y, pos.Z);
            prog.ViewMatrix = render.CameraMatrixOriginf;
            prog.ProjectionMatrix = render.CurrentProjectionMatrix;
            if (grey || bed.Channel is not Channel channel) prog.RgbaTint = Grey;
            else
            {
                var (r, g, b) = channel.Light;
                prog.RgbaTint = new Vec4f(r, g, b, 1f);
            }
            prog.ModelMatrix = model.Identity()
                .Translate(pos.X - camera.X, pos.Y - camera.Y, pos.Z - camera.Z)
                .Translate(.5f, 0, .5f).RotateY(mold.MeshAngle).Translate(-.5f, 0, -.5f)
                .Values;
            render.RenderMultiTextureMesh(mesh, "tex");
            prog.RgbaTint = new Vec4f(1, 1, 1, 1);
            prog.Stop();
        }
    }

    private bool LoadMesh()
    {
        if (meshFailed) return false;
        var block = capi.World.GetBlock(new AssetLocation("signalslink", "ringmold-cream-fired"));
        var shape = capi.Assets.TryGet(new AssetLocation("signalslink", "shapes/block/ringmold-bed.json"))?.ToObject<Shape>();
        if (block == null || shape == null)
        {
            capi.Logger.Error("[signalslink] Ring mold bed shape or block missing; the pigment beds are not drawn.");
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
        molds.Clear();
        capi?.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
        base.Dispose();
    }
}
