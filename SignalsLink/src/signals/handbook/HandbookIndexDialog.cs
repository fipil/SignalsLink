using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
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

        readonly List<HandbookSearch.Section> entries = new();
        List<HandbookSearch.Hit> results = new();
        string[] words = Array.Empty<string>();
        bool indexed, composing;
        int selected = -1;
        string currentQuery = "";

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

            // Vanilla reserves H for the handbook and Shift+H for selectionhandbook.
            api.Input.RegisterHotKey(HotkeyCode, Lang.Get("signalslink:index-hotkey"), GlKeys.I, HotkeyType.HelpAndOverlays, shiftPressed: true);
            api.Input.SetHotKeyHandler(HotkeyCode, key => dialog.ToggleIndex());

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

        bool ToggleIndex()
        {
            try
            {
                if (IsOpened()) TryClose();
                // The text event for the shortcut arrives after the search field has focus.
                else if (TryOpen()) ignoreNextKeyPress = true;
            }
            catch (Exception e) { capi.Logger.Error("SignalsLink index: " + e); }
            return true;
        }

        public override void OnKeyUp(KeyEvent args)
        {
            // A remapped shortcut might not produce a text event at all.
            if (args.KeyCode == capi.Input.GetHotKeyByCode(HotkeyCode)?.CurrentMapping?.KeyCode)
                ignoreNextKeyPress = false;
            base.OnKeyUp(args);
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
                    if (section?.Text == null || !InOurDomains(section.Text) || seen.Contains(section.Text)) continue;
                    stacks ??= coll.GetHandBookStacks(capi);
                    if (stacks == null || stacks.Count == 0) break;
                    seen.Add(section.Text);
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
            entries.AddRange(HandbookSearch.Parse(pageCode, title, VtmlParser.Tokenize(capi.Logger, vtml),
                mod => capi.ModLoader.IsModEnabled(mod)));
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
                if (char.IsAscii(lower[i]) || char.IsSurrogate(lower[i]))
                {
                    sb.Append(lower[i]); m.Add(i);
                    continue;
                }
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
            words = Norm(query ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
            results = HandbookSearch.Search(entries, words).OrderByDescending(h => h.Score)
                .ThenBy(h => h.Section.Title).Take(MaxResults).ToList();
        }

        #endregion

        #region GUI

        public override void OnGuiOpened()
        {
            selected = -1;
            currentQuery = "";
            Search(currentQuery);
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
            if (composing || SingleComposer == null || text == currentQuery) return;
            currentQuery = text;
            selected = -1;
            Search(text);
            ShowResults();
        }

        void ShowResults()
        {
            var list = (ResultListElement)SingleComposer.GetElement("results");
            string empty = words.Length > 0 && results.Count == 0 ? Lang.Get("signalslink:index-none") : null;
            list.Selected = selected;
            list.SetItems(results.Select(e => (e.Section.Title, e.Snippet())).ToList(), words, empty);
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
            if (i < 0 || i >= results.Count) return;
            selected = i;
            ShowResults();
            OpenResult(results[i]);
        }

        #endregion

        #region Open, scroll, highlight

        GuiDialogHandbook Handbook() => capi.Gui.LoadedGuis.OfType<GuiDialogSurvivalHandbook>().FirstOrDefault();

        GuiDialogHandbook pendingHandbook;
        HandbookSearch.Hit pendingHit;
        bool waitForRender, moveIndex;

        void OpenResult(HandbookSearch.Hit hit)
        {
            GuiDialogHandbook handbook = Handbook();
            pendingHit = null;
            highlightIn = null;
            moveIndex = handbook == null || !handbook.IsOpened();
            if (moveIndex && capi.LinkProtocols.TryGetValue("handbook", out var openLink))
            {
                // Before its first TryOpen the survival handbook may not be in LoadedGuis.
                // The game's protocol owns the dialog and opens the requested page itself.
                var link = new LinkTextComponent(capi, hit.Section.Title, CairoFont.WhiteSmallText(), null);
                link.SetHref("handbook://" + hit.Section.PageCode);
                try { openLink(link); }
                finally { link.Dispose(); }
                handbook = Handbook();
                if (handbook == null || !handbook.IsOpened())
                {
                    capi.Logger.Warning("SignalsLink index: handbook did not open for {0}", hit.Section.PageCode);
                    return;
                }
            }
            else if (handbook == null || (moveIndex && !handbook.TryOpen()) || !handbook.OpenDetailPageFor(hit.Section.PageCode))
            {
                capi.Logger.Warning("SignalsLink index: cannot open page {0}", hit.Section.PageCode);
                return;
            }
            // Vintage Story assigns SingleComposer in the handbook's OnRenderGUI.
            // Wait one complete frame even if the previous page was also a detail view.
            pendingHandbook = handbook;
            pendingHit = hit;
            waitForRender = true;
        }

        public override void OnGuiClosed()
        {
            pendingHit = null;
            highlightIn = null;
            ignoreNextKeyPress = false;
            base.OnGuiClosed();
        }

        /// <summary>The handbook opened after us: rebuild our window beside it, keeping the query.</summary>
        void MoveNextToHandbook()
        {
            double scroll = SingleComposer.GetScrollbar("scrollbar").CurrentYPosition;
            Compose();
            var input = SingleComposer.GetTextInput("search");
            input.SetValue(currentQuery);
            var scrollbar = SingleComposer.GetScrollbar("scrollbar");
            scrollbar.CurrentYPosition = (float)scroll;
            scrollbar.TriggerChanged();
            SingleComposer.FocusElement(input.TabIndex);
        }

        void Locate(GuiComposer page, HandbookSearch.Hit hit)
        {
            var rt = page?.GetRichtext("richtext");
            if (rt == null) return;
            var components = rt.Components;
            double x = 0, y = 0;
            LineRectangled target = null;
            foreach (string id in hit.Section.Path)
            {
                var fold = components.OfType<FoldComponent>().FirstOrDefault(f => !f.IsConditional && f.SectionId == id);
                if (fold == null) return;
                fold.OpenForSearch();
                target = fold.Heading(x, y);
                x += fold.InnerX;
                y += fold.InnerY;
                components = fold.Children;
                if (components == null) return;
            }

            if (hit.Position >= 0)
                target = FindWord(Rows(components, x, y).ToList(), hit) ?? target;

            var scrollbar = page.GetScrollbar("scrollbar");
            if (scrollbar != null)
            {
                double max = Math.Max(0, rt.Bounds.fixedHeight - FoldComponent.HandbookVisibleHeight);
                scrollbar.CurrentYPosition = (float)Math.Clamp((target?.Y ?? 0) / RuntimeEnv.GUIScale - 30, 0, max);
                scrollbar.TriggerChanged();
            }
            if (target == null) return;
            highlightIn = rt;
            highlightRects = [target];
            highlightUntil = capi.ElapsedMilliseconds + HighlightMs;
        }

        static IEnumerable<HandbookSearch.Row> Rows(RichTextComponentBase[] components, double x, double y)
        {
            foreach (var component in components)
            {
                if (component is RichTextComponent rc && rc.Lines != null)
                {
                    foreach (var line in rc.Lines)
                        if (!string.IsNullOrEmpty(line?.Text))
                            yield return new(line.Text, rc.Font, x + line.Bounds.X, y + line.Bounds.Y, line.Bounds.Height);
                }
                else if (component is ExampleComponent example)
                {
                    var b = example.BoundsPerLine[0];
                    yield return new(example.Label, example.Font, x + b.X + example.TextOffset, y + b.Y, b.Height);
                }
                else if (component is CodeBlockComponent code)
                {
                    foreach (var row in code.SearchRows(x, y)) yield return row;
                }
                else if (component is FoldComponent { IsConditional: true, Children: { } inner } f)
                {
                    foreach (var row in Rows(inner, x + f.InnerX, y + f.InnerY)) yield return row;
                }
            }
        }

        static LineRectangled FindWord(List<HandbookSearch.Row> rows, HandbookSearch.Hit hit)
        {
            string[] lines = rows.Select(r => HandbookSearch.Compact(r.Text)).ToArray();
            int pos = HandbookSearch.Locate(hit, string.Concat(lines));
            if (pos < 0) return null;
            for (int i = 0; i < rows.Count; i++)
            {
                if (pos >= lines[i].Length) { pos -= lines[i].Length; continue; }
                var row = rows[i];
                string text = Norm(row.Text, out var map);
                int[] chars = Enumerable.Range(0, text.Length).Where(j => !char.IsWhiteSpace(text[j])).ToArray();
                int start = map[chars[pos]];
                int end = map[chars[Math.Min(chars.Length, pos + hit.Word.Length) - 1]] + 1;
                double left = row.Font.GetTextExtents(row.Text[..start]).XAdvance;
                double width = row.Font.GetTextExtents(row.Text[start..end]).XAdvance;
                return new(row.X + left, row.Y, width, row.Height);
            }
            return null;
        }

        public override void OnRenderGUI(float deltaTime)
        {
            if (pendingHit != null)
            {
                if (waitForRender) waitForRender = false;
                else
                {
                    var hit = pendingHit;
                    pendingHit = null;
                    if (pendingHandbook.IsOpened())
                    {
                        if (moveIndex) MoveNextToHandbook();
                        Locate(pendingHandbook.SingleComposer, hit);
                    }
                }
            }
            base.OnRenderGUI(deltaTime);
            if (highlightIn == null) return;
            if (capi.ElapsedMilliseconds > highlightUntil) { highlightIn = null; return; }

            whiteTex ??= SolidTexture(capi, 1, 1, 1);
            ElementBounds clip = highlightIn.Bounds.ParentBounds;
            // The marker is drawn over the page. Leave the glyphs and their background untouched.
            float pulse = 0.78f + 0.22f * (float)Math.Sin(capi.ElapsedMilliseconds / 120.0);
            var color = new Vec4f(pulse, 0.75f * pulse, 0.25f * pulse, pulse);
            double edge = Math.Max(1, Math.Round(RuntimeEnv.GUIScale));
            foreach (var r in highlightRects)
            {
                double x = highlightIn.Bounds.renderX + r.X - 2 * edge;
                double y = highlightIn.Bounds.renderY + r.Y - edge;
                double w = r.Width + 4 * edge, h = r.Height + 3 * edge;
                DrawEdge(x, y, w, edge);
                DrawEdge(x, y + h - 2 * edge, w, 2 * edge);
                DrawEdge(x, y + edge, edge, r.Height);
                DrawEdge(x + w - edge, y + edge, edge, r.Height);
            }

            void DrawEdge(double x, double y, double w, double h)
            {
                if (clip != null)
                {
                    // Keep the marker inside the handbook's text area.
                    double cx = clip.renderX, cy = clip.renderY, cr = cx + clip.OuterWidth, cb = cy + clip.OuterHeight;
                    double x2 = Math.Min(x + w, cr), y2 = Math.Min(y + h, cb);
                    x = Math.Max(x, cx); y = Math.Max(y, cy);
                    w = x2 - x; h = y2 - y;
                    if (w <= 0 || h <= 0) return;
                }
                capi.Render.Render2DTexturePremultipliedAlpha(whiteTex.TextureId, x, y, w, h, 60, color);
            }
        }

        internal static LoadedTexture SolidTexture(ICoreClientAPI capi, double red, double green, double blue)
        {
            using var surface = new ImageSurface(Format.Argb32, 4, 4);
            using var ctx = new Context(surface);
            ctx.SetSourceRGB(red, green, blue);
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
        internal int Selected { get; set; } = -1;
        readonly Action<int> onClick;
        readonly CairoFont titleFont = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);
        readonly CairoFont textFont = CairoFont.WhiteSmallText();
        readonly List<(double top, double bottom)> items = new List<(double, double)>();
        LoadedTexture texture, hoverTex;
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
            // Bake selection into the same texture as the text, including after moving the dialog.
            if (Selected >= 0 && Selected < items.Count)
            {
                var (top, bottom) = items[Selected];
                ctx.SetSourceRGBA(0.95, 0.63, 0.14, 0.32);
                ctx.Rectangle(0, top, width, bottom - top);
                ctx.Fill();
                ctx.SetSourceRGBA(1, 0.78, 0.28, 1);
                ctx.Rectangle(0, top, scaled(3), bottom - top);
                ctx.Fill();
            }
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

        internal static int RowAt(IReadOnlyList<(double top, double bottom)> rows, double y)
        {
            for (int i = 0; i < rows.Count; i++)
                if (y >= rows[i].top && y < rows[i].bottom) return i;
            return -1;
        }

        int ItemAt(int mouseX, int mouseY)
        {
            var clip = InsideClipBounds;
            if (clip != null && (mouseX < clip.renderX || mouseX >= clip.renderX + clip.OuterWidth ||
                mouseY < clip.renderY || mouseY >= clip.renderY + clip.OuterHeight)) return -1;
            if (mouseX < Bounds.renderX || mouseX >= Bounds.renderX + Bounds.InnerWidth) return -1;
            return RowAt(items, mouseY - Bounds.renderY);
        }

        public override bool IsPositionInside(int x, int y) => ItemAt(x, y) >= 0;

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (texture.TextureId == 0) return;
            int hover = ItemAt(api.Input.MouseX, api.Input.MouseY);
            MouseOverCursor = hover >= 0 ? "linkselect" : null;
            if (hover >= 0 && hover != Selected) DrawHover(hover);
            api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, Bounds.renderX, Bounds.renderY, texture.Width, texture.Height);
        }

        void DrawHover(int index)
        {
            // Keep the tint in the background texture so the text pass stays white.
            hoverTex ??= HandbookIndexDialog.SolidTexture(api, 0.46, 0.31, 0.14);
            var (top, bottom) = items[index];
            api.Render.Render2DTexturePremultipliedAlpha(hoverTex.TextureId, Bounds.renderX, Bounds.renderY + top,
                Bounds.InnerWidth, bottom - top, 50);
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
            hoverTex?.Dispose(); hoverTex = null;
        }
    }
}
