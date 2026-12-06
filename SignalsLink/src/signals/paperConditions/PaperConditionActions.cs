using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace SignalsLink.src.signals.paperConditions
{
    public interface IConditionAction
    {
        bool Execute(IDictionary<string, object> ctx);
    }

    /// <summary>
    /// `do seal`: on a barrel, seals the barrel. On an inventory, seals one crock the block's
    /// `in target` lines name, with a piece of fat or wax lying in the same inventory - the way the
    /// player does it by dropping the fat on the crock. Without such lines no crock is named, so
    /// nothing is sealed: the paper says which crocks, never "all of them".
    /// </summary>
    public sealed class SealConditionAction : IConditionAction
    {
        public const string SealsCrock = "canSealCrock";

        public bool Execute(IDictionary<string, object> ctx)
        {
            if (ctx == null) return false;

            if (ctx.TryGetValue("targetBlockEntity", out var obj) && obj is BlockEntityBarrel barrel)
            {
                if (barrel.Sealed) return false;
                barrel.SealBarrel();
                return true;
            }

            if (!ctx.TryGetValue("targetInventory", out obj) || obj is not IInventory inventory) return false;
            if (!ctx.TryGetValue("conditionBlock", out obj) || obj is not ConditionBlock block) return false;

            return SealCrock(inventory, block, ctx);
        }

        public static bool SealCrock(IInventory inventory, ConditionBlock block, IDictionary<string, object> ctx)
        {
            ItemSlot fat = FindSealer(inventory);
            if (fat == null) return false;

            foreach (ItemSlot slot in inventory)
            {
                ItemStack stack = slot?.Itemstack;
                if (stack?.Collectible is not BlockCrock) continue;
                if (stack.Attributes == null || stack.Attributes.GetBool("sealed", false)) continue;
                if (stack.Attributes.GetDecimal("quantityServings", 0) <= 0) continue;
                if (!block.NamesInTarget(stack, ctx)) continue;

                stack.Attributes.SetBool("sealed", true);
                fat.TakeOut(1);
                fat.MarkDirty();
                slot.MarkDirty();
                return true;
            }

            return false;
        }

        public static ItemSlot FindSealer(IInventory inventory)
        {
            foreach (ItemSlot slot in inventory)
            {
                if (slot?.Itemstack?.Collectible?.Attributes?[SealsCrock].AsBool(false) == true) return slot;
            }
            return null;
        }
    }
}
