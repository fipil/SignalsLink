using System;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SignalsLink.src.signals.managedchute.transporting
{
    /// <summary>
    /// The forge as a device sees it: slot 1 is the work item, slot 2 the fuel, both under the
    /// rules of the player's hand. The work item comes out, the fuel does not.
    /// </summary>
    public sealed class ForgeEnd : ITransferEnd
    {
        private readonly BlockEntityForge forge;
        private readonly ForgeView view;

        public ForgeEnd(ICoreAPI api, BlockEntityForge forge)
        {
            this.forge = forge;
            view = new ForgeView(api, forge.WorkItemSlot, forge.FuelSlot, () => forge.FuelLevel);
        }

        public BlockPos Pos => forge.Pos;
        public IInventory View => view;

        // The forge is sent to clients only on its own occasions; its renderer reads the tree.
        public void Changed(ICoreAPI api) => forge.MarkDirty();
    }

    /// <summary>Offers a <see cref="ForgeEnd"/> for a vanilla forge.</summary>
    public sealed class ForgeEndProvider : ITransferEndProvider
    {
        public ITransferEnd At(ICoreAPI api, BlockPos pos, BlockPos devicePos)
            => api?.World?.BlockAccessor?.GetBlockEntity(pos) is BlockEntityForge forge ? new ForgeEnd(api, forge) : null;
    }

    public sealed class ForgeView : InventoryBase
    {
        public const int WorkSlot = 0;
        public const int FuelSlot = 1;

        private readonly ForgeSlot[] slots;

        public ForgeView(ICoreAPI api, ItemSlot work, ItemSlot fuel, Func<float> fuelLevel) : base("signalslink-forge", api)
        {
            slots = new ForgeSlot[] { new ForgeWorkSlot(this, work), new ForgeFuelSlot(this, fuel, fuelLevel) };
        }

        public override int Count => slots.Length;

        public override ItemSlot this[int slotId]
        {
            get
            {
                if (slotId < 0 || slotId >= slots.Length) return null;
                // Mirrors are refreshed on every look: the forge burns its fuel on its own.
                slots[slotId].Sync();
                return slots[slotId];
            }
            set => throw new NotSupportedException("A forge slot cannot be reassigned.");
        }

        public override void FromTreeAttributes(ITreeAttribute tree) { }
        public override void ToTreeAttributes(ITreeAttribute tree) { }

        internal bool Same(ItemStack a, ItemStack b)
            => a != null && b != null && a.Equals(Api?.World, b, GlobalConstants.IgnoredStackAttributes);
    }

    /// <summary>A mirror of one forge slot; what lands in it or leaves it is settled into the forge.</summary>
    public abstract class ForgeSlot : ItemSlot
    {
        protected readonly ForgeView view;
        protected readonly ItemSlot real;

        protected ForgeSlot(ForgeView view, ItemSlot real) : base(view)
        {
            this.view = view;
            this.real = real;
        }

        // A copy, never the forge's own stack: a merge changes the mirror first.
        public void Sync() => itemstack = real.Itemstack?.Clone();

        /// <summary>How many more of this the slot takes right now.</summary>
        protected abstract int Room(ItemStack stack);

        private bool Admits(ItemSlot source) => Room(source?.Itemstack) > 0;

        public override bool CanHold(ItemSlot sourceSlot) => Admits(sourceSlot);

        public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge) => Admits(sourceSlot);

        public override int GetRemainingSlotSpace(ItemStack forItemstack) => Room(forItemstack);

        public override void OnItemSlotModified(ItemStack sinkStack)
        {
            int now = itemstack?.StackSize ?? 0;
            if (now != real.StackSize)
            {
                real.Itemstack = now > 0 ? itemstack : null;
                real.MarkDirty();
            }

            Sync();
        }

        public override void MarkDirty() => real.MarkDirty();

        /// <summary>Fuel as the forge asks it of a held item.</summary>
        public static bool IsFuel(IWorldAccessor world, ItemStack stack)
        {
            CombustibleProperties props = stack?.Collectible?.GetCombustibleProperties(world, stack, null);
            return props != null && props.BurnTemperature > 1000;
        }

        public static bool IsForgable(ItemStack stack) => stack?.Collectible?.Attributes?.IsTrue("forgable") == true;

        /// <summary>A work item as the forge asks it of a held item; fuel is always fuel first.</summary>
        public static bool IsWorkItem(IWorldAccessor world, ItemStack stack)
        {
            if (stack?.Collectible?.Code == null || IsFuel(world, stack)) return false;

            string first = stack.Collectible.FirstCodePart();
            return first == "ingot" || first == "metalplate" || first == "workitem" || IsForgable(stack);
        }
    }

    public sealed class ForgeWorkSlot : ForgeSlot
    {
        /// <summary>The forge heats at most this many of one kind.</summary>
        public const int MaxPieces = 4;

        public ForgeWorkSlot(ForgeView view, ItemSlot real) : base(view, real) { }

        protected override int Room(ItemStack stack)
        {
            if (!IsWorkItem(view.Api?.World, stack)) return 0;

            // A `forgable` item lies in the forge alone.
            if (IsForgable(stack)) return real.Empty ? 1 : 0;

            int most = Math.Min(MaxPieces, stack.Collectible.MaxStackSize);
            if (real.Empty) return most;

            return view.Same(real.Itemstack, stack) ? Math.Max(0, most - real.StackSize) : 0;
        }

        public override bool CanTake() => !real.Empty;

        public override ItemStack TakeOut(int quantity)
        {
            ItemStack taken = real.TakeOut(quantity);
            Sync();
            return taken;
        }

        public override ItemStack TakeOutWhole()
        {
            ItemStack taken = real.TakeOutWhole();
            Sync();
            return taken;
        }
    }

    public sealed class ForgeFuelSlot : ForgeSlot
    {
        /// <summary>The forge takes another piece of fuel while it holds no more than this.</summary>
        public const float FullAbove = 4.5f;

        private readonly Func<float> fuelLevel;

        public ForgeFuelSlot(ForgeView view, ItemSlot real, Func<float> fuelLevel) : base(view, real)
        {
            this.fuelLevel = fuelLevel;
        }

        protected override int Room(ItemStack stack)
        {
            if (!IsFuel(view.Api?.World, stack)) return 0;
            if (!real.Empty && !view.Same(real.Itemstack, stack)) return 0;

            // Piece by piece, as by hand: each one goes in while the level is still at or under the mark.
            float level = fuelLevel();
            return level > FullAbove ? 0 : (int)Math.Floor(FullAbove - level) + 1;
        }

        // Fuel stays where it burns.
        public override bool CanTake() => false;
        public override ItemStack TakeOut(int quantity) => null;
        public override ItemStack TakeOutWhole() => null;
    }
}
