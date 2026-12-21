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
    /// Beside the full map a panel lists the trains; a click centres the map on one. The panel
    /// sits under the prospecting filter when that is shown and moves up when it is not; the map
    /// dialog itself shows and hides it with the layer's tab, like the filter.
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

        private const int PanelWidth = 260;
        private const int PanelRow = 30;
        private const int PanelMargin = 6;
        private const string ProspectingPanel = "worldmap-layer-prospecting";
        private GuiDialogWorldMap dialog;
        private ElementBounds mapDialogBounds;
        private ElementBounds panelBounds;
        private bool panelClosed;
        private string panelSignature = "";
        private string PanelKey => "worldmap-layer-" + Code;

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
            panelClosed = false;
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

            // The list is rebuilt only when the names change; positions move every answer.
            string signature = string.Join("\n", Array.ConvertAll(trains, Label));
            if (signature != panelSignature && dialog != null) BuildPanel();
        }

        public override void Render(GuiElementMap map, float dt)
        {
            if (!Active || capi == null || texture == null || quad == null) return;

            Ask();
            PlacePanel();

            foreach (TrainMapEntry train in trains) Draw(map, train);
        }

        // ------------------------------------------------------------------ the panel

        public override void ComposeDialogExtras(GuiDialogWorldMap guiDialogWorldMap, GuiComposer compo)
        {
            dialog = guiDialogWorldMap;
            mapDialogBounds = compo.Bounds;
            BuildPanel();
        }

        /// <summary>The panel as the prospecting filter builds its own: a dialog of its own in the map dialog's composers, under the layer's key, disabled until the map enables it with the tab.</summary>
        private void BuildPanel()
        {
            if (dialog == null || mapDialogBounds == null) return;

            bool wasEnabled = dialog.Composers[PanelKey]?.Enabled ?? false;
            panelSignature = string.Join("\n", Array.ConvertAll(trains, Label));

            panelBounds = ElementStdBounds.AutosizedMainDialog.WithFixedPosition(PanelX(), PanelY()).WithAlignment(EnumDialogArea.None);
            ElementBounds content = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            content.BothSizing = ElementSizing.FitToChildren;

            GuiComposer panel = capi.Gui.CreateCompo(PanelKey, panelBounds)
                .AddShadedDialogBG(content, false)
                .AddDialogTitleBar(Lang.Get("signalslinkytt:trainmap-title"), () => { panelClosed = true; if (dialog.Composers[PanelKey] != null) dialog.Composers[PanelKey].Enabled = false; })
                .BeginChildElements(content);

            // A button draws its text centred; the name goes on top of a wordless button, left-aligned,
            // cut with an ellipsis where it would not fit the row: one line, never a wrap into the row below.
            // The button first, as the first element under the mouse takes the click.
            CairoFont font = CairoFont.WhiteSmallText();
            int textWidth = PanelWidth - 2 * PanelMargin - 16;

            for (int i = 0; i < trains.Length; i++)
            {
                TrainMapEntry train = trains[i];
                int y = 30 + i * PanelRow;

                panel.AddSmallButton("", () => Center(train), ElementBounds.Fixed(PanelMargin, y, PanelWidth - 2 * PanelMargin, PanelRow - 4), EnumButtonStyle.Small);
                panel.AddDynamicText(Fit(Label(train), font, textWidth), font, ElementBounds.Fixed(PanelMargin + 8, y + 5, textWidth, PanelRow - 4));
            }

            // Bounds that fit their children need one; an empty panel is hidden anyway.
            if (trains.Length == 0) panel.AddStaticText("", CairoFont.WhiteSmallText(), ElementBounds.Fixed(0, 30, PanelWidth, PanelRow));

            dialog.Composers[PanelKey] = panel.EndChildElements().Compose();
            dialog.Composers[PanelKey].Enabled = wasEnabled && trains.Length > 0 && !panelClosed;
        }

        /// <summary>Right of the map dialog; under the prospecting filter while that is shown, else where the filter would be.</summary>
        private void PlacePanel()
        {
            GuiComposer panel = dialog?.Composers[PanelKey];
            if (panel == null || panelBounds == null) return;

            // Shown while the layer is on (this runs only then), the full map is up, there is
            // something to list and the player has not closed it with the cross. The map dialog
            // turns it off with the tab, and on again: that is how a closed panel comes back, as
            // the prospecting filter does. A panel found enabled while closed means the tab was clicked.
            if (panel.Enabled && panelClosed) panelClosed = false;

            bool fullMap = dialog.DialogType == EnumDialogType.Dialog;
            panel.Enabled = fullMap && trains.Length > 0 && !panelClosed;

            double x = PanelX(), y = PanelY();
            if (Math.Abs(panelBounds.fixedX - x) > 0.5 || Math.Abs(panelBounds.fixedY - y) > 0.5)
            {
                panelBounds.WithFixedPosition(x, y);
                panelBounds.CalcWorldBounds();
            }
        }

        private double PanelX() => (mapDialogBounds.renderX + mapDialogBounds.OuterWidth) / RuntimeEnv.GUIScale + 10;

        private double PanelY()
        {
            double y = mapDialogBounds.renderY / RuntimeEnv.GUIScale;
            GuiComposer prospecting = dialog?.Composers[ProspectingPanel];
            if (prospecting != null && prospecting.Enabled) y += prospecting.Bounds.OuterHeight / RuntimeEnv.GUIScale + 10;
            return y;
        }

        private bool Center(TrainMapEntry train)
        {
            (dialog?.SingleComposer?.GetElement("mapElem") as GuiElementMap)?.CenterMapTo(new BlockPos((int)Math.Floor(train.X), 0, (int)Math.Floor(train.Z)));
            return true;
        }

        /// <summary>The text as is when it fits the width (unscaled), else cut short with an ellipsis.</summary>
        private static string Fit(string text, CairoFont font, int width)
        {
            double room = GuiElement.scaled(width);
            if (font.GetTextExtents(text).Width <= room) return text;

            for (int length = text.Length - 1; length > 0; length--)
            {
                string cut = text.Substring(0, length).TrimEnd() + "\u2026";
                if (font.GetTextExtents(cut).Width <= room) return cut;
            }

            return "\u2026";
        }

        private static string Label(TrainMapEntry train)
        {
            return train.Virtual ? Lang.Get("signalslinkytt:trainmap-panel-offscreen", train.Name) : train.Name;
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
