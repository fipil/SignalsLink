using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace SignalsLink.Tests
{
    /// <summary>
    /// Picking coal, coke or ore out of a pile of the old kind (`BlockEntityItemPile`), which is
    /// what a coke oven leaves behind. The pile has one slot and is no container, so it needs its
    /// own route; an empty pile is removed from the world like the game does it.
    /// </summary>
    public class ItemPilePickupTests
    {
        private static (WorldAmountTests.WorldFixture f, BlockEntityCoalPile pile) Pile(int count)
        {
            WorldAmountTests.WorldFixture f = new WorldAmountTests.WorldFixture();
            BlockEntityCoalPile pile = new BlockEntityCoalPile();
            pile.inventory[0].Itemstack = new ItemStack(f.Item, count);
            f.TargetEntity = pile;
            return (f, pile);
        }

        [Fact]
        public void Takes_what_the_amount_asks_for_and_leaves_the_rest()
        {
            (WorldAmountTests.WorldFixture f, BlockEntityCoalPile pile) = Pile(16);
            WorldAmountTests.QuietChest target = new WorldAmountTests.QuietChest(2);

            TransferOperationResult result = f.Pickup(target, "*\namount 6");

            Assert.Equal(6, result.MovedAmount);
            Assert.Equal(6, target.Sum(s => s.StackSize));
            Assert.Equal(10, pile.inventory[0].StackSize);
            Assert.Equal(0, f.BlockChanges);
        }

        [Fact]
        public void An_emptied_pile_is_removed()
        {
            (WorldAmountTests.WorldFixture f, BlockEntityCoalPile pile) = Pile(4);
            WorldAmountTests.QuietChest target = new WorldAmountTests.QuietChest(2);

            TransferOperationResult result = f.Pickup(target, "*\namount 1+");

            Assert.Equal(4, result.MovedAmount);
            Assert.True(pile.inventory[0].Empty);
            Assert.Equal(1, f.BlockChanges);
        }

        [Fact]
        public void A_whole_amount_waits_for_enough()
        {
            (WorldAmountTests.WorldFixture f, BlockEntityCoalPile pile) = Pile(5);
            WorldAmountTests.QuietChest target = new WorldAmountTests.QuietChest(2);

            TransferOperationResult result = f.Pickup(target, "*\namount 8");

            Assert.Equal(0, result.MovedAmount);
            Assert.Equal(5, pile.inventory[0].StackSize);
        }
    }
}
