using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace SignalsHandbook;

/// <summary>Projected board coordinates in a 500-unit canvas. Wires reference node indices,
/// with an optional parallel lane offset. Captions and pin descriptions come from VTML.</summary>
internal sealed class WiringComponent : RichTextComponentBase
{
    const double Width = 500;
    readonly ICoreClientAPI client;
    readonly CairoFont font;
    readonly List<Node> nodes = new();
    readonly List<Wire> wires = new();
    readonly string hint;
    readonly string[] axes;
    double scale, boardHeight;
    int tooltipNode = -1, pressed = -1;
    bool overLink;
    LoadedTexture tooltip;

    record Node(double X, double Y, ItemSlot Slot, string Label, string Tip);
    record Wire(Node From, Node To, int Lane, string Label, string Kind);

    internal static void Register(ICoreClientAPI api, string tagName) =>
        api.RegisterVtmlTagConverter(tagName, (capi, token, fonts, _) => new WiringComponent(capi, token, fonts.Peek()));

    WiringComponent(ICoreClientAPI api, VtmlTagToken token, CairoFont baseFont) : base(api)
    {
        client = api;
        font = baseFont.Clone().WithFontSize(16);
        Float = EnumFloat.None;
        MouseOverCursor = "linkselect";
        BoundsPerLine = [new LineRectangled(0, 0, 0, 0)];
        string[] Parts(string key) => (token.Attributes.GetValueOrDefault(key) ?? "").Split('|');
        hint = token.Attributes.GetValueOrDefault("hint") ?? "";
        axes = Parts("axes");
        var codes = Parts("blocks");
        var labels = Parts("labels");
        var tips = Parts("tips");
        foreach (var point in Parts("points"))
        {
            int i = nodes.Count;
            var xy = point.Split(',');
            if (i >= codes.Length || i >= labels.Length || xy.Length != 2 ||
                !int.TryParse(xy[0], out int x) || !int.TryParse(xy[1], out int y)) break;
            var block = api.World.GetBlock(new AssetLocation(codes[i]));
            var slot = block == null ? null : new DummySlot(new ItemStack(block));
            if (codes[i] == "game:chest-east") slot?.Itemstack.Attributes.SetString("type", "normal-generic");
            nodes.Add(new Node(x, y, slot,
                labels[i], tips.ElementAtOrDefault(i) ?? ""));
            boardHeight = Math.Max(boardHeight, y + (axes.Length == 3 ? 100 : 56));
        }
        var values = Parts("values");
        int index = 0;
        foreach (var route in Parts("wires"))
        {
            string label = values.ElementAtOrDefault(index++) ?? "";
            var parts = route.Split(',');
            if (parts.Length < 2 || !int.TryParse(parts[0], out int a) || !int.TryParse(parts[1], out int b)
                || a < 0 || b < 0 || a >= nodes.Count || b >= nodes.Count || a == b) continue;
            int.TryParse(parts.ElementAtOrDefault(2), out int lane);
            wires.Add(new Wire(nodes[a], nodes[b], lane, label, parts.ElementAtOrDefault(3)));
        }
    }

