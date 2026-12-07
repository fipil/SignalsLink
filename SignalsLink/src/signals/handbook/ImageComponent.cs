using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace SignalsLink.src.signals.handbook
{
    /// <summary>
    /// Rich text component for the <sl-img src="domain:handbook/name.png" width="300" align="center"/> VTML tag.
    /// Draws a PNG from the mod assets (textures folder) into the page, alpha included, scaled to
    /// the given unscaled width (default: the image's own size), never wider than the text column.
    /// </summary>
    public class ImageComponent : RichTextComponentBase
    {
        public const string TagName = "sl-img";
        const double GapTopUnscaled = 4;

        readonly ICoreClientAPI capi;
        readonly CairoFont font;
        readonly AssetLocation src;
        readonly double widthUnscaled;
        readonly bool center;

        ImageSurface image;
        double gapTop, drawX, drawW, drawH;

        public static void Register(ICoreClientAPI api)
        {
            api.RegisterVtmlTagConverter(TagName, (capi, token, fontStack, didClickLink) => new ImageComponent(capi, token, fontStack.Peek()));
        }

        public ImageComponent(ICoreClientAPI capi, VtmlTagToken token, CairoFont baseFont) : base(capi)
        {
            this.capi = capi;
            font = baseFont;
            Float = EnumFloat.None;
            UnscaledMarginTop = 4;
            BoundsPerLine = new LineRectangled[] { new LineRectangled(0, 0, 0, 0) };

            token.Attributes.TryGetValue("src", out string srcAttr);
            token.Attributes.TryGetValue("width", out string widthAttr);
            token.Attributes.TryGetValue("align", out string alignAttr);
            double.TryParse(widthAttr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out widthUnscaled);
            center = alignAttr == "center";

            if (string.IsNullOrEmpty(srcAttr)) return;
            src = new AssetLocation(srcAttr).WithPathPrefixOnce("textures/").WithPathAppendixOnce(".png");

            IAsset asset = capi.Assets.TryGet(src, true);
            BitmapRef bitmap = asset?.ToBitmap(capi);
            if (bitmap == null)
            {
                capi.Logger.Warning("[signalslink] handbook image not found: {0}", src);
                return;
            }
            image = ToSurface(bitmap);
            bitmap.Dispose();
        }

        /// <summary>ARGB pixels (straight alpha) to a Cairo ARGB32 surface (premultiplied alpha).</summary>
        static ImageSurface ToSurface(BitmapRef bitmap)
        {
            int w = bitmap.Width, h = bitmap.Height;
            int[] src = bitmap.Pixels;
            var surface = new ImageSurface(Format.Argb32, w, h);
            int[] row = new int[w];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    uint p = (uint)src[y * w + x];
                    uint a = p >> 24;
                    uint r = ((p >> 16) & 255) * a / 255;
                    uint g = ((p >> 8) & 255) * a / 255;
                    uint b = (p & 255) * a / 255;
                    row[x] = (int)((a << 24) | (r << 16) | (g << 8) | b);
                }
                System.Runtime.InteropServices.Marshal.Copy(row, 0, surface.DataPtr + y * surface.Stride, w);
            }
            surface.MarkDirty();
            return surface;
        }

        public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
        {
            TextFlowPath fp = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
            double avail = fp.X2 - fp.X1;
            gapTop = GuiElement.scaled(GapTopUnscaled);

            bool startBelow = offsetX > 0;
            double y = lineY + (startBelow ? currentLineHeight : 0);
            UnscaledMarginTop = 4 + (startBelow ? currentLineHeight / RuntimeEnv.GUIScale : 0);

            if (image == null)
            {
                drawW = avail;
                drawH = capi.Gui.Text.GetLineHeight(font);
            }
            else
            {
                drawW = System.Math.Min(avail, GuiElement.scaled(widthUnscaled > 0 ? widthUnscaled : image.Width));
                drawH = drawW * image.Height / image.Width;
            }
            drawX = fp.X1 + (center ? (avail - drawW) / 2 : 0);

            BoundsPerLine[0] = new LineRectangled(fp.X1, y, avail, gapTop + drawH);
            nextOffsetX = 0;
            return EnumCalcBoundsResult.Nextline;
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            double y = BoundsPerLine[0].Y + gapTop;

            if (image == null)
            {
                font.SetupContext(ctx);
                capi.Gui.Text.DrawTextLine(ctx, font, "[image not found: " + src + "]", drawX, y);
                return;
            }

            ctx.Save();
            ctx.Translate(drawX, y);
            ctx.Scale(drawW / image.Width, drawH / image.Height);
            ctx.SetSourceSurface(image, 0, 0);
            ctx.Paint();
            ctx.Restore();
        }

        public override bool UseMouseOverCursor(ElementBounds richtextBounds) => false;

        public override void Dispose()
        {
            base.Dispose();
            image?.Dispose(); image = null;
        }
    }
}
