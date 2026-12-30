using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace SignalsLink.Tests
{
    /// <summary>
    /// Vanilla can leave a bucket holding a typed liquid of zero portions, after the press pours
    /// a fraction of a portion into a bucket a device has just emptied. Such a bucket reads
    /// empty and yet refuses every other liquid. The first device that looks at it clears it.
    /// </summary>
    public class ZeroContentBucketTests
    {
        [Fact]
        public void A_zero_portion_content_is_cleared_on_the_first_look()
        {
            var real = new QuietInventory(2);
            Item juice = new Item { Code = new AssetLocation("game:juiceportion-raspberry"), ItemId = 7 };
            var bucket = new Bucket(10, juice) { Code = new AssetLocation("game:woodbucket") };
            real[1].Itemstack = new ItemStack(bucket);
            ItemStack leftover = TestStacks.Liquid(juice, "game:juiceportion-raspberry", 0);
            bucket.SetContent(real[1].Itemstack, leftover);
            Assert.True(real[1].Itemstack.Attributes.HasAttribute("contents"));
            var end = new FakeEnd(real, 1);

            var view = new StandLiquidView(real, end, null);

            Assert.False(real[1].Itemstack.Attributes.HasAttribute("contents"));
            Assert.True(view.Bucket.Empty);
            Assert.Equal(1, end.Changes);
        }

        [Fact]
        public void A_real_content_is_left_alone()
        {
            var real = new QuietInventory(2);
            Item juice = new Item { Code = new AssetLocation("game:juiceportion-raspberry"), ItemId = 7 };
            var bucket = new Bucket(10, juice) { Code = new AssetLocation("game:woodbucket") };
            real[1].Itemstack = new ItemStack(bucket);
            bucket.SetContent(real[1].Itemstack, TestStacks.Liquid(juice, "game:juiceportion-raspberry", 300));
            var end = new FakeEnd(real, 1);

            var view = new StandLiquidView(real, end, null);

            Assert.True(real[1].Itemstack.Attributes.HasAttribute("contents"));
            Assert.Equal(300, view.Bucket.StackSize);
            Assert.Equal(0, end.Changes);
        }

        // ---------------------------------------------------------------- plumbing

        class Bucket : BlockLiquidContainerTopOpened
        {
            private readonly float capacity;

            public Bucket(float capacity, Item content)
            {
                this.capacity = capacity;
                // Reading the content resolves the liquid through the world; hand it the one item.
                api = AnchorLifecycleTests.Proxy.Make<ICoreAPI>((m, a) =>
                    m.Name == "GetItem" && a.Length == 1 && a[0] is int ? content : AnchorLifecycleTests.Proxy.Unhandled);
            }

            public override float CapacityLitres => capacity;
        }

        class FakeEnd : IBucketSlotEnd
        {
            private readonly IInventory inv;
            private readonly int index;
            public int Changes;
            public FakeEnd(IInventory inv, int index) { this.inv = inv; this.index = index; }
            public BlockPos Pos { get; } = new BlockPos(1, 2, 3, 0);
            public ItemSlot Slot => inv[index];
            public IInventory View => new SingleSlotView(Slot, null);
            public bool Accepts(ItemStack stack) => true;
            public void Changed(ICoreAPI api) => Changes++;
        }

        class QuietInventory : InventoryGeneric { public QuietInventory(int n) : base(n, "test-zerobucket", null, (i, inv) => new QuietSlot(inv)) { } public override void DidModifyItemSlot(ItemSlot s, ItemStack extracted = null) { } }
        class QuietSlot : ItemSlot { public QuietSlot(InventoryBase inv) : base(inv) { } public override void OnItemSlotModified(ItemStack s) { } public override void MarkDirty() { } }
    }
}
