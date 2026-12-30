using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.handbook;

/// <summary>A sleeve or hose line. The caption order matches the papers below it.</summary>
public class SortDiagramComponent : RichTextComponentBase
{
    readonly ICoreClientAPI capi;
    readonly string[] labels;
    readonly CairoFont font;
    readonly ItemSlot container, head, junction;
    readonly int count;
    double column, unit, textHeight;

    public static void Register(ICoreClientAPI api)
    {
        api.RegisterVtmlTagConverter("sl-sort", (capi, token, fonts, _) =>
            new SortDiagramComponent(capi, token, fonts.Peek()));
    }

    SortDiagramComponent(ICoreClientAPI capi, VtmlTagToken token, CairoFont baseFont) : base(capi)
    {
        this.capi = capi;
        font = baseFont.Clone().WithFontSize(16).WithWeight(FontWeight.Bold);
        token.Attributes.TryGetValue("labels", out string text);
        labels = text?.Split('|') ?? [];
        bool liquid = token.Attributes.TryGetValue("liquid", out string value) && value == "true";
        count = liquid ? 3 : 4;
        container = BlockSlot(liquid ? "game:barrel" : "game:chest-east");
        if (!liquid) container?.Itemstack.Attributes.SetString("type", "normal-generic");
        head = BlockSlot(liquid ? "signalslink:hosevalve-north-down" : "signalslink:sleevedamper-north-down");
        junction = BlockSlot(liquid ? "signalslink:hosejunction-north-down" : "signalslink:sleevejunction-north-down");
        Float = EnumFloat.None;
        BoundsPerLine = [new LineRectangled(0, 0, 0, 0)];

        ItemSlot BlockSlot(string code)
        {
            var block = capi.World.GetBlock(new AssetLocation(code));
            return block == null ? null : new DummySlot(new ItemStack(block));
        }
    }

    public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight,
        double offsetX, double lineY, out double nextOffsetX)
    {
        var fp = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
        double above = offsetX > 0 ? currentLineHeight : 0;
        UnscaledMarginTop = 4 + above / RuntimeEnv.GUIScale;
        column = (fp.X2 - fp.X1) / count;
        unit = Math.Min(column / 10, GuiElement.scaled(10));
        textHeight = capi.Gui.Text.GetLineHeight(font);
        BoundsPerLine[0] = new LineRectangled(fp.X1, lineY + above, column * count, 11 * unit + textHeight);
        nextOffsetX = 0;
        return EnumCalcBoundsResult.Nextline;
    }

    public override void ComposeElements(Context ctx, ImageSurface surface)
    {
        var b = BoundsPerLine[0];
        ctx.Save();
        GuiElement.RoundRectangle(ctx, b.X, b.Y, b.Width, b.Height, GuiStyle.ElementBGRadius * 2);
        ctx.SetSourceRGBA(0, 0, 0, .38);
        ctx.Fill();
        for (int i = 0; i < count; i++)
        {
            double x = b.X + column * (i + .5), y = b.Y + 3 * unit;
            ctx.SetSourceRGBA(1, .77, .35, 1);
            ctx.LineWidth = .32 * unit;
            ctx.MoveTo(x, y + unit);
            ctx.LineTo(x, y + 3 * unit);
            ctx.Stroke();
            if (i + 1 < count)
            {
                double tip = x + column - 2 * unit;
                ctx.MoveTo(x + 2 * unit, y);
                ctx.LineTo(tip, y);
                ctx.Stroke();
                ctx.MoveTo(tip - unit, y - .7 * unit);
                ctx.LineTo(tip, y);
                ctx.LineTo(tip - unit, y + .7 * unit);
                ctx.Stroke();
            }

            string label = labels.Length == count ? labels[i] : i.ToString();
            double width = font.GetTextExtents(label).XAdvance;
            double scale = Math.Min(1, (column - unit) / Math.Max(1, width));
            ctx.Save();
            ctx.Translate(x, b.Y + 10 * unit);
            ctx.Scale(scale, scale);
            font.SetupContext(ctx);
            capi.Gui.Text.DrawTextLine(ctx, font, label, -width / 2, 0);
            ctx.Restore();
        }
        ctx.Restore();
    }

    public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
    {
        var b = BoundsPerLine[0];
        for (int i = 0; i < count; i++)
        {
            double x = renderX + b.X + column * (i + .5);
            Draw(i == 0 ? head : junction, x, 3, 3.8);
            Draw(container, x, 7.3, 4.7);
        }

        void Draw(ItemSlot slot, double x, double y, double size)
        {
            if (slot != null)
                capi.Render.RenderItemstackToGui(slot, x, renderY + b.Y + y * unit, 100,
                    (float)(size * unit), ColorUtil.WhiteArgb, true, false, false);
        }
    }
}
