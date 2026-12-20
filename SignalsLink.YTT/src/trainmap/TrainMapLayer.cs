using System;
using System.Text;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SignalsLink.YTT.src.trainmap
{
    /// <summary>
    /// The map layer "My trains": the player's own named locomotives as arrows, loaded or
    /// off-screen, as the server reports them. Asked for every other second while a map shows
    /// the layer, once a minute while the answer is "none" (most players have no named train,
    /// and a minimap is open all day); stops asking once the server says the markers are off.
    /// </summary>
    public class TrainMapLayer : MarkerMapLayer
    {
        public const string Code = "signalslinkytt-trains";
        private const long RequestGapMs = 2000;
        private const long IdleGapMs = 60000;

        /// <summary>The live layer, for the answer coming over the channel.</summary>
        public static TrainMapLayer Current;

        private readonly ICoreClientAPI capi;
        private readonly Matrixf mvMat = new Matrixf();
        private Vec2f viewPos = new Vec2f();
        private readonly Vec3d worldPos = new Vec3d();
        private readonly Vec4f color = new Vec4f();
        private LoadedTexture texture;
        private MeshRef quad;
        private TrainMapEntry[] trains = Array.Empty<TrainMapEntry>();
        private long requestedAt;
        private bool disabled;

        public TrainMapLayer(ICoreAPI api, IWorldMapManager mapSink) : base(api, mapSink)
        {
            capi = api as ICoreClientAPI;
            Current = this;
        }

        public override string Title => Lang.Get("signalslinkytt:trainmap-title");
        public override string LayerGroupCode => Code;
        public override EnumMapAppSide DataSide => EnumMapAppSide.Client;
        public override bool RequireChunkLoaded => false;

        public override void OnMapOpenedClient()
        {
            if (capi == null) return;

            disabled = false;
            requestedAt = -RequestGapMs;

            if (texture == null)
            {
                // The player arrow in locomotive colours: dark body, light rim.
                int size = (int)GuiElement.scaled(32);
                ImageSurface surface = new ImageSurface(Format.Argb32, size, size);
                Context ctx = new Context(surface);
                ctx.SetSourceRGBA(0, 0, 0, 0);
                ctx.Paint();
                capi.Gui.Icons.DrawMapPlayer(ctx, 0, 0, size, size, new double[] { 0.9, 0.9, 0.9, 1 }, new double[] { 0.16, 0.16, 0.2, 1 });
                texture = new LoadedTexture(capi, capi.Gui.LoadCairoTexture(surface, false), size / 2, size / 2);
                ctx.Dispose();
                surface.Dispose();
            }

            quad ??= capi.Render.UploadMesh(QuadMeshUtil.GetQuad());
        }

        public void OnPacket(TrainMapPacket packet)
        {
            if (packet == null) return;

            disabled = packet.Disabled;
            trains = packet.Trains ?? Array.Empty<TrainMapEntry>();

            if (trains.Length == 0) requestedAt = capi.World.ElapsedMilliseconds + IdleGapMs - RequestGapMs;
        }

        public override void Render(GuiElementMap map, float dt)
        {
            if (!Active || capi == null || texture == null || quad == null) return;

            Ask();

            foreach (TrainMapEntry train in trains) Draw(map, train);
        }

        private void Ask()
        {
            long now = capi.World.ElapsedMilliseconds;
            if (disabled || now - requestedAt < RequestGapMs) return;

            requestedAt = now;
            capi.Network.GetChannel(SignalsLinkYttMod.TrainMapChannel)?.SendPacket(new TrainMapRequest());
        }

        /// <summary>As the game draws a creature on the map; an off-screen train is drawn paler.</summary>
        private void Draw(GuiElementMap map, TrainMapEntry train)
        {
            worldPos.Set(train.X, 0, train.Z);
            map.TranslateWorldPosToViewPos(worldPos, ref viewPos);
            float x = (float)(map.Bounds.renderX + viewPos.X);
            float y = (float)(map.Bounds.renderY + viewPos.Y);

            IShaderProgram shader = capi.Render.GetEngineShader(EnumShaderProgram.Gui);
            capi.Render.GlToggleBlend(true);
            color.Set(1, 1, 1, train.Virtual ? 0.55f : 1f);
            shader.Uniform("rgbaIn", color);
            shader.Uniform("applyColor", 0);
            shader.Uniform("extraGlow", 0);
            shader.Uniform("noTexture", 0f);
            shader.BindTexture2D("tex2d", texture.TextureId, 0);

            mvMat.Set(capi.Render.CurrentModelviewMatrix)
                .Translate(x, y, 60)
                .Scale(texture.Width, texture.Height, 0)
                .Scale(0.5f, 0.5f, 0)
                .RotateZ(-train.Yaw + GameMath.PI);

            shader.UniformMatrix("projectionMatrix", capi.Render.CurrentProjectionMatrix);
            shader.UniformMatrix("modelViewMatrix", mvMat.Values);
            capi.Render.RenderMesh(quad);
        }

        public override void OnMouseMoveClient(MouseEvent args, GuiElementMap mapElem, StringBuilder hoverText)
        {
            if (!Active || capi == null) return;

            double reach = GuiElement.scaled(8);
            double mouseX = args.X - mapElem.Bounds.renderX;
            double mouseY = args.Y - mapElem.Bounds.renderY;

            foreach (TrainMapEntry train in trains)
            {
                worldPos.Set(train.X, 0, train.Z);
                mapElem.TranslateWorldPosToViewPos(worldPos, ref viewPos);

                if (Math.Abs(viewPos.X - mouseX) < reach && Math.Abs(viewPos.Y - mouseY) < reach)
                {
                    hoverText.AppendLine(Lang.Get(train.Virtual ? "signalslinkytt:trainmap-hover-offscreen" : "signalslinkytt:trainmap-hover", train.Name));
                }
            }
        }

        public override void Dispose()
        {
            texture?.Dispose();
            texture = null;
            quad?.Dispose();
            quad = null;
            if (Current == this) Current = null;
            base.Dispose();
        }
    }
}
