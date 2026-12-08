using System;
using System.Collections.Generic;
using System.Text;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace SignalsLink.src.signals.handbook
{
    /// <summary>
    /// Rich text component for <sl-fold title="...">inner VTML</sl-fold>: a heading line with an
    /// arrow that shows or hides the inner text. The inner VTML is laid out by a private
    /// GuiElementRichtext; this component draws its parts and forwards mouse events to them.
    /// Toggling asks the enclosing handbook richtext to recompose, so the page grows or shrinks.
    /// </summary>
    public class FoldComponent : RichTextComponentBase
    {
        public const string TagName = "sl-fold";
        const double GapTopUnscaled = 4;
        const double GapInnerUnscaled = 2;
        const double GapBottomUnscaled = 4;
        const float HandbookVisibleHeight = 500f;

        /// <summary>Open/closed per fold, kept for the whole game session.</summary>
        static readonly Dictionary<string, bool> openState = new Dictionary<string, bool>();

        readonly ICoreClientAPI capi;
        readonly CairoFont font;
        readonly CairoFont headFont;
        readonly string title;
        readonly string innerVtml;
        readonly string stateKey;
        bool open;

        GuiElementRichtext inner;
        double innerWidth = -1;
        double gapTop, headH, innerX, innerY, innerH;
        LineRectangled headRect = new LineRectangled();
        bool wasMouseDown, hover;

        public static void Register(ICoreClientAPI api)
        {
            api.RegisterVtmlTagConverter(TagName, (capi, token, fontStack, didClickLink) => new FoldComponent(capi, token, fontStack.Peek()));
        }

        public FoldComponent(ICoreClientAPI capi, VtmlTagToken token, CairoFont baseFont) : base(capi)
        {
            this.capi = capi;
            font = baseFont;
            // Same size as the text, bold, in the section-heading colour.
            headFont = baseFont.Clone().WithWeight(FontWeight.Bold);
            headFont.Color = new double[] { 0x60 / 255.0, 0x82 / 255.0, 0xB6 / 255.0, 1 };

            token.Attributes.TryGetValue("title", out title);
            title ??= "";
            token.Attributes.TryGetValue("open", out string openAttr);
            innerVtml = ToVtml(token);
            stateKey = title + "|" + innerVtml.GetHashCode();
            if (!openState.TryGetValue(stateKey, out open)) open = openAttr == "true";

            Float = EnumFloat.None;
            UnscaledMarginTop = 4;
            MouseOverCursor = "linkselect";
            BoundsPerLine = new LineRectangled[] { new LineRectangled(0, 0, 0, 0) };
        }

        #region Inner VTML

        /// <summary>The parser gives us tokens; the richtext wants a string again.</summary>
        static string ToVtml(VtmlTagToken token)
        {
            var sb = new StringBuilder();
            foreach (var child in token.ChildElements) Append(child, sb);
            return sb.ToString();
        }

        static void Append(VtmlToken token, StringBuilder sb)
        {
            if (token is VtmlTextToken text)
            {
                sb.Append(text.Text.Replace("<", "&lt;").Replace(">", "&gt;"));
                return;
            }
            if (token is not VtmlTagToken tag) return;
            if (tag.Name == "br") { sb.Append("<br>"); return; }

            sb.Append('<').Append(tag.Name);
            if (tag.Attributes != null)
            {
                foreach (var kv in tag.Attributes) sb.Append(' ').Append(kv.Key).Append("=\"").Append(kv.Value).Append('"');
            }
            if (tag.ChildElements.Count == 0) { sb.Append("/>"); return; }
            sb.Append('>');
            foreach (var child in tag.ChildElements) Append(child, sb);
            sb.Append("</").Append(tag.Name).Append('>');
        }

        void EnsureInner(double width)
        {
            if (inner != null && Math.Abs(innerWidth - width) < 0.5) return;
            inner?.Dispose();

            var comps = VtmlUtil.Richtextify(capi, innerVtml, font);
            ElementBounds bounds = ElementBounds.Fixed(0, 0, width / RuntimeEnv.GUIScale, 10);
            bounds.ParentBounds = capi.Gui.WindowBounds;
            inner = new GuiElementRichtext(capi, comps, bounds);
            inner.CalcHeightAndPositions();
            inner.Bounds.CalcWorldBounds();
            innerWidth = width;
        }

        #endregion

        public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
        {
            TextFlowPath fp = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
            double width = fp.X2 - fp.X1;
            gapTop = GuiElement.scaled(GapTopUnscaled);
            headH = capi.Gui.Text.GetLineHeight(headFont);

            bool startBelow = offsetX > 0;
            double y = lineY + (startBelow ? currentLineHeight : 0);
            UnscaledMarginTop = 4 + (startBelow ? currentLineHeight / RuntimeEnv.GUIScale : 0);

            innerX = fp.X1;
            innerY = y + gapTop + headH + GuiElement.scaled(GapInnerUnscaled);
            innerH = 0;
            if (open)
            {
                EnsureInner(width);
                innerH = inner.Bounds.OuterHeight;
            }

            headRect = new LineRectangled(fp.X1, y + gapTop, width, headH);
            double total = gapTop + headH + (open ? GuiElement.scaled(GapInnerUnscaled) + innerH + GuiElement.scaled(GapBottomUnscaled) : 0);
            BoundsPerLine[0] = new LineRectangled(fp.X1, y, width, total);

            nextOffsetX = 0;
            return EnumCalcBoundsResult.Nextline;
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            headFont.SetupContext(ctx);
            capi.Gui.Text.DrawTextLine(ctx, headFont, (open ? "▼ " : "► ") + title, headRect.X, headRect.Y);

            if (!open || inner == null) return;
            ctx.Save();
            ctx.Translate(innerX, innerY);
            foreach (var comp in inner.Components) comp.ComposeElements(ctx, surface);
            ctx.Restore();
        }

        public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
        {
            hover = headRect.PointInside(capi.Input.MouseX - renderX, capi.Input.MouseY - renderY);

            if (!open || inner == null) return;
            foreach (var comp in inner.Components)
            {
                comp.RenderColor = RenderColor;
                comp.RenderInteractiveElements(deltaTime, renderX + innerX, renderY + innerY, renderZ);
            }
        }

        public override bool UseMouseOverCursor(ElementBounds richtextBounds)
        {
            if (hover) return true;
            if (!open || inner == null) return false;
            foreach (var comp in inner.Components)
            {
                if (comp.UseMouseOverCursor(richtextBounds)) { MouseOverCursor = comp.MouseOverCursor ?? "linkselect"; return true; }
            }
            return false;
        }

        MouseEvent Inner(MouseEvent args) => new MouseEvent((int)(args.X - innerX), (int)(args.Y - innerY), args.DeltaX, args.DeltaY, args.Button, args.Modifiers);

        public override void OnMouseMove(MouseEvent args)
        {
            if (!open || inner == null) return;
            var e = Inner(args);
            foreach (var comp in inner.Components) comp.OnMouseMove(e);
        }

        public override void OnMouseDown(MouseEvent args)
        {
            wasMouseDown = headRect.PointInside(args.X, args.Y);
            if (wasMouseDown || !open || inner == null) return;
            var e = Inner(args);
            foreach (var comp in inner.Components) comp.OnMouseDown(e);
            if (e.Handled) args.Handled = true;
        }

        public override void OnMouseUp(MouseEvent args)
        {
            if (wasMouseDown)
            {
                wasMouseDown = false;
                if (headRect.PointInside(args.X, args.Y))
                {
                    args.Handled = true;
                    Toggle();
                }
                return;
            }
            if (!open || inner == null) return;
            var e = Inner(args);
            foreach (var comp in inner.Components) comp.OnMouseUp(e);
            if (e.Handled) args.Handled = true;
        }

        void Toggle()
        {
            open = !open;
            openState[stateKey] = open;
            capi.Gui.PlaySound("menubutton_press");

            // Find the richtext we live in and let it lay the page out again.
            foreach (GuiDialog dialog in capi.Gui.OpenedGuis)
            {
                foreach (GuiComposer composer in dialog.Composers.Values)
                {
                    GuiElementRichtext richtext;
                    try { richtext = composer.GetRichtext("richtext"); } catch { continue; }
                    if (richtext == null || Array.IndexOf(richtext.Components, this) < 0) continue;

                    richtext.RecomposeText();
                    GuiElementScrollbar scrollbar = null;
                    try { scrollbar = composer.GetScrollbar("scrollbar"); } catch { }
                    scrollbar?.SetHeights(HandbookVisibleHeight, (float)richtext.Bounds.fixedHeight);
                    return;
                }
            }
        }

        public override void Dispose()
        {
            base.Dispose();
            inner?.Dispose(); inner = null;
        }
    }
}
