using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using SignalsLink.src.signals.managedchute.transporting;
using SignalsLink.src.signals.paperConditions;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace SignalsLink.Tests
{
    /// <summary>
    /// `do seal` over an inventory: seals one crock the block's `in target` lines name, with a piece
    /// of fat or wax lying in the same inventory. Without such lines nothing is named and nothing is
    /// sealed - the paper says which crocks, never "all of them".
    /// </summary>
    public class CrockSealTests
    {
        private static readonly ICoreAPI Api = DispatchProxy.Create<ICoreAPI, ServerTransferRegressionTests.NullApi>();

        private const string FullSoupCrocks = "in target\ngame:crock-*\nquantityServings>=4\ndo seal\n";

        [Fact]
        public void The_named_full_crock_is_sealed_with_one_piece_of_fat()
        {
            var target = Quiet(4, Crock("soup", 2), Crock("soup", 4), Fat(2));

            Assert.True(Run(FullSoupCrocks, target).ActionPerformed);

            Assert.False(IsSealed(target[0]));
            Assert.True(IsSealed(target[1]));
            Assert.Equal(1, target[2].StackSize);
        }

        [Fact]
        public void One_crock_per_pass_and_nothing_once_all_are_sealed()
        {
            var target = Quiet(4, Crock("soup", 4), Crock("soup", 4), Fat(5));

            Assert.True(Run(FullSoupCrocks, target).ActionPerformed);
            Assert.True(Run(FullSoupCrocks, target).ActionPerformed);
            Assert.False(Run(FullSoupCrocks, target).Success);

            Assert.True(IsSealed(target[0]));
            Assert.True(IsSealed(target[1]));
            Assert.Equal(3, target[2].StackSize);
        }

        [Fact]
        public void Without_fat_or_wax_the_crock_waits()
        {
            var target = Quiet(4, Crock("soup", 4));

            Assert.False(Run(FullSoupCrocks, target).Success);
            Assert.False(IsSealed(target[0]));
        }

        [Fact]
        public void Wax_seals_as_well_as_fat()
        {
            var target = Quiet(4, Crock("soup", 4), Sealer("beeswax", 1));

            Assert.True(Run(FullSoupCrocks, target).ActionPerformed);
            Assert.True(IsSealed(target[0]));
            Assert.True(target[1].Empty);
        }

        [Fact]
        public void The_dish_can_be_part_of_the_name()
        {
            var target = Quiet(4, Crock("porridge", 4), Crock("soup", 4), Fat(2));

            Assert.True(Run("in target\ngame:crock-*\nrecipeCode=soup\nquantityServings>=4\ndo seal\n", target).ActionPerformed);

            Assert.False(IsSealed(target[0]));
            Assert.True(IsSealed(target[1]));
        }

        [Fact]
        public void A_bare_do_seal_names_no_crock()
        {
            var target = Quiet(4, Crock("soup", 4), Fat(2));

            Assert.False(Run("do seal\n", target).Success);
            Assert.False(IsSealed(target[0]));
            Assert.Equal(2, target[1].StackSize);
        }

        [Fact]
        public void An_empty_crock_is_never_sealed_even_when_named()
        {
            var target = Quiet(4, Crock(null, 0), Fat(2));

            Assert.False(Run("in target\ngame:crock-*\ndo seal\n", target).Success);
            Assert.False(IsSealed(target[0]));
        }

        // ------------------------------------------------------------------ helpers

        private static TransferOperationResult Run(string paper, IInventory target)
        {
            var evaluator = new PaperConditionsEvaluator();
            evaluator.SetConditionsText(paper);
            var transfer = new InventoryToInventoryTransfer(Api, Quiet(1), target, null, 0, 0, evaluator) { TargetIsCrate = false };
            return transfer.TryMove(new ItemStackMoveOperation(null, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, 1));
        }

        private static bool IsSealed(ItemSlot slot) => slot.Itemstack?.Attributes.GetBool("sealed", false) == true;

        private static readonly BlockCrock CrockBlock = new BlockCrock { Code = new AssetLocation("game", "crock-brown-fired") };

        private static ItemStack Crock(string dish, float servings)
        {
            ItemStack crock = new ItemStack(CrockBlock, 1) { Attributes = new TreeAttribute() };
            if (dish != null)
            {
                crock.Attributes.SetString("recipeCode", dish);
                crock.Attributes.SetFloat("quantityServings", servings);
            }
            return crock;
        }

        private static ItemStack Fat(int count) => Sealer("fat-rendered", count);

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Item> sealers = new();

        private static ItemStack Sealer(string code, int count)
        {
            Item item = sealers.GetOrAdd(code, c => new Item
            {
                Code = new AssetLocation("game", c),
                MaxStackSize = 64,
                Attributes = new JsonObject(JToken.Parse("{\"canSealCrock\": true}")),
            });
            return new ItemStack(item, count) { Attributes = new TreeAttribute() };
        }

        private sealed class QuietInventory : InventoryGeneric
        {
            public QuietInventory(int n) : base(n, "test-crock", null, (i, inv) => new QuietSlot(inv)) { }
            public override void DidModifyItemSlot(ItemSlot s, ItemStack extracted = null) { }
        }
        private sealed class QuietSlot : ItemSlot
        {
            public QuietSlot(InventoryBase inv) : base(inv) { }
            public override void OnItemSlotModified(ItemStack s) { }
            public override void MarkDirty() { }
        }

        private static QuietInventory Quiet(int slots, params ItemStack[] stacks)
        {
            var inv = new QuietInventory(slots);
            for (int i = 0; i < stacks.Length && i < slots; i++) inv[i].Itemstack = stacks[i];
            return inv;
        }
    }
}
