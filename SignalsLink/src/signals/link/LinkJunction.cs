using signals.src.signalNetwork;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.link
{
    /// <summary>
    /// A block that stands in the middle of a line and is also a stop on it. The line passes
    /// through its two anchors as through a coupling, so an endpoint beyond it still sees the far
    /// end; and the head of a sorting bus offers it, in line order, what that head carries.
    /// </summary>
    public interface ILinkJunction : ILinkAnchor
    {
        /// <summary>The block this junction exchanges cargo with - the one it is mounted against - or null.</summary>
        BlockPos GetCargoPos(IWorldAccessor world, BlockPos pos);
    }

    /// <summary>The block entity side of a junction: the paper that says what it takes.</summary>
    public interface ILinkJunctionHost
    {
        PaperConditionsEvaluator Conditions { get; }

        /// <summary>A junction without a paper takes nothing; the head skips it.</summary>
        bool HasPaper { get; }
    }

    /// <summary>
    /// One junction on a line as the head sees it: where it stands, and the anchor at the far end
    /// of the head's own first segment - the segment the renderer wobbles when something flows.
    /// </summary>
    public readonly struct LinkStop
    {
        public readonly BlockPos Pos;
        public readonly NodePos FirstHop;

        public LinkStop(BlockPos pos, NodePos firstHop)
        {
            Pos = pos;
            FirstHop = firstHop;
        }
    }
}
