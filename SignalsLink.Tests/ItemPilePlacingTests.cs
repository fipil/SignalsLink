using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SignalsLink.Tests
{
    /// <summary>
    /// Topping up a pile of the old kind (`BlockEntityItemPile`) with `target ground`. Found in
    /// game: a damper over a coke oven laid one piece of coal and stopped, because the room check
    /// knew ground-storage piles and open cells but not the coal pile it had just started.
    /// </summary>
    public class ItemPilePlacingTests
    {
        private static readonly WorldAmountTests.EqualItem Coal = new() { Code = new AssetLocation("game:ore-bituminouscoal"), MaxStackSize = 64 };
        private static readonly WorldAmountTests.EqualItem Coke = new() { Code = new AssetLocation("game:coke"), MaxStackSize = 64 };

        private static (WorldAmountTests.WorldFixture f, BlockEntityCoalPile pile) Pile(int count, Item of = null)
        {
            WorldAmountTests.WorldFixture f = new WorldAmountTests.WorldFixture { Item = Coal };
            BlockEntityCoalPile pile = new BlockEntityCoalPile();
            pile.inventory[0].Itemstack = new ItemStack(of ?? Coal, count);
            f.TargetEntity = pile;

            // The pile is a block of its own on the target cell: nothing can be set down "on" it.
            f.Handler = (m, args) => m.Name == "GetBlock" && args.Length == 1 && args[0] is BlockPos p && p.Equals(f.Pos)
                ? new Block { Code = new AssetLocation("game:coalpile"), Replaceable = 0 }
                : AnchorLifecycleTests.Proxy.Unhandled;

            return (f, pile);
        }

        private static WorldAmountTests.QuietChest Chest(int coal)
        {
            WorldAmountTests.QuietChest chest = new WorldAmountTests.QuietChest(2);
            chest[0].Itemstack = new ItemStack(Coal, coal);
            return chest;
        }

        private static TransferOperationResult Place(WorldAmountTests.WorldFixture f, IInventory source, string paper)
            => new InventoryToWorldTransfer(f.Api, source, 0, f.Pos, 0, WorldAmountTests.Eval(paper)).TryMove(WorldAmountTests.Op());

        [Fact]
        public void An_existing_pile_is_topped_up()
        {
            (WorldAmountTests.WorldFixture f, BlockEntityCoalPile pile) = Pile(1);
            WorldAmountTests.QuietChest chest = Chest(10);

            TransferOperationResult result = Place(f, chest, "game:ore-bituminouscoal\ntarget ground");

            Assert.Equal(1, result.MovedAmount);
            Assert.Equal(2, pile.inventory[0].StackSize);
            Assert.Equal(9, chest[0].StackSize);
            Assert.Equal(0, f.BlockChanges);
        }

        [Fact]
        public void A_full_pile_takes_nothing()
        {
            (WorldAmountTests.WorldFixture f, BlockEntityCoalPile pile) = Pile(new BlockEntityCoalPile().MaxStackSize);
            WorldAmountTests.QuietChest chest = Chest(10);

            TransferOperationResult result = Place(f, chest, "game:ore-bituminouscoal\ntarget ground");

            Assert.Equal(0, result.MovedAmount);
            Assert.Equal(16, pile.inventory[0].StackSize);
        }

        [Fact]
        public void A_pile_of_something_else_takes_nothing()
        {
            (WorldAmountTests.WorldFixture f, BlockEntityCoalPile pile) = Pile(3, Coke);
            WorldAmountTests.QuietChest chest = Chest(10);

            TransferOperationResult result = Place(f, chest, "game:ore-bituminouscoal\ntarget ground");

            Assert.Equal(0, result.MovedAmount);
            Assert.Equal(3, pile.inventory[0].StackSize);
            Assert.Equal(10, chest[0].StackSize);
        }

        private const string OvenPaper = "game:ore-bituminouscoal\ntarget ground\n\ngame:ore-bituminouscoal 16\n!isBurning\noutput 15\n";

        private sealed class Sink : IConditionOutputSink
        {
            public byte Value;
            public void ApplyOutput(int pin, byte value) => Value = value;
        }

        private static byte Output(WorldAmountTests.WorldFixture f, IInventory source, string paper)
        {
            Sink sink = new Sink();
            InventoryToWorldTransfer transfer = new InventoryToWorldTransfer(f.Api, source, 0, f.Pos, 0, WorldAmountTests.Eval(paper)) { OutputSink = sink };
            transfer.EvaluateOutputs();
            return sink.Value;
        }

        [Fact]
        public void A_full_unlit_pile_is_reported_on_the_output()
        {
            (WorldAmountTests.WorldFixture f, _) = Pile(16);

            Assert.Equal(15, Output(f, Chest(10), OvenPaper));
        }

        [Fact]
        public void A_pile_still_filling_is_not()
        {
            (WorldAmountTests.WorldFixture f, _) = Pile(10);

            Assert.Equal(0, Output(f, Chest(10), OvenPaper));
        }

        [Fact]
        public void The_output_block_counts_the_pile_not_the_chest()
        {
            (WorldAmountTests.WorldFixture f, _) = Pile(3);

            Assert.Equal(0, Output(f, Chest(16), OvenPaper));
        }
    }
}