    public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight,
        double offsetX, double lineY, out double nextOffsetX)
    {
        var path = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
        double above = offsetX > 0 ? currentLineHeight : 0;
        UnscaledMarginTop = 4 + above / RuntimeEnv.GUIScale;
        scale = Math.Min(GuiElement.scaled(1.2), (path.X2 - path.X1) / Width);
        double x = (path.X1 + path.X2 - Width * scale) / 2;
        BoundsPerLine[0] = new LineRectangled(x, lineY + above, Width * scale, (boardHeight + 48) * scale);
        nextOffsetX = 0;
        tooltipNode = pressed = -1;
        overLink = false;
        return EnumCalcBoundsResult.Nextline;
    }

    void Caption(Context ctx, string label, double x, double y, double available, double size = 16)
    {
        double w = font.GetTextExtents(label).XAdvance;
        double s = Math.Min(size / 16, available / Math.Max(1, w / RuntimeEnv.GUIScale)) / RuntimeEnv.GUIScale;
        ctx.Save();
        ctx.Translate(x, y);
        ctx.Scale(s, s);
        font.SetupContext(ctx);
        client.Gui.Text.DrawTextLine(ctx, font, label, -w / 2, -client.Gui.Text.GetLineHeight(font) / 2);
        ctx.Restore();
    }

    public override void ComposeElements(Context ctx, ImageSurface surface)
    {
        var b = BoundsPerLine[0];
        ctx.Save();
        ctx.Translate(b.X, b.Y);
        ctx.Scale(scale, scale);
        ctx.Rectangle(0, 0, Width, boardHeight);
        ctx.Clip();
        ctx.SetSourceRGBA(.09, .075, .06, .93);
        ctx.Paint();
        ctx.SetSourceRGBA(1, .84, .57, .09);
        ctx.LineWidth = 1;
        for (int y = -250; y <= boardHeight + 250; y += 25)
        {
            ctx.MoveTo(0, y); ctx.LineTo(Width, y + 250);
            ctx.MoveTo(0, y); ctx.LineTo(Width, y - 250);
        }
        ctx.Stroke();
        if (axes.Length == 3 && nodes.Count == 1) DrawAxes(ctx, nodes[0]);
        foreach (var wire in wires) DrawWire(ctx, wire);
        foreach (var node in nodes)
        {
            double x = node.X, y = node.Y;
            ctx.MoveTo(x - 35, y + 10); ctx.LineTo(x, y - 7);
            ctx.LineTo(x + 35, y + 10); ctx.LineTo(x, y + 27);
            ctx.ClosePath();
            ctx.SetSourceRGB(.36, .29, .20);
            ctx.FillPreserve();
            ctx.SetSourceRGB(.70, .56, .36);
            ctx.LineWidth = 1;
            ctx.Stroke();
            if (node.Slot == null)
            {
                // Keep the diagram readable if a mod version lacks the requested block variant.
                ctx.Arc(x, y, 21, 0, Math.PI * 2);
                ctx.SetSourceRGB(.16, .12, .09);
                ctx.FillPreserve();
                ctx.SetSourceRGB(1, .77, .44);
                ctx.LineWidth = 2;
                ctx.Stroke();
                Caption(ctx, node.Label.Length > 0 ? node.Label[..1] : "?", x, y, 35, 26);
            }
            Caption(ctx, node.Label, x, y + 38, 88);
        }
        ctx.Restore();
        ctx.Save();
        ctx.Translate(b.X, b.Y);
        ctx.Scale(scale, scale);
        ctx.SetSourceRGBA(.15, .12, .09, .96);
        ctx.Rectangle(0, boardHeight, Width, 48);
        ctx.Fill();
        Caption(ctx, hint, Width / 2, boardHeight + 24, Width - 20);
        ctx.Restore();
    }

    // GetScanSphere places the first cell at Pos + forward + right. Its near
    // corner coincides with the right vertex of the sensor tile drawn above.
    void DrawAxes(Context ctx, Node sensor)
    {
        ctx.Save();
        ctx.Translate(sensor.X + 35, sensor.Y + 10);
        // Project the 3 x 2 x 3 example with the same footprint as the sensor.
        void Point(int forward, int right, int up, bool move = false)
        {
            double x = 35 * (forward + right), y = 17 * (right - forward) - 40 * up;
            if (move) ctx.MoveTo(x, y);
            else ctx.LineTo(x, y);
        }

        ctx.SetSourceRGBA(.35, .85, .62, .18);
        Point(0, 0, 0, true); Point(3, 0, 0); Point(3, 2, 0); Point(0, 2, 0);
        ctx.ClosePath(); ctx.Fill();

        ctx.LineWidth = 1;
        ctx.SetSourceRGBA(.56, .88, .68, .55);
        for (int i = 0; i <= 3; i++)
        {
            Point(i, 0, 0, true); Point(i, 2, 0);
            Point(i, 0, 3, true); Point(i, 2, 3);
            Point(0, 0, i, true); Point(0, 2, i); Point(3, 2, i);
        }
        for (int j = 0; j <= 2; j++)
        {
            Point(0, j, 0, true); Point(3, j, 0);
            Point(0, j, 3, true); Point(3, j, 3);
            Point(0, j, 0, true); Point(0, j, 3);
        }
        for (int i = 1; i <= 3; i++)
        {
            Point(i, 2, 0, true); Point(i, 2, 3);
        }
        Point(3, 0, 0, true); Point(3, 0, 3);
        ctx.Stroke();

        void Axis(double dx, double dy)
        {
            double length = Math.Sqrt(dx * dx + dy * dy);
            ctx.Save();
            ctx.Rotate(Math.Atan2(dy, dx));
            ctx.LineWidth = 3;
            ctx.MoveTo(0, 0); ctx.LineTo(length - 8, 0); ctx.Stroke();
            ctx.MoveTo(length, 0); ctx.LineTo(length - 11, -5); ctx.LineTo(length - 11, 5);
            ctx.ClosePath(); ctx.Fill();
            ctx.Restore();
        }
        ctx.SetSourceRGB(1, .76, .29);
        Axis(105, -51);
        Axis(70, 34);
        Axis(0, -120);
        ctx.SetSourceRGBA(.09, .075, .06, .95);
        ctx.Rectangle(55, -80, 108, 23);
        ctx.Fill();
        Caption(ctx, axes[0], 109, -69, 104);
        Caption(ctx, axes[1], 70, 53, 130);
        Caption(ctx, axes[2], -45, -135, 105);
        ctx.Restore();
    }

    void DrawWire(Context ctx, Wire wire)
    {
        double dx = wire.To.X - wire.From.X, dy = wire.To.Y - wire.From.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 90) return;
        double x = (wire.From.X + wire.To.X) / 2, y = (wire.From.Y + wire.To.Y) / 2;
        double lane = wire.Lane * Math.Sign(dx == 0 ? dy : dx);
        ctx.Save();
        ctx.Translate(x, y);
        ctx.Rotate(Math.Atan2(dy, dx));
        ctx.Translate(0, lane);
        // Leave room for the caption below a block on vertical connections.
        double start = length / 2 - (dx == 0 && dy > 0 ? 52 : 27);
        double end = length / 2 - (dx == 0 && dy < 0 ? 52 : 27);
        void Color()
        {
            if (wire.Kind == "sense") ctx.SetSourceRGB(.56, .88, .68);
            else if (wire.Kind == "power") ctx.SetSourceRGB(1, .51, .33);
            else if (wire.Kind == "return") ctx.SetSourceRGB(.46, .83, 1);
            else ctx.SetSourceRGB(1, .76, .29);
        }
        Color();
        ctx.LineWidth = 3;
        if (wire.Kind == "sense") ctx.SetDash(new double[] { 4, 4 }, 0);
        ctx.MoveTo(-start, 0); ctx.LineTo(end - 8, 0); ctx.Stroke();
        ctx.MoveTo(end, 0); ctx.LineTo(end - 11, -6); ctx.LineTo(end - 11, 6);
        ctx.ClosePath(); ctx.Fill();
        ctx.Arc(-start, 0, 4, 0, 2 * Math.PI); ctx.Fill();
        ctx.Restore();
        if (wire.Label.Length == 0) return;
        x -= dy / length * lane;
        y += dx / length * lane;
        double width = Math.Min(length < 160 ? 38 : length - 85, font.GetTextExtents(wire.Label).XAdvance / RuntimeEnv.GUIScale + 12);
        ctx.Rectangle(x - width / 2, y - 10, width, 20);
        ctx.SetSourceRGB(.12, .10, .08);
        ctx.FillPreserve();
        Color();
        ctx.LineWidth = 1;
        ctx.Stroke();
        Caption(ctx, wire.Label, x, y, width - 5, 15);
    }

    // Mouse events arrive relative to the enclosing richtext, also inside nested folds.
    int HitTest(double x, double y)
    {
        var b = BoundsPerLine[0];
        if (scale <= 0 || !b.PointInside(x, y)) return -1;
        double mx = (x - b.X) / scale, my = (y - b.Y) / scale;
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (Math.Abs(mx - n.X) <= 48 && my >= n.Y - 32 && my <= n.Y + 49) return i;
        }
        return -1;
    }

    public override bool UseMouseOverCursor(ElementBounds richtextBounds) => overLink;

    public override void OnMouseDown(MouseEvent args)
    {
        pressed = args.Button == EnumMouseButton.Left ? HitTest(args.X, args.Y) : -1;
    }

    public override void OnMouseUp(MouseEvent args)
    {
        int index = pressed;
        pressed = -1;
        if (index < 0 || args.Button != EnumMouseButton.Left || HitTest(args.X, args.Y) != index) return;
        var node = nodes[index];
        if (node.Slot == null || !client.LinkProtocols.TryGetValue("handbook", out var open)) return;

        // Only the default delay setting has a handbook entry. Resistors have one per value.
        string code = node.Slot.Itemstack.Collectible.Code.ToShortString();
        if (code.StartsWith("signalslink:hosevalve", StringComparison.Ordinal))
            code = "signalslink:hosevalve-north-down";
        if (code.StartsWith("signals:blockdelay-north-down-", StringComparison.Ordinal))
            code = "signals:blockdelay-north-down-1";
        args.Handled = true;
        var link = new LinkTextComponent(client, node.Label, CairoFont.WhiteSmallText(), null);
        link.SetHref("handbook://block-" + code);
        try { open(link); }
        finally { link.Dispose(); }
    }

    public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
    {
        var b = BoundsPerLine[0];
        double left = renderX + b.X, top = renderY + b.Y;
        int hit = HitTest(client.Input.MouseX - renderX, client.Input.MouseY - renderY);
        overLink = hit >= 0 && nodes[hit].Slot != null;
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.Slot == null) continue;
            client.Render.RenderItemstackToGui(n.Slot, left + n.X * scale, top + (n.Y - 5) * scale,
                100, (float)((hit == i ? 57 : 49) * scale), ColorUtil.WhiteArgb, true, false, false);
        }
        // Keep the tooltip inside the scrollable page without obscuring any of the wires.
        if (hit < 0) return;
        if (tooltipNode != hit)
        {
            tooltipNode = hit;
            var n = nodes[hit];
            using var surface = new ImageSurface(Format.Argb32, (int)Math.Ceiling(b.Width), (int)Math.Ceiling(48 * scale));
            using var ctx = new Context(surface);
            ctx.Scale(scale, scale);
            ctx.SetSourceRGB(.25, .17, .08);
            ctx.Paint();
            Caption(ctx, n.Label, Width / 2, 12, Width - 16, 17);
            Caption(ctx, n.Tip, Width / 2, 34, Width - 16);
            tooltip ??= new LoadedTexture(client);
            client.Gui.LoadOrUpdateCairoTexture(surface, false, ref tooltip);
        }
        client.Render.Render2DTexturePremultipliedAlpha(tooltip.TextureId, left, top + boardHeight * scale,
            tooltip.Width, tooltip.Height, (float)renderZ + 60);
    }

    public override void Dispose()
    {
        tooltip?.Dispose();
        tooltip = null;
        base.Dispose();
    }
}
