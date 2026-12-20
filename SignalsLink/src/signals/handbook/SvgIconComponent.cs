using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace SignalsLink.src.signals.handbook
{
    /// <summary>
    /// Rich text component for <sl-icon src="domain:icons/name" size="20"/>: an inline SVG from the
    /// mod assets (textures folder) drawn with its own colours, unlike the vanilla icon tag which
    /// tints the whole icon with the font colour. size is in unscaled px; default is the font size.
    /// </summary>
    public class SvgIconComponent : RichTextComponentBase
    {
        public const string TagName = "sl-icon";

        readonly ICoreClientAPI capi;
        readonly CairoFont font;
        readonly IAsset asset;
        readonly double size;

        public static void Register(ICoreClientAPI api)
        {
            api.RegisterVtmlTagConverter(TagName, (capi, token, fontStack, didClickLink) => new SvgIconComponent(capi, token, fontStack.Peek()));
        }

        public SvgIconComponent(ICoreClientAPI capi, VtmlTagToken token, CairoFont font) : base(capi)
        {
            this.capi = capi;
            this.font = font;

            token.Attributes.TryGetValue("src", out string src);
            token.Attributes.TryGetValue("size", out string sizeAttr);
            double.TryParse(sizeAttr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sizeUnscaled);
            size = GuiElement.scaled(sizeUnscaled > 0 ? sizeUnscaled : font.UnscaledFontsize);

            if (!string.IsNullOrEmpty(src))
            {
                AssetLocation loc = new AssetLocation(src).WithPathPrefixOnce("textures/").WithPathAppendixOnce(".svg");
                asset = capi.Assets.TryGet(loc, true);
                if (asset == null) capi.Logger.Warning("[signalslink] handbook icon not found: {0}", loc);
            }

            BoundsPerLine = new LineRectangled[] { new LineRectangled(0, 0, size, size) { Ascent = font.GetFontExtents().Ascent } };
            PaddingRight = 2;
        }

        public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
        {
            TextFlowPath fp = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
            bool requireLinebreak = offsetX + size > fp.X2;

            BoundsPerLine[0].X = requireLinebreak ? 0 : offsetX;
            BoundsPerLine[0].Y = lineY + (requireLinebreak ? currentLineHeight : 0);
            BoundsPerLine[0].Width = size + GuiElement.scaled(PaddingRight);

            nextOffsetX = BoundsPerLine[0].X + BoundsPerLine[0].Width;
            return requireLinebreak ? EnumCalcBoundsResult.Nextline : EnumCalcBoundsResult.Continue;
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            if (asset == null) return;

            // DrawSvg writes straight into the surface, so apply the context's translation ourselves
            // (it is non-zero inside a fold).
            Matrix m = ctx.Matrix;
            double x = BoundsPerLine[0].X + m.X0;
            double y = BoundsPerLine[0].Y + BoundsPerLine[0].Ascent - size + m.Y0 + 2;
            capi.Gui.DrawSvg(asset, surface, (int)x, (int)y, (int)size, (int)size, null);
        }
    }
}
