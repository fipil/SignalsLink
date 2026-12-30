using System;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace SignalsLink.src.signals.manageddock
{
    /// <summary>
    /// A slot that takes goods or a measure of liquid, whichever turns up. The dock is deliberately
    /// not split into a half for each: the paper picks by what is IN a slot, not by where it is.
    /// </summary>
    public class ItemSlotGoodsOrLiquid : ItemSlot, ILiquidHoldingSlot
    {
        /// <summary>A barrel's worth.</summary>
        public const float LitresPerSlot = 50f;

        /// <summary>All the loose liquid one dock holds; enough to water an engine, no tank.</summary>
        public const float LitresPerDock = 100f;

        public ItemSlotGoodsOrLiquid(InventoryBase inventory) : base(inventory)
        {
        }

        /// <summary>
        /// What this slot holds at most right now: a barrel's worth, less once the dock as a whole
        /// is at its limit. A dock already over the limit keeps what it has and takes no more.
        /// </summary>
        public float CapacityLitres
        {
            get
            {
                if (inventory == null) return LitresPerSlot;

                float own = LitresIn(itemstack);
                float dockRoom = Math.Max(0f, LitresPerDock - LitresIn(inventory));

                return Math.Min(LitresPerSlot, own + dockRoom);
            }
        }

        /// <summary>Loose liquid in every slot, in litres. Goods, a full bucket among them, count for nothing.</summary>
        public static float LitresIn(IInventory inventory)
        {
            float litres = 0f;
            if (inventory == null) return litres;

            foreach (ItemSlot slot in inventory) litres += LitresIn(slot?.Itemstack);

            return litres;
        }

        private static float LitresIn(ItemStack stack)
        {
            WaterTightContainableProps props = BlockLiquidContainerBase.GetContainableProps(stack);
            return props == null || props.ItemsPerLitre <= 0 ? 0f : stack.StackSize / props.ItemsPerLitre;
        }

        /// <summary>
        /// The base class judges by storage flags, which a liquid portion does not carry. Saying
        /// yes here is what the slot is for - it is asked before anything is poured in.
        /// </summary>
        public override bool CanHold(ItemSlot sourceSlot)
        {
            return BlockLiquidContainerBase.GetContainableProps(sourceSlot?.Itemstack) != null
                || base.CanHold(sourceSlot);
        }

        /// <summary>Loose liquid is counted in litres, everything else in stack sizes.</summary>
        public override int GetRemainingSlotSpace(ItemStack forItemstack)
        {
            WaterTightContainableProps props = BlockLiquidContainerBase.GetContainableProps(forItemstack);
            if (props == null) return base.GetRemainingSlotSpace(forItemstack);

            int capacity = (int)(CapacityLitres * props.ItemsPerLitre);

            return Math.Max(0, Empty ? capacity : capacity - StackSize);
        }
    }
}
