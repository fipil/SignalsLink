using Cairo;
using Vintagestory.API.Client;

namespace SignalsLink.YTT.src.taxi
{
    /// <summary>
    /// A flat stripe behind the chosen row of a list. Drawn every frame from its own texture, not
    /// baked into the dialog, so it scrolls and clips with the list.
    /// </summary>
    public class GuiElementRowHighlight : GuiElement
    {
        private LoadedTexture texture;

        public GuiElementRowHighlight(ICoreClientAPI capi, ElementBounds bounds) : base(capi, bounds)
        {
            texture = new LoadedTexture(capi);
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            Bounds.CalcWorldBounds();

            ImageSurface stripe = new ImageSurface(Format.Argb32, Bounds.OuterWidthInt, Bounds.OuterHeightInt);
            Context c = genContext(stripe);
            c.SetSourceRGBA(1, 1, 1, 0.18);
            c.Paint();
            generateTexture(stripe, ref texture);
            c.Dispose();
            stripe.Dispose();
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, (int)Bounds.renderX, (int)Bounds.renderY, Bounds.OuterWidthInt, Bounds.OuterHeightInt);
        }

        /// <summary>Leave the click to the row's button.</summary>
        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args) { }

        public override void Dispose()
        {
            base.Dispose();
            texture?.Dispose();
        }
    }

    public static class GuiElementRowHighlightHelper
    {
        public static GuiComposer AddRowHighlight(this GuiComposer composer, ElementBounds bounds)
        {
            if (!composer.Composed) composer.AddInteractiveElement(new GuiElementRowHighlight(composer.Api, bounds));
            return composer;
        }
    }
}
