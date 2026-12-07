using System.Collections.Generic;
using System.Text;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.handbook
{
    /// <summary>
    /// Rich text component for the <sl-code>...</sl-code> VTML tag: a boxed, line-preserving text
    /// (a paper example) with a copy icon in the top right corner. Clicking the box puts
    /// the text into the clipboard so the player can paste it onto a parchment.
    /// The tag name carries the mod prefix because VTML tag converters are one global table.
    /// </summary>
    public class CodeBlockComponent : RichTextComponentBase
    {
        public const string TagName = "sl-code";

        const double PadUnscaled = 6;
        const double GapTopUnscaled = 4;
        const double IconUnscaled = 16;
        const long CopiedShowMs = 1500;

        readonly ICoreClientAPI capi;
        readonly CairoFont font;
        readonly string[] lines;
        readonly string clipboardText;

        double lineHeight, pad, gapTop, iconSize;
        LineRectangled iconRect = new LineRectangled();

        bool wasMouseDown;
        bool isHover;
        long copiedUntilMs;

        LoadedTexture iconHoverTex;
        LoadedTexture hintTex;
        LoadedTexture copiedTex;

        public static void Register(ICoreClientAPI api)
        {
            api.RegisterVtmlTagConverter(TagName, (capi, token, fontStack, didClickLink) => new CodeBlockComponent(capi, token, fontStack.Peek()));
        }

        public CodeBlockComponent(ICoreClientAPI capi, VtmlTagToken token, CairoFont baseFont) : base(capi)
        {
            this.capi = capi;
            font = baseFont.Clone();
            // Fixed-pitch font so the paper reads as typed; the game ships none, so use the system one.
            font.Fontname = RuntimeEnv.OS == OS.Windows ? "Consolas" : "monospace";
            lines = ExtractLines(token);
            clipboardText = string.Join("\n", lines);

            Float = EnumFloat.None;
            UnscaledMarginTop = 4;
            MouseOverCursor = "linkselect";
            BoundsPerLine = new LineRectangled[] { new LineRectangled(0, 0, 0, 0) };
        }

        /// <summary>Text tokens become line content, br tags break lines; nested tags are flattened.</summary>
        static string[] ExtractLines(VtmlTagToken token)
        {
            var result = new List<string>();
            var current = new StringBuilder();
            Collect(token, current, result);
            result.Add(current.ToString());

            for (int i = 0; i < result.Count; i++) result[i] = result[i].Trim();
            while (result.Count > 0 && result[0].Length == 0) result.RemoveAt(0);
            while (result.Count > 0 && result[result.Count - 1].Length == 0) result.RemoveAt(result.Count - 1);
            if (result.Count == 0) result.Add("");
            return result.ToArray();
        }

        static void Collect(VtmlToken token, StringBuilder current, List<string> lines)
        {
            if (token is VtmlTextToken text)
            {
                current.Append(text.Text);
                return;
            }
            if (token is VtmlTagToken tag)
            {
                if (tag.Name == "br")
                {
                    lines.Add(current.ToString());
                    current.Clear();
                    return;
                }
                foreach (var child in tag.ChildElements) Collect(child, current, lines);
            }
        }

        public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
        {
            TextFlowPath fp = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];

            lineHeight = capi.Gui.Text.GetLineHeight(font);
            pad = GuiElement.scaled(PadUnscaled);
            gapTop = GuiElement.scaled(GapTopUnscaled);
            iconSize = GuiElement.scaled(IconUnscaled);

            // Something already on this line: start below it and make the richtext advance by that line too.
            bool startBelow = offsetX > 0;
            double y = lineY + (startBelow ? currentLineHeight : 0);
            UnscaledMarginTop = 4 + (startBelow ? currentLineHeight / RuntimeEnv.GUIScale : 0);

            double height = gapTop + pad * 2 + lines.Length * lineHeight;
            BoundsPerLine[0] = new LineRectangled(fp.X1, y, fp.X2 - fp.X1, height);

            iconRect = new LineRectangled(fp.X2 - pad - iconSize, y + gapTop + pad * 0.5, iconSize, iconSize);

            nextOffsetX = 0;
            return EnumCalcBoundsResult.Nextline;
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            LineRectangled b = BoundsPerLine[0];
            double x = b.X, y = b.Y + gapTop, w = b.Width, h = b.Height - gapTop;

            GuiElement.RoundRectangle(ctx, x, y, w, h, GuiStyle.ElementBGRadius * 2);
            ctx.SetSourceRGBA(0, 0, 0, 0.35);
            ctx.FillPreserve();
            ctx.SetSourceRGBA(1, 1, 1, 0.12);
            ctx.LineWidth = 1;
            ctx.Stroke();

            font.SetupContext(ctx);
            for (int i = 0; i < lines.Length; i++)
            {
                capi.Gui.Text.DrawTextLine(ctx, font, lines[i], x + pad, y + pad + i * lineHeight);
            }

            capi.Gui.Icons.DrawIcon(ctx, "copy", iconRect.X, iconRect.Y, iconRect.Width, iconRect.Height, new double[] { 1, 1, 1, 0.55 });

            ComposeIconHoverTexture();
        }

        void ComposeIconHoverTexture()
        {
            int size = (int)iconSize + 2;
            using var surface = new ImageSurface(Format.Argb32, size, size);
            using var ctx = new Context(surface);
            capi.Gui.Icons.DrawIcon(ctx, "copy", 1, 1, iconSize, iconSize, new double[] { 1, 1, 1, 1 });
            if (iconHoverTex == null) iconHoverTex = new LoadedTexture(capi);
            capi.Gui.LoadOrUpdateCairoTexture(surface, true, ref iconHoverTex);
        }

        public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
        {
            LineRectangled b = BoundsPerLine[0];
            double relX = capi.Input.MouseX - renderX;
            double relY = capi.Input.MouseY - renderY;
            isHover = b.PointInside(relX, relY) && relY >= b.Y + gapTop;

            bool showCopied = capi.ElapsedMilliseconds < copiedUntilMs;

            if (isHover || showCopied)
            {
                capi.Render.Render2DTexturePremultipliedAlpha(iconHoverTex.TextureId,
                    renderX + iconRect.X - 1, renderY + iconRect.Y - 1, iconHoverTex.Width, iconHoverTex.Height, (float)renderZ + 50);
            }

            LoadedTexture label = showCopied ? CopiedTexture() : (isHover ? HintTexture() : null);
            if (label != null)
            {
                capi.Render.Render2DTexturePremultipliedAlpha(label.TextureId,
                    renderX + iconRect.X - label.Width - GuiElement.scaled(4), renderY + iconRect.Y + (iconRect.Height - label.Height) / 2,
                    label.Width, label.Height, (float)renderZ + 60);
            }
        }

        LoadedTexture HintTexture() => hintTex ??= GenLabel(Lang.Get("signalslink:code-copy"));
        LoadedTexture CopiedTexture() => copiedTex ??= GenLabel(Lang.Get("signalslink:code-copied"));

        LoadedTexture GenLabel(string text)
        {
            return capi.Gui.TextTexture.GenTextTexture(text, CairoFont.WhiteDetailText(), new TextBackground()
            {
                FillColor = GuiStyle.DialogDefaultBgColor,
                HorPadding = 4,
                VerPadding = 2,
                Radius = GuiStyle.ElementBGRadius
            });
        }

        public override bool UseMouseOverCursor(ElementBounds richtextBounds) => isHover;

        public override void OnMouseDown(MouseEvent args)
        {
            wasMouseDown = BoundsPerLine[0].PointInside(args.X, args.Y);
        }

        public override void OnMouseUp(MouseEvent args)
        {
            if (!wasMouseDown) return;
            wasMouseDown = false;
            if (!BoundsPerLine[0].PointInside(args.X, args.Y)) return;

            capi.Input.ClipboardText = clipboardText;
            copiedUntilMs = capi.ElapsedMilliseconds + CopiedShowMs;
            capi.Gui.PlaySound("menubutton_press");
            args.Handled = true;
        }

        public override void Dispose()
        {
            base.Dispose();
            iconHoverTex?.Dispose(); iconHoverTex = null;
            hintTex?.Dispose(); hintTex = null;
            copiedTex?.Dispose(); copiedTex = null;
        }
    }
}
