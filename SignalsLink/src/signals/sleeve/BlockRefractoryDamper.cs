using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.sleeve
{
    /// <summary>
    /// A damper set into a refractory brick: a wall block of a coke oven (<c>cokeOvenViable</c>)
    /// that carries a damper. The mouth is the <c>orientation</c> face; the sleeve collar and the
    /// pins sit on the face opposite. <c>side</c> is the brick it was placed against and only
    /// turns the collar and pins round the mouth axis. Placed by the Signals cover behavior, so
    /// the mouth points where on the clicked face the player aims and the ghost shows it.
    /// </summary>
    public class BlockRefractoryDamper : BlockSleeveDamper
    {
        /// <summary>Picked up and dropped as its own brick (`brick` variant), in the canonical pose.</summary>
        protected override AssetLocation CanonicalCode => CodeWithVariants(new[] { "orientation", "side" }, new[] { "north", "down" });

        /// <summary>The sleeve leaves through the outer face, opposite the mouth; `side` is not a mount here.</summary>
        public override BlockFacing LinkExitFace => BlockFacing.FromCode(Variant?["orientation"])?.Opposite;
    }
}
