using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SignalsLink.src.signals.handbook
{
    /// <summary>
    /// Full-text search over the handbook texts of the SignalsLink mods, opened from the
    /// <sl-index/> tag or with a hotkey. A result opens the page in the handbook, scrolls to
    /// the hit (opening a fold when needed) and highlights the found words for a moment.
    /// </summary>
    public class HandbookIndexDialog : GuiDialog
    {
        public const string TagName = "sl-index";
        public const string HotkeyCode = "signalslinkindex";
        const int MaxResults = 25;
        const long HighlightMs = 2500;
        const double ListWidth = 400, ListHeight = 440;
        static readonly string[] Domains = { "signalslink", "signalslinkytt", "signalslinkep", "signalsmachines", "signalstubes" };
        internal static readonly Vec4f HighlightColor = new Vec4f(1f, 0.75f, 0.25f, 0.35f);

        internal class Entry
        {
            public string PageCode, Title, Text, NormTitle, NormText;
        }

        readonly List<Entry> entries = new List<Entry>();
        List<Entry> results = new List<Entry>();
        string[] words = Array.Empty<string>();
        bool indexed, composing;

        GuiElementRichtext highlightIn;
        List<LineRectangled> highlightRects;
        long highlightUntil;
        LoadedTexture whiteTex;

        public override string ToggleKeyCombinationCode => HotkeyCode;
        public override double DrawOrder => 0.2;

        public HandbookIndexDialog(ICoreClientAPI capi) : base(capi) { }

        public static void Register(ICoreClientAPI api)
        {
            var dialog = new HandbookIndexDialog(api);
            api.RegisterVtmlTagConverter(TagName, (capi, token, fontStack, didClickLink) =>
                new LinkTextComponent(capi, Lang.Get("signalslink:index-link"), fontStack.Peek(), link => dialog.TryOpen()));

            api.Input.RegisterHotKey(HotkeyCode, Lang.Get("signalslink:index-hotkey"), GlKeys.H, HotkeyType.HelpAndOverlays, shiftPressed: true);
            api.Input.SetHotKeyHandler(HotkeyCode, key => dialog.Toggle());

            // Diagnostics for the hotkey: what else sits on the same key.
            foreach (var hk in api.Input.HotKeys.Values)
            {
                if (hk.CurrentMapping?.KeyCode == (int)GlKeys.H)
                    api.Logger.Notification("SignalsLink index: hotkey {0} = {1} (handler {2})", hk.Code, hk.CurrentMapping, hk.Handler != null);
            }
        }

        public override void OnKeyDown(KeyEvent args)
        {
            // The search field has focus and would swallow the toggle key: check it first.
            HotKey hk = capi.Input.GetHotKeyByCode(HotkeyCode);
            if (hk != null && hk.DidPress(args, capi.World, capi.World.Player, true))
            {
                args.Handled = true;
                TryClose();
                return;
            }
            base.OnKeyDown(args);
        }

        public bool Toggle()
        {
            // Always report the key as handled: an exception here would otherwise fall back to vanilla's H.
            capi.Logger.Notification("SignalsLink index: hotkey pressed, opened={0}", IsOpened());
            try { if (IsOpened()) TryClose(); else TryOpen(); }
            catch (Exception e) { capi.Logger.Error("SignalsLink index: " + e); }
            return true;
        }

        #region Index

        void BuildIndex()
        {
            if (indexed) return;
            indexed = true;

            foreach (var pair in capi.Assets.GetMany<GuiHandbookTextPage>(capi.Logger, "config/handbook"))
            {
                GuiHandbookTextPage page = pair.Value;
                if (page.pageCode == null || !InOurDomains(page.pageCode)) continue;
                Add(page.pageCode, Lang.Get(page.Title), Lang.Get(page.Text));
            }

            var seen = new HashSet<string>();
            foreach (CollectibleObject coll in capi.World.Collectibles)
            {
                var sections = coll.Attributes?["handbook"]?["extraSections"];
                if (sections == null || !sections.Exists) continue;
                ExtraHandbookSection[] list;
                try { list = sections.AsObject<ExtraHandbookSection[]>(); } catch { continue; }
                if (list == null) continue;

                List<ItemStack> stacks = null;
                foreach (var section in list)
                {
                    if (section?.Text == null || !InOurDomains(section.Text) || !seen.Add(section.Text)) continue;
                    stacks ??= coll.GetHandBookStacks(capi);
                    if (stacks == null || stacks.Count == 0) break;
                    ItemStack stack = stacks[0];
                    Add(GuiHandbookItemStackPage.PageCodeForStack(stack), stack.GetName(), Lang.Get(section.Text));
                }
            }
        }

        static bool InOurDomains(string key)
        {
            int i = key.IndexOf(':');
            return i > 0 && Array.IndexOf(Domains, key.Substring(0, i)) >= 0;
        }

        void Add(string pageCode, string title, string vtml)
        {
            string text = Plain(vtml);
            entries.Add(new Entry { PageCode = pageCode, Title = title, Text = text, NormTitle = Norm(title), NormText = Norm(text) });
        }

        static string Plain(string vtml)
        {
            string t = Regex.Replace(vtml, @"<br\s*/?>", "\n");
            t = Regex.Replace(t, @"<[^>]+>", "");
            t = t.Replace("&gt;", ">").Replace("&lt;", "<").Replace("&amp;", "&");
            return Regex.Replace(t, @"[ \t]+", " ").Trim();
        }

        /// <summary>Lower case without diacritics.</summary>
        internal static string Norm(string s) => Norm(s, out _);

        /// <summary>Lower case without diacritics; map[i] is the index in s of normalized char i.</summary>
        internal static string Norm(string s, out int[] map)
        {
            var sb = new StringBuilder(s.Length);
            var m = new List<int>(s.Length);
            string lower = s.ToLowerInvariant();
            for (int i = 0; i < lower.Length; i++)
            {
                foreach (char c in lower[i].ToString().Normalize(NormalizationForm.FormD))
                {
                    if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                    sb.Append(c); m.Add(i);
                }
            }
            map = m.ToArray();
            return sb.ToString();
        }

        /// <summary>Character ranges (start, length) in text where one of the words occurs.</summary>
        internal static List<(int start, int len)> Occurrences(string text, string[] find)
        {
            var list = new List<(int, int)>();
            if (string.IsNullOrEmpty(text)) return list;
            string n = Norm(text, out int[] map);
            foreach (string w in find)
            {
                int p = 0;
                while (w.Length > 0 && (p = n.IndexOf(w, p, StringComparison.Ordinal)) >= 0)
                {
                    int s = map[p], e = map[p + w.Length - 1] + 1;
                    list.Add((s, e - s));
                    p += w.Length;
                }
            }
            list.Sort();
            return list;
        }

        void Search(string query)
        {
            words = Norm(query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            results.Clear();
            if (words.Length == 0) return;

            var scored = new List<(Entry e, int score)>();
            foreach (Entry e in entries)
            {
                bool all = true; int score = 0;
                foreach (string w in words)
                {
                    bool inTitle = e.NormTitle.Contains(w);
                    bool inText = e.NormText.Contains(w);
                    if (!inTitle && !inText) { all = false; break; }
                    if (inTitle) score += 2;
                }
                if (all) scored.Add((e, score));
            }
            results = scored.OrderByDescending(s => s.score).ThenBy(s => s.e.Title).Take(MaxResults).Select(s => s.e).ToList();
        }

        string Snippet(Entry e)
        {
            int pos = -1;
            foreach (string w in words)
            {
                int p = e.NormText.IndexOf(w, StringComparison.Ordinal);
                if (p >= 0 && (pos < 0 || p < pos)) pos = p;
            }
            if (pos < 0) return "";
            int start = Math.Max(0, pos - 50);
            int end = Math.Min(e.Text.Length, pos + 90);
            string s = e.Text.Substring(start, end - start).Replace("\n", " ");
            return (start > 0 ? "…" : "") + s + (end < e.Text.Length ? "…" : "");
        }

        #endregion

        #region GUI

        public override void OnGuiOpened()
        {
            BuildIndex();
            Compose();
            base.OnGuiOpened();
            var input = SingleComposer.GetTextInput("search");
            SingleComposer.FocusElement(input.TabIndex);
        }

        void Compose()
        {
            ElementBounds dialogBounds = DialogBounds();
            ElementBounds bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;

            ElementBounds inputBounds = ElementBounds.Fixed(0, 40, ListWidth, 30);
            ElementBounds clipBounds = ElementBounds.Fixed(0, 80, ListWidth, ListHeight);
            ElementBounds listBounds = ElementBounds.Fixed(0, 0, ListWidth - 10, ListHeight);
            ElementBounds scrollBounds = clipBounds.RightCopy().WithFixedWidth(20);

            composing = true;
            SingleComposer = capi.Gui.CreateCompo("signalslink-index", dialogBounds)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar(Lang.Get("signalslink:index-title"), () => TryClose())
                .BeginChildElements(bg)
                    .AddTextInput(inputBounds, OnQueryChanged, CairoFont.WhiteSmallishText(), "search")
                    .BeginClip(clipBounds)
                        .AddInteractiveElement(new ResultListElement(capi, listBounds, OnResultClicked), "results")
                    .EndClip()
                    .AddVerticalScrollbar(OnScroll, scrollBounds, "scrollbar")
                .EndChildElements()
                .Compose();
            composing = false;

            SingleComposer.GetTextInput("search").SetPlaceHolderText(Lang.Get("signalslink:index-hint"));
            ShowResults();
        }

        ElementBounds DialogBounds()
        {
            GuiDialogHandbook handbook = Handbook();
            GuiComposer hbComposer = handbook?.Composers.Values.FirstOrDefault();
            if (handbook != null && handbook.IsOpened() && hbComposer != null)
            {
                ElementBounds b = hbComposer.Bounds;
                double x = (b.absX + b.OuterWidth + GuiElement.scaled(10)) / RuntimeEnv.GUIScale;
                double y = b.absY / RuntimeEnv.GUIScale;
                return ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.None).WithFixedPosition(x, y);
            }
            return ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle).WithFixedAlignmentOffset(-GuiStyle.DialogToScreenPadding, 0);
        }

        void OnQueryChanged(string text)
        {
            // The text input fires this while the composer is still being built.
            if (composing || SingleComposer == null) return;
            Search(text);
            ShowResults();
        }

        void ShowResults()
        {
            var list = (ResultListElement)SingleComposer.GetElement("results");
            string empty = words.Length > 0 && results.Count == 0 ? Lang.Get("signalslink:index-none") : null;
            list.SetItems(results.Select(e => (e.Title, Snippet(e))).ToList(), words, empty);
            SingleComposer.GetScrollbar("scrollbar").SetHeights((float)ListHeight, (float)list.Bounds.fixedHeight);
        }

        void OnScroll(float value)
        {
            GuiElement list = SingleComposer.GetElement("results");
            list.Bounds.fixedY = -value;
            list.Bounds.CalcWorldBounds();
        }

        void OnResultClicked(int i)
        {
            if (i >= 0 && i < results.Count) OpenResult(results[i]);
        }

        #endregion

        #region Open, scroll, highlight

        GuiDialogHandbook Handbook() => capi.Gui.LoadedGuis.OfType<GuiDialogHandbook>().FirstOrDefault();

        void OpenResult(Entry e)
        {
            GuiDialogHandbook handbook = Handbook();
            if (handbook == null) return;
            bool wasClosed = !handbook.IsOpened();
            if (wasClosed) handbook.TryOpen();
            handbook.OpenDetailPageFor(e.PageCode);
            string[] find = words;
            // The page composes on open; locate the hit once that is done.
            capi.Event.EnqueueMainThreadTask(() =>
            {
                if (wasClosed) MoveNextToHandbook();
                Locate(handbook, find);
            }, "signalslink-index");
        }

        /// <summary>The handbook opened after us: rebuild our window beside it, keeping the query.</summary>
        void MoveNextToHandbook()
        {
            string query = SingleComposer?.GetTextInput("search")?.GetText() ?? "";
            Compose();
            var input = SingleComposer.GetTextInput("search");
            input.SetValue(query);
            Search(query);
            ShowResults();
            SingleComposer.FocusElement(input.TabIndex);
        }

        void Locate(GuiDialogHandbook handbook, string[] find)
        {
            foreach (GuiComposer composer in handbook.Composers.Values)
            {
                GuiElementRichtext rt;
                try { rt = composer.GetRichtext("richtext"); } catch { continue; }
                if (rt == null) continue;

                List<LineRectangled> hits = FindIn(rt.Components, find, 0, 0);
                if (hits == null) return;

                GuiElementScrollbar scrollbar = null;
                try { scrollbar = composer.GetScrollbar("scrollbar"); } catch { }
                if (scrollbar != null)
                {
                    scrollbar.CurrentYPosition = (float)Math.Max(0, hits[0].Y / RuntimeEnv.GUIScale - 30);
                    scrollbar.TriggerChanged();
                }
                highlightIn = rt;
                highlightRects = hits;
                highlightUntil = capi.ElapsedMilliseconds + HighlightMs;
                return;
            }
        }

        internal static bool Matches(string text, string[] find)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string n = Norm(text);
            foreach (string w in find) if (n.Contains(w)) return true;
            return false;
        }

        /// <summary>
        /// Rectangles of the found words in the first component whose text holds one of them,
        /// in the richtext's coordinates; folds are opened and searched inside. Null when nothing matches.
        /// </summary>
        internal static List<LineRectangled> FindIn(RichTextComponentBase[] comps, string[] find, double offX, double offY)
        {
            foreach (var comp in comps)
            {
                if (comp is RichTextComponent rc && Matches(rc.DisplayText, find))
                {
                    var rects = WordRects(rc, find, offX, offY);
                    if (rects.Count > 0) return rects;
                }
                if (comp is FoldComponent fold)
                {
                    var hit = fold.FindText(find, offX, offY);
                    if (hit != null) return hit;
                }
            }
            return null;
        }

        /// <summary>Rectangles of the words inside the component's lines; the first line when the words straddle a break.</summary>
        static List<LineRectangled> WordRects(RichTextComponent rc, string[] find, double offX, double offY)
        {
            var rects = new List<LineRectangled>();
            if (rc.Lines == null) return rects;
            foreach (TextLine line in rc.Lines)
            {
                if (line?.Text == null) continue;
                foreach (var (start, len) in Occurrences(line.Text, find))
                {
                    double x0 = rc.Font.GetTextExtents(line.Text.Substring(0, start)).XAdvance;
                    double w = rc.Font.GetTextExtents(line.Text.Substring(start, len)).XAdvance;
                    rects.Add(new LineRectangled(offX + line.Bounds.X + x0, offY + line.Bounds.Y, w, line.Bounds.Height));
                }
            }
            if (rects.Count == 0 && rc.BoundsPerLine.Length > 0)
            {
                var b = rc.BoundsPerLine[0];
                rects.Add(new LineRectangled(offX + b.X, offY + b.Y, b.Width, b.Height));
            }
            return rects;
        }

        public override void OnRenderGUI(float deltaTime)
        {
            base.OnRenderGUI(deltaTime);
            if (highlightIn == null) return;
            if (capi.ElapsedMilliseconds > highlightUntil) { highlightIn = null; return; }

            whiteTex ??= WhiteTexture(capi);
            ElementBounds clip = highlightIn.Bounds.ParentBounds;
            float pulse = 0.3f + 0.2f * (float)Math.Sin(capi.ElapsedMilliseconds / 120.0);
            var color = new Vec4f(HighlightColor.X, HighlightColor.Y, HighlightColor.Z, pulse);
            foreach (var r in highlightRects)
            {
                double x = highlightIn.Bounds.renderX + r.X - 2, y = highlightIn.Bounds.renderY + r.Y - 1;
                double w = r.Width + 4, h = r.Height + 2;
                if (clip != null)
                {
                    // Keep the glow inside the handbook's text area.
                    double cx = clip.renderX, cy = clip.renderY, cr = cx + clip.OuterWidth, cb = cy + clip.OuterHeight;
                    double x2 = Math.Min(x + w, cr), y2 = Math.Min(y + h, cb);
                    x = Math.Max(x, cx); y = Math.Max(y, cy);
                    w = x2 - x; h = y2 - y;
                    if (w <= 0 || h <= 0) continue;
                }
                capi.Render.Render2DTexturePremultipliedAlpha(whiteTex.TextureId, x, y, w, h, 60, color);
            }
        }

        internal static LoadedTexture WhiteTexture(ICoreClientAPI capi)
        {
            using var surface = new ImageSurface(Format.Argb32, 4, 4);
            using var ctx = new Context(surface);
            ctx.SetSourceRGBA(1, 1, 1, 1);
            ctx.Paint();
            var tex = new LoadedTexture(capi);
            capi.Gui.LoadOrUpdateCairoTexture(surface, false, ref tex);
            return tex;
        }

        #endregion

        public override void Dispose()
        {
            base.Dispose();
            whiteTex?.Dispose(); whiteTex = null;
        }
    }

    /// <summary>
    /// The result list of the index: each item (title + snippet) is one clickable box, the found
    /// words in the snippet are highlighted, the hovered item gets a backdrop.
    /// </summary>
    public class ResultListElement : GuiElement
    {
        readonly Action<int> onClick;
        readonly CairoFont titleFont = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);
        readonly CairoFont textFont = CairoFont.WhiteSmallText().WithColor(new[] { 0.85, 0.8, 0.73, 1.0 });
        readonly List<(double top, double bottom)> items = new List<(double, double)>();
        LoadedTexture texture, whiteTex;
        const double Pad = 6, Gap = 4;

        public ResultListElement(ICoreClientAPI capi, ElementBounds bounds, Action<int> onClick) : base(capi, bounds)
        {
            this.onClick = onClick;
            // The texture upload updates an existing LoadedTexture; it must not be null.
            texture = new LoadedTexture(capi);
        }

        public void SetItems(List<(string title, string snippet)> results, string[] words, string emptyText)
        {
            Bounds.CalcWorldBounds();
            items.Clear();
            double width = Bounds.InnerWidth, textWidth = width - 2 * scaled(Pad);
            var util = api.Gui.Text;
            var layout = new List<(TextLine[] title, TextLine[] text)>();
            double y = 0;
            foreach (var (title, snippet) in results)
            {
                double top = y;
                y += scaled(Pad);
                TextLine[] tl = util.Lineize(titleFont, title, textWidth);
                Shift(tl, scaled(Pad), y); y = Bottom(tl, y);
                TextLine[] sl = snippet.Length > 0 ? util.Lineize(textFont, snippet, textWidth) : Array.Empty<TextLine>();
                Shift(sl, scaled(Pad), y); y = Bottom(sl, y);
                y += scaled(Pad);
                items.Add((top, y));
                y += scaled(Gap);
                layout.Add((tl, sl));
            }
            TextLine[] empty = null;
            if (emptyText != null)
            {
                empty = util.Lineize(textFont, emptyText, textWidth);
                Shift(empty, scaled(Pad), scaled(Pad));
                y = Bottom(empty, scaled(Pad)) + scaled(Pad);
            }

            int h = (int)Math.Ceiling(Math.Max(y, 1));
            Bounds.fixedHeight = h / RuntimeEnv.GUIScale;
            Bounds.CalcWorldBounds();

            using var surface = new ImageSurface(Format.Argb32, (int)Math.Ceiling(Math.Max(width, 1)), h);
            using var ctx = new Context(surface);
            foreach (var (tl, sl) in layout)
            {
                foreach (TextLine line in sl)
                {
                    foreach (var (start, len) in HandbookIndexDialog.Occurrences(line.Text, words))
                    {
                        double x0 = textFont.GetTextExtents(line.Text.Substring(0, start)).XAdvance;
                        double w = textFont.GetTextExtents(line.Text.Substring(start, len)).XAdvance;
                        var c = HandbookIndexDialog.HighlightColor;
                        ctx.SetSourceRGBA(c.X, c.Y, c.Z, c.W);
                        ctx.Rectangle(line.Bounds.X + x0 - 1, line.Bounds.Y, w + 2, line.Bounds.Height);
                        ctx.Fill();
                    }
                }
                util.DrawMultilineText(ctx, titleFont, tl);
                util.DrawMultilineText(ctx, textFont, sl);
            }
            if (empty != null) util.DrawMultilineText(ctx, textFont, empty);
            generateTexture(surface, ref texture);
        }

        static void Shift(TextLine[] lines, double dx, double dy)
        {
            foreach (var l in lines) { l.Bounds.X += dx; l.Bounds.Y += dy; }
        }

        static double Bottom(TextLine[] lines, double y)
        {
            foreach (var l in lines) y = Math.Max(y, l.Bounds.Y + l.Bounds.Height);
            return y;
        }

        int ItemAt(int mouseX, int mouseY)
        {
            if (!IsPositionInside(mouseX, mouseY)) return -1;
            double y = mouseY - Bounds.absY;
            for (int i = 0; i < items.Count; i++) if (y >= items[i].top && y < items[i].bottom) return i;
            return -1;
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (texture.TextureId == 0) return;
            int hover = ItemAt(api.Input.MouseX, api.Input.MouseY);
            if (hover >= 0)
            {
                whiteTex ??= HandbookIndexDialog.WhiteTexture(api);
                var (top, bottom) = items[hover];
                api.Render.Render2DTexturePremultipliedAlpha(whiteTex.TextureId, Bounds.renderX, Bounds.renderY + top, Bounds.InnerWidth, bottom - top, 45, new Vec4f(1f, 1f, 1f, 0.08f));
            }
            api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, Bounds.renderX, Bounds.renderY, texture.Width, texture.Height);
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            base.OnMouseDownOnElement(api, args);
            int i = ItemAt(args.X, args.Y);
            if (i < 0) return;
            args.Handled = true;
            api.Gui.PlaySound("menubutton_press");
            onClick(i);
        }

        public override void Dispose()
        {
            base.Dispose();
            texture?.Dispose(); texture = null;
            whiteTex?.Dispose(); whiteTex = null;
        }
    }
}
