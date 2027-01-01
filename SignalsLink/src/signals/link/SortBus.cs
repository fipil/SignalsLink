using System.Collections.Generic;
using signals.src.signalNetwork;
using SignalsLink.src.signals.paperConditions;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using SignalsLink.src.signals.managedchute.transporting;

namespace SignalsLink.src.signals.link
{
    // Owned by one head. Keep topology only, never block entities or inventory references.
    public sealed class SortRoute
    {
        private readonly List<(BlockPos Pos, Block Block)> path = new();
        private LinkNetworkMod network;
        private int version;
        private NodePos start;
        private IReadOnlyList<LinkStop> stops;

        public IReadOnlyList<LinkStop> Resolve(LinkNetworkMod mod, IWorldAccessor world, NodePos anchor)
        {
            if (network == mod && version == mod.DataVersion && start == anchor && IsLoaded(world.BlockAccessor))
                return stops;

            path.Clear();
            stops = mod.GetJunctions(world, anchor, path);
            network = mod;
            version = mod.DataVersion;
            start = anchor;
            return stops;
        }

        // A paper can run actions even without cargo. Recheck live papers on an idle
        // route, but do not construct transfers, contexts or open any target inventory.
        public static bool NeedsEmptyPass(IBlockAccessor accessor, IReadOnlyList<LinkStop> stops)
        {
            foreach (var stop in stops)
            {
                if (accessor.GetBlockEntity(stop.Pos) is not ILinkJunctionHost host || !host.HasPaper) continue;
                var blocks = host.Conditions.GetBlocks();
                if (blocks == null) continue;
                for (int i = 0; i < blocks.Count; i++)
                    if (blocks[i].HasActions || blocks[i].Directives.HasRecipe || blocks[i].Directives.Serve) return true;
            }
            return false;
        }

        private bool IsLoaded(IBlockAccessor accessor)
        {
            foreach (var step in path)
                if (!ReferenceEquals(accessor.GetBlock(step.Pos), step.Block)) return false;
            return true;
        }
    }

    // Lives only until the first successful operation. A new tick re-reads all source state.
    public sealed class SortOffer
    {
        private readonly System.Func<ItemStack, bool> filter;
        private readonly Dictionary<ItemStack, bool> accepted = new(ReferenceEqualityComparer.Instance);
        private readonly List<string> codes = new();
        private readonly IInventory source;
        private readonly bool liquid;
        private int nextSlot;

        public SortOffer(IInventory source, System.Func<ItemStack, bool> filter, bool liquid = false)
        {
            this.source = source;
            this.filter = filter;
            this.liquid = liquid;
        }

        public bool Accepts(ItemStack stack)
        {
            if (accepted.TryGetValue(stack, out bool ok)) return ok;
            return accepted[stack] = filter(stack);
        }

        private bool HasMatch(CodeGlobCondition glob)
        {
            foreach (string code in codes)
                if (glob.Matches(code)) return true;

            // Stop indexing at the first hit. Resume where we left off if that target is full.
            while (nextSlot < (liquid ? 1 : source.Count))
            {
                ItemSlot slot = liquid ? hose.HoseLiquidTransfer.FindLiquidSlot(source) : source[nextSlot];
                nextSlot++;
                if (slot?.Empty != false || !Accepts(slot.Itemstack)) continue;
                bool matched = false;
                foreach (string code in ConditionCodeHelper.GetCodes(slot.Itemstack))
                {
                    codes.Add(code);
                    matched |= glob.Matches(code);
                }
                if (matched) return true;
            }
            return false;
        }

        public bool MayMatch(PaperConditionsEvaluator paper)
        {
            // Special machine endpoints can expose a different view from the host inventory.
            if (source == null) return true;
            var blocks = paper.GetBlocks();
            if (blocks == null || blocks.Count == 0) return true;
            for (int i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                var glob = block.SimpleSourceGlob;
                if (glob == null || (liquid && (block.Directives.SourceSlot.HasValue || block.Directives.SourceLast)))
                    return true;
                if (HasMatch(glob)) return true;
            }
            return false;
        }
    }

    /// <summary>One junction the head of a sorting bus may offer its cargo to.</summary>
    public interface ISortStop
    {
        /// <summary>False for a junction that cannot take part this tick: no paper, no host, a shut door.</summary>
        bool Ready { get; }

        /// <summary>One attempt to carry something from the head into this junction's host.</summary>
        TransferOperationResult TryMove();
    }

    /// <summary>
    /// The one rule of a sorting bus: the stops are tried in line order and the first that takes
    /// something ends the tick. A stop whose paper refuses what is offered, or whose host is full,
    /// is passed over and the next one is asked - which is what makes a last stop with a paper of
    /// <c>*</c> the overflow. When none takes anything, nothing leaves the head.
    /// </summary>
    public static class SortBus
    {
        public static int Dispatch(IWorldAccessor world, IReadOnlyList<LinkStop> stops, SortOffer offer,
            System.Func<LinkStop, BlockPos, PaperConditionsEvaluator, TransferOperationResult> move,
            out TransferOperationResult result)
        {
            var accessor = world.BlockAccessor;
            for (int i = 0; i < stops.Count; i++)
            {
                LinkStop stop = stops[i];
                if (accessor.GetBlockEntity(stop.Pos) is not ILinkJunctionHost junction || !junction.HasPaper ||
                    !offer.MayMatch(junction.Conditions)) continue;
                if (accessor.GetBlock(stop.Pos) is not ILinkJunction block) continue;
                BlockPos target = block.GetCargoPos(world, stop.Pos);
                if (target == null) continue;
                result = move(stop, target, junction.Conditions);
                if (result.Success) return i;
            }
            result = TransferOperationResult.None;
            return -1;
        }

        /// <returns>The index of the stop that took something, or -1.</returns>
        public static int Dispatch(IReadOnlyList<ISortStop> stops, out TransferOperationResult result)
        {
            for (int i = 0; i < stops.Count; i++)
            {
                if (!stops[i].Ready) continue;

                result = stops[i].TryMove();
                if (result.Success) return i;
            }

            result = TransferOperationResult.None;
            return -1;
        }
    }
}
