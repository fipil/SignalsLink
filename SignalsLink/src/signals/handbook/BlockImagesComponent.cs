using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.handbook;

/// <summary>One row of block illustrations, with a full line reserved for captions.</summary>
internal sealed class BlockImagesComponent : RichTextComponentBase
{
    readonly ICoreClientAPI client;
    readonly CairoFont font;
    readonly ItemSlot[] slots;
    readonly string[] labels;
    double column, size, padding;

    internal static void Register(ICoreClientAPI api) =>
        api.RegisterVtmlTagConverter("sl-blocks", (capi, token, fonts, _) =>
            new BlockImagesComponent(capi, token, fonts.Peek()));

    BlockImagesComponent(ICoreClientAPI api, VtmlTagToken token, CairoFont baseFont) : base(api)
    {
        client = api;
        font = baseFont.Clone().WithFontSize(16);
        Float = EnumFloat.None;
        BoundsPerLine = [new LineRectangled(0, 0, 0, 0)];
        labels = (token.Attributes.GetValueOrDefault("labels") ?? "").Split('|');
        var codes = (token.Attributes.GetValueOrDefault("blocks") ?? "").Split('|');
        slots = new ItemSlot[codes.Length];
        for (int i = 0; i < codes.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(codes[i])) continue;
            var block = api.World.GetBlock(new AssetLocation(codes[i]));
            if (block != null) slots[i] = new DummySlot(new ItemStack(block));
        }
    }

    public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight,
        double offsetX, double lineY, out double nextOffsetX)
    {
        var path = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
        double above = offsetX > 0 ? currentLineHeight : 0;
        UnscaledMarginTop = above / RuntimeEnv.GUIScale;
        column = (path.X2 - path.X1) / slots.Length;
        size = Math.Min(GuiElement.scaled(96), column * .75);
        padding = GuiElement.scaled(10);
        double height = size + 3 * padding + client.Gui.Text.GetLineHeight(font);
        BoundsPerLine[0] = new LineRectangled(path.X1, lineY + above, path.X2 - path.X1, height);
        nextOffsetX = 0;
        return EnumCalcBoundsResult.Nextline;
    }

    public override void ComposeElements(Context ctx, ImageSurface surface)
    {
        var b = BoundsPerLine[0];
        ctx.Save();
        font.SetupContext(ctx);
        for (int i = 0; i < Math.Min(labels.Length, slots.Length); i++)
        {
            double width = font.GetTextExtents(labels[i]).XAdvance;
            double x = b.X + column * (i + .5);
            ctx.Save();
            ctx.Translate(x, b.Y + size + 2 * padding);
            double scale = Math.Min(1, column * .95 / Math.Max(1, width));
            ctx.Scale(scale, scale);
            client.Gui.Text.DrawTextLine(ctx, font, labels[i], -width / 2, 0);
            ctx.Restore();
        }
        ctx.Restore();
    }

    public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
    {
        var b = BoundsPerLine[0];
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] == null) continue;
            double x = renderX + b.X + column * (i + .5);
            double y = renderY + b.Y + padding + size / 2;
            // The stand mesh sits against the wall of its voxel, not at its centre.
            if (slots[i].Itemstack.Block.Code.Path == "hosevalvestand-up-south")
            {
                x += size * .32;
                y += size * .12;
            }
            client.Render.RenderItemstackToGui(slots[i], x, y, 100, (float)size, ColorUtil.WhiteArgb, true, false, false);
        }
    }
}
