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
        readonly CairoFont font, boldFont;
        internal readonly record struct CodeLine(string Text, bool Bold);
        readonly CodeLine[] lines;
        readonly string clipboardText;
        readonly string[] captions;
        readonly CairoFont captionFont;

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
            boldFont = font.Clone().WithWeight(FontWeight.Bold);
            lines = ExtractLines(token);
            clipboardText = PlainText(lines);
            captions = DiagramCaptions(token, lines);
            if (captions != null) captionFont = baseFont.Clone().WithFontSize(15);

            Float = EnumFloat.None;
            UnscaledMarginTop = 4;
            MouseOverCursor = "linkselect";
            BoundsPerLine = new LineRectangled[] { new LineRectangled(0, 0, 0, 0) };
        }

        internal static string PlainText(CodeLine[] rows) => string.Join("\n", Array.ConvertAll(rows, row => row.Text));

        // One condition per line. A strong tag marks the line without changing the paper.
        internal static CodeLine[] ExtractLines(VtmlTagToken token)
        {
            var result = new List<CodeLine>();
            var current = new StringBuilder();
            bool bold = false;
            Collect(token, false);
            FinishLine();
            while (result.Count > 1 && result[^1].Text.Length == 0) result.RemoveAt(result.Count - 1);
            return result.ToArray();

            void FinishLine()
            {
                string text = current.ToString().Trim();
                if (text.Length > 0 || result.Count > 0) result.Add(new(text, bold));
                current.Clear();
                bold = false;
            }

            void Collect(VtmlToken node, bool strong)
            {
                if (node is VtmlTextToken text)
                {
                    current.Append(text.Text);
                    bold |= strong && !string.IsNullOrWhiteSpace(text.Text);
                }
                else if (node is VtmlTagToken tag)
                {
                    if (tag.Name == "br") FinishLine();
                    else foreach (var child in tag.ChildElements) Collect(child, strong || tag.Name == "strong");
                }
            }
        }

        // Annotate the introductory when/amount example without adding labels to the clipboard.
        internal static string[] DiagramCaptions(VtmlTagToken token, CodeLine[] rows)
        {
            if (!token.Attributes.TryGetValue("diagram", out string legend)) return null;
            var labels = legend.Split('|');
            if (labels.Length != 6) return null;
            var result = new string[rows.Length];
            int section = 0, block = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                string text = rows[i].Text;
                if (text.StartsWith("when "))
                {
                    block = 0;
                    result[i] = $"{labels[0]} {++section} · {labels[1]}";
                }
                else if (text.Length == 0) result[i] = labels[5];
                else
                {
                    bool first = i == 0 || rows[i - 1].Text.Length == 0;
                    string role = text.StartsWith("amount ") ? labels[4] : labels[3];
                    result[i] = first ? $"{labels[2]} {++block} · {role}" : role;
                }
            }
            return result;
        }

        double TextInset(int i) => captions == null ? pad : pad * (lines[i].Text.StartsWith("when ") ? 3 : 6);

        void DrawDiagram(Context ctx, double x, double y, double width)
        {
            double codeEnd = 0, labelWidth = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                codeEnd = Math.Max(codeEnd, TextInset(i) + LineFont(i).GetTextExtents(lines[i].Text).XAdvance);
                labelWidth = Math.Max(labelWidth, captionFont.GetTextExtents(captions[i]).XAdvance);
            }
            double right = width - iconSize - 2 * pad;
            double labelX = Math.Min(Math.Max(codeEnd + 3 * pad, width * .52), right - labelWidth);
            if (labelX < codeEnd + pad) labelX = codeEnd + pad;
            double scale = Math.Min(1, (right - labelX) / Math.Max(1, labelWidth));
            if (scale <= 0) return;

            ctx.Save();
            ctx.LineWidth = GuiElement.scaled(2);
            for (int i = 0; i < lines.Length; i++)
            {
                string text = lines[i].Text;
                bool header = text.StartsWith("when ");
                bool blank = text.Length == 0;
                double top = y + i * lineHeight, mid = top + lineHeight / 2;
                if (header || (!blank && i > 0 && lines[i - 1].Text.Length == 0))
                {
                    // Outer gold bracket spans the section. Each inner blue bracket spans one block.
                    int end = i + 1;
                    while (end < lines.Length && (header ? !lines[end].Text.StartsWith("when ") : lines[end].Text.Length > 0)) end++;
                    while (end > i + 1 && lines[end - 1].Text.Length == 0) end--;
                    double left = x + (header ? pad : 4 * pad);
                    double bottom = y + end * lineHeight - pad / 2;
                    if (header) ctx.SetSourceRGBA(1, .77, .35, 1);
                    else ctx.SetSourceRGBA(.48, .82, 1, 1);
                    ctx.MoveTo(left + pad, top + pad / 2);
                    ctx.LineTo(left, top + pad / 2);
                    ctx.LineTo(left, bottom);
                    ctx.LineTo(left + pad, bottom);
                    ctx.Stroke();
                }
                double start = TextInset(i) + LineFont(i).GetTextExtents(text).XAdvance;
                ctx.SetSourceRGBA(1, .91, .73, blank ? .18 : .42);
                ctx.MoveTo(x + start + pad / 2, mid);
                ctx.LineTo(x + labelX - pad / 2, mid);
                ctx.Stroke();
                ctx.Save();
                ctx.Translate(x + labelX, mid);
                ctx.Scale(scale, scale);
                captionFont.SetupContext(ctx);
                capi.Gui.Text.DrawTextLine(ctx, captionFont, captions[i], 0, -capi.Gui.Text.GetLineHeight(captionFont) / 2);
                ctx.Restore();
            }
            ctx.Restore();
        }

        CairoFont LineFont(int i) => lines[i].Bold ? boldFont : font;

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

        internal IEnumerable<HandbookSearch.Row> SearchRows(double x, double y)
        {
            var b = BoundsPerLine[0];
            for (int i = 0; i < lines.Length; i++)
                yield return new(lines[i].Text, LineFont(i), x + b.X + TextInset(i), y + b.Y + gapTop + pad + i * lineHeight, lineHeight);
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

            if (captions != null) DrawDiagram(ctx, x, y + pad, w);
            for (int i = 0; i < lines.Length; i++)
            {
                var lineFont = LineFont(i);
                lineFont.SetupContext(ctx);
                capi.Gui.Text.DrawTextLine(ctx, lineFont, lines[i].Text, x + TextInset(i), y + pad + i * lineHeight);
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
