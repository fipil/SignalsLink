using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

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
        /// <summary>icon="domain:code": a block or item drawn in full colour before the title.</summary>
        readonly ItemSlot iconSlot;
        /// <summary>heading="true": looks like a vanilla section heading and takes the place of the (empty) one above it.</summary>
        readonly bool headingStyle;
        readonly string innerVtml;
        readonly string stateKey;
        bool open;

        GuiElementRichtext inner;
        double innerWidth = -1;
        double gapTop, headH, innerX, innerY, innerH, titleX, titleW;
        LineRectangled headRect = new LineRectangled();
        bool wasMouseDown, hover;

        /// <summary>sl-if mod="modid": the inner text shows only when that mod is loaded.</summary>
        public const string IfTagName = "sl-if";
        readonly bool headerless;

        public static void Register(ICoreClientAPI api)
        {
            api.RegisterVtmlTagConverter(TagName, (capi, token, fontStack, didClickLink) => new FoldComponent(capi, token, fontStack.Peek()));
            api.RegisterVtmlTagConverter(IfTagName, (capi, token, fontStack, didClickLink) =>
            {
                token.Attributes.TryGetValue("mod", out string mod);
                bool enabled = !string.IsNullOrEmpty(mod) && capi.ModLoader.IsModEnabled(mod);
                return new FoldComponent(capi, token, fontStack.Peek(), headerless: true, show: enabled);
            });
        }

        public FoldComponent(ICoreClientAPI capi, VtmlTagToken token, CairoFont baseFont, bool headerless = false, bool show = true) : base(capi)
        {
            this.capi = capi;
            this.headerless = headerless;
            font = baseFont;
            // Same size as the text, bold, in the section-heading colour.
            headFont = baseFont.Clone().WithWeight(FontWeight.Bold);
            headFont.Color = new double[] { 0x60 / 255.0, 0x82 / 255.0, 0xB6 / 255.0, 1 };

            token.Attributes.TryGetValue("title", out title);
            title ??= "";
            token.Attributes.TryGetValue("heading", out string heading);
            headingStyle = heading == "true";
            if (headingStyle) headFont = CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold);
            token.Attributes.TryGetValue("icon", out string icon);
            if (!string.IsNullOrEmpty(icon))
            {
                var loc = new AssetLocation(icon);
                CollectibleObject coll = (CollectibleObject)capi.World.GetBlock(loc) ?? capi.World.GetItem(loc);
                if (coll != null) iconSlot = new DummySlot(new ItemStack(coll));
            }
            token.Attributes.TryGetValue("open", out string openAttr);
            innerVtml = show ? ToVtml(token) : "";
            stateKey = title + "|" + innerVtml.GetHashCode();
            if (headerless) open = show;
            else if (!openState.TryGetValue(stateKey, out open)) open = openAttr == "true";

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
            if (inner != null && Math.Abs(innerWidth - width) < 0.5)
            {
                // A recompose keeps the components, so lay the inner ones out again: a fold inside may have toggled.
                inner.CalcHeightAndPositions();
                inner.Bounds.CalcWorldBounds();
                return;
            }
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
            gapTop = headerless ? 0 : GuiElement.scaled(GapTopUnscaled);
            headH = headerless ? 0 : capi.Gui.Text.GetLineHeight(headFont);
            if (headerless && innerVtml.Length == 0)
            {
                // Hidden conditional text takes no room at all.
                BoundsPerLine[0] = new LineRectangled(fp.X1, lineY, 0, 0);
                UnscaledMarginTop = 0;
                nextOffsetX = offsetX;
                return EnumCalcBoundsResult.Continue;
            }

            bool startBelow = offsetX > 0;
            double y = lineY + (startBelow ? currentLineHeight : 0);
            UnscaledMarginTop = 4 + (startBelow ? currentLineHeight / RuntimeEnv.GUIScale : 0);
            if (headingStyle)
            {
                // Move up over the empty heading line (and the 2 px gap) the handbook put above us.
                UnscaledMarginTop -= (capi.Gui.Text.GetLineHeight(headFont) + GuiElement.scaled(2)) / RuntimeEnv.GUIScale;
            }

            innerX = fp.X1;
            innerY = y + gapTop + headH + (headerless ? 0 : GuiElement.scaled(GapInnerUnscaled));
            innerH = 0;
            if (open)
            {
                EnsureInner(width);
                innerH = inner.Bounds.OuterHeight;
            }

            headRect = new LineRectangled(fp.X1, y + gapTop, headerless ? 0 : width, headH);
            if (!headerless)
            {
                titleX = (headingStyle ? 0 : headFont.GetTextExtents("► ").XAdvance) + (iconSlot != null ? headH + GuiElement.scaled(4) : 0);
                titleW = headFont.GetTextExtents(title).XAdvance;
            }
            double total = headerless ? innerH : gapTop + headH + (open ? GuiElement.scaled(GapInnerUnscaled) + innerH + GuiElement.scaled(GapBottomUnscaled) : 0);
            BoundsPerLine[0] = new LineRectangled(fp.X1, y, width, total);

            nextOffsetX = 0;
            return EnumCalcBoundsResult.Nextline;
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            if (!headerless)
            {
                headFont.SetupContext(ctx);
                if (!headingStyle) capi.Gui.Text.DrawTextLine(ctx, headFont, open ? "▼ " : "► ", headRect.X, headRect.Y);
                capi.Gui.Text.DrawTextLine(ctx, headFont, title, headRect.X + titleX, headRect.Y);
                // Underline: the title is clickable.
                double uy = Math.Round(headRect.Y + headFont.GetFontExtents().Ascent + GuiElement.scaled(1.5));
                ctx.LineWidth = GuiElement.scaled(1);
                ctx.MoveTo(headRect.X + titleX, uy);
                ctx.LineTo(headRect.X + titleX + titleW, uy);
                ctx.Stroke();
            }

            if (!open || inner == null) return;
            ctx.Save();
            ctx.Translate(innerX, innerY);
            foreach (var comp in inner.Components) comp.ComposeElements(ctx, surface);
            ctx.Restore();
        }

        public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
        {
            hover = headRect.PointInside(capi.Input.MouseX - renderX, capi.Input.MouseY - renderY);
            if (!headerless && iconSlot != null)
            {
                double x = renderX + headRect.X + (headingStyle ? 0 : headFont.GetTextExtents("► ").XAdvance);
                capi.Render.RenderItemstackToGui(iconSlot, x + headH / 2, renderY + headRect.Y + headH / 2, 100, (float)headH, ColorUtil.WhiteArgb, true, false, false);
            }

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
            foreach (var comp in inner.Components) { comp.OnMouseDown(e); if (e.Handled) break; }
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
            // A click inside may recompose the whole page (a nested fold toggles), so stop at the first taker.
            foreach (var comp in inner.Components) { comp.OnMouseUp(e); if (e.Handled) break; }
            if (e.Handled) args.Handled = true;
        }

        /// <summary>For the index: open this fold if needed and return the rectangles of the found
        /// words in the first inner text holding one of them, in the enclosing richtext's coordinates.</summary>
        public List<LineRectangled> FindText(string[] find, double offX, double offY)
        {
            if (inner == null && (!open || innerVtml.Length == 0))
            {
                // Closed: look inside a throwaway layout first, so we only open folds that hold a hit.
                if (!ContainsText(find)) return null;
                Toggle(silent: true);
            }
            if (inner == null) return null;
            return HandbookIndexDialog.FindIn(inner.Components, find, offX + innerX, offY + innerY);
        }

        bool ContainsText(string[] find)
        {
            var probe = VtmlUtil.Richtextify(capi, innerVtml, font);
            bool hit = probe.Any(c => (c is RichTextComponent rc && HandbookIndexDialog.Matches(rc.DisplayText, find)) || (c is FoldComponent f && f.ContainsText(find)));
            foreach (var c in probe) c.Dispose();
            return hit;
        }

        void Toggle(bool silent = false)
        {
            open = !open;
            openState[stateKey] = open;
            if (!silent) capi.Gui.PlaySound("menubutton_press");

            // Find the richtext we live in (possibly inside other folds) and let it lay the page out again.
            foreach (GuiDialog dialog in capi.Gui.OpenedGuis)
            {
                foreach (GuiComposer composer in dialog.Composers.Values)
                {
                    GuiElementRichtext richtext;
                    try { richtext = composer.GetRichtext("richtext"); } catch { continue; }
                    if (richtext == null) continue;
                    RichTextComponentBase[] siblings = FindSiblings(richtext.Components, this, 0, out double oldY);
                    if (siblings == null) continue;

                    // One open at a time per level: opening this one closes its neighbours.
                    bool closedOther = false;
                    if (open)
                    {
                        foreach (var c in siblings)
                        {
                            if (c is FoldComponent f && f != this && !f.headerless && f.open) { f.open = false; openState[f.stateKey] = false; closedOther = true; }
                        }
                    }

                    GuiElementScrollbar scrollbar = null;
                    try { scrollbar = composer.GetScrollbar("scrollbar"); } catch { }

                    richtext.RecomposeText();
                    float total = (float)richtext.Bounds.fixedHeight;
                    scrollbar?.SetHeights(HandbookVisibleHeight, total);

                    // A neighbour closed, so the page shifted under the mouse: show this section from its
                    // header at the top of the window, as far as the page can scroll.
                    if (scrollbar != null && closedOther && FindHeaderY(richtext.Components, stateKey, 0, out double newY))
                    {
                        float max = Math.Max(0, total - HandbookVisibleHeight);
                        float target = (float)(newY / RuntimeEnv.GUIScale) - 2;
                        scrollbar.CurrentYPosition = Math.Clamp(target, 0, max);
                        scrollbar.TriggerChanged();
                    }
                    return;
                }
            }
        }

        /// <summary>The component list that holds the fold, and the fold's header Y in the richtext's coordinates.</summary>
        static RichTextComponentBase[] FindSiblings(RichTextComponentBase[] comps, FoldComponent fold, double offY, out double y)
        {
            y = 0;
            foreach (var c in comps)
            {
                if (c == fold) { y = offY + fold.BoundsPerLine[0].Y + fold.gapTop; return comps; }
                if (c is FoldComponent f && f.inner != null)
                {
                    var r = FindSiblings(f.inner.Components, fold, offY + f.innerY, out y);
                    if (r != null) return r;
                }
            }
            return null;
        }

        /// <summary>Header Y of the fold with this state key after a recompose, which creates new components.</summary>
        static bool FindHeaderY(RichTextComponentBase[] comps, string key, double offY, out double y)
        {
            y = 0;
            foreach (var c in comps)
            {
                if (c is not FoldComponent f) continue;
                if (f.stateKey == key) { y = offY + f.BoundsPerLine[0].Y + f.gapTop; return true; }
                if (f.inner != null && FindHeaderY(f.inner.Components, key, offY + f.innerY, out y)) return true;
            }
            return false;
        }

        public override void Dispose()
        {
            base.Dispose();
            inner?.Dispose(); inner = null;
        }
    }
}
