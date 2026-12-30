using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.link
{
    /// <summary>
    /// A junction block: two line anchors like a coupling, mounted against a container like a
    /// damper, and a paper of its own. It has no pins and no tick - the head of the bus does the
    /// work and reads the paper from here. A subclass only names its line kind.
    /// </summary>
    public abstract class BlockLinkJunctionBase : BlockLinkAnchorBase, ILinkJunction
    {
        /// <summary>Lang key shown when the player looks at one of the line anchors.</summary>
        protected abstract string AnchorLangKey { get; }

        /// <summary>The block it is mounted against - its `side` variant - is what it fills.</summary>
        public BlockPos GetCargoPos(IWorldAccessor world, BlockPos pos)
        {
            string sideCode = Variant?["side"];
            BlockFacing side = sideCode != null ? BlockFacing.FromCode(sideCode) : null;
            return side == null ? null : pos.AddCopy(side);
        }

        public override string GetPlacedBlockInfo(IWorldAccessor world, BlockPos pos, IPlayer forPlayer)
        {
            int? index = forPlayer?.CurrentBlockSelection?.SelectionBoxIndex;
            if (index != null)
            {
                foreach (LinkAnchor anchor in linkAnchors)
                {
                    if (anchor.Index == index) return Lang.Get(AnchorLangKey);
                }
            }

            return base.GetPlacedBlockInfo(world, pos, forPlayer);
        }
    }
}
