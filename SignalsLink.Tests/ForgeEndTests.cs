using SignalsLink.src.signals.managedchute.transporting;
using SignalsLink.src.signals.paperConditions;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SignalsLink.Tests;

/// <summary>
/// The forge as a device sees it: fuel and work items go in under the rules of the player's
/// hand, each into its own slot; the work item comes out, the fuel does not.
/// </summary>
public class ForgeEndTests
{
    static readonly ICoreAPI Api = AnchorLifecycleTests.Proxy.Make<ICoreAPI>((m, a) => AnchorLifecycleTests.Proxy.Unhandled);
    static readonly BlockPos At = new BlockPos(1, 1, 0, 0);

    static PaperConditionsEvaluator Eval(string paper = "*") { var e = new PaperConditionsEvaluator(); e.SetConditionsText(paper); return e; }
    static ItemStackMoveOperation Op(int n = 1) => new(null, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, n);

    static ItemStack Charcoal(int n = 1) => Stack("game:charcoal", n, burnTemperature: 1300);
    static ItemStack Coke(int n = 1) => Stack("game:coke", n, burnTemperature: 1340);
    static ItemStack Firewood(int n = 1) => Stack("game:firewood", n, burnTemperature: 700);
    static ItemStack Iron(int n = 1) => Stack("game:ingot-iron", n);
    static ItemStack Copper(int n = 1) => Stack("game:ingot-copper", n);
    static ItemStack Stone(int n = 1) => Stack("game:stone-granite", n);
    static ItemStack Bloom(int n = 1) => Stack("game:ironbloom", n, forgable: true);

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Item> Items = new();

    static ItemStack Stack(string code, int n, int burnTemperature = 0, bool forgable = false)
        => new ItemStack(Items.GetOrAdd(code, c => new SameItem
        {
            Code = new AssetLocation(c),
            MaxStackSize = 64,
            CombustibleProps = burnTemperature > 0 ? new CombustibleProperties { BurnTemperature = burnTemperature } : null,
            Attributes = forgable ? JsonObject.FromJson("{\"forgable\":true}") : null
        }), n) { Attributes = new TreeAttribute() };

    class SameItem : Item { public override bool Equals(ItemStack a, ItemStack b, params string[] ignored) => ReferenceEquals(a.Collectible, b.Collectible); }

    [Fact]
    public void Fuel_goes_into_the_fuel_slot_and_stops_at_five()
    {
        var forge = new FakeForge();
        var chest = Chest(Charcoal(20));

        Assert.Equal(5, Into(chest, forge).TryMove(Op(64)).MovedAmount);
        Assert.Equal(5, forge.Fuel.StackSize);
        Assert.True(forge.Work.Empty);
        Assert.Equal(15, chest[0].StackSize);
        Assert.False(Into(chest, forge).TryMove(Op(64)).Success);
        Assert.Equal(1, forge.ChangedCount);
    }

    [Fact]
    public void Fuel_is_topped_up_once_the_level_is_back_under_the_mark()
    {
        var forge = new FakeForge();
        forge.Fuel.Itemstack = Charcoal(3);
        forge.PartlyBurnt = 0.6f;
        var chest = Chest(Charcoal(20));

        // Level 2.4: pieces go in at 2.4, 3.4 and 4.4.
        Assert.Equal(3, Into(chest, forge).TryMove(Op(64)).MovedAmount);
        Assert.Equal(6, forge.Fuel.StackSize);
    }

    [Fact]
    public void Another_fuel_does_not_mix_in()
    {
        var forge = new FakeForge();
        forge.Fuel.Itemstack = Charcoal(2);

        Assert.False(Into(Chest(Coke(5)), forge).TryMove(Op()).Success);
        Assert.Equal(2, forge.Fuel.StackSize);
        Assert.True(forge.Work.Empty);
    }

    [Fact]
    public void Weak_fuel_and_plain_items_stay_out()
    {
        var forge = new FakeForge();
        var chest = Chest(Firewood(8), Stone(8));

        Assert.False(Into(chest, forge).TryMove(Op(8)).Success);
        Assert.True(forge.Fuel.Empty);
        Assert.True(forge.Work.Empty);
    }

    [Fact]
    public void Ingots_go_into_the_work_slot_and_stop_at_four()
    {
        var forge = new FakeForge();
        var chest = Chest(Iron(10));

        Assert.Equal(4, Into(chest, forge).TryMove(Op(64)).MovedAmount);
        Assert.Equal(4, forge.Work.StackSize);
        Assert.True(forge.Fuel.Empty);
        Assert.False(Into(chest, forge).TryMove(Op(64)).Success);
    }

    [Fact]
    public void The_work_slot_is_topped_up_with_the_same_kind_only()
    {
        var forge = new FakeForge();
        forge.Work.Itemstack = Iron(3);

        Assert.False(Into(Chest(Copper(5)), forge).TryMove(Op(5)).Success);
        Assert.Equal(1, Into(Chest(Iron(5)), forge).TryMove(Op(5)).MovedAmount);
        Assert.Equal(4, forge.Work.StackSize);
    }

    [Fact]
    public void A_forgable_item_lies_alone()
    {
        var forge = new FakeForge();
        var chest = Chest(Bloom(3));

        Assert.Equal(1, Into(chest, forge).TryMove(Op(3)).MovedAmount);
        Assert.False(Into(chest, forge).TryMove(Op(3)).Success);
        Assert.Equal(1, forge.Work.StackSize);
    }

    [Fact]
    public void The_work_item_comes_out()
    {
        var forge = new FakeForge();
        forge.Work.Itemstack = Iron(2);
        forge.Fuel.Itemstack = Charcoal(3);
        var chest = Chest();

        Assert.Equal(2, OutOf(forge, chest).TryMove(Op(2)).MovedAmount);
        Assert.Null(forge.Work.Itemstack);
        Assert.Equal("ingot-iron", chest[0].Itemstack.Collectible.Code.Path);
        Assert.Equal(2, chest[0].StackSize);
        Assert.Equal(1, forge.ChangedCount);
    }

    [Fact]
    public void Fuel_never_comes_out()
    {
        var forge = new FakeForge();
        forge.Fuel.Itemstack = Charcoal(3);
        var chest = Chest();

        Assert.False(OutOf(forge, chest).TryMove(Op(3)).Success);
        Assert.Equal(3, forge.Fuel.StackSize);
        Assert.True(chest[0].Empty);
    }

    [Fact]
    public void Slot_one_is_the_work_item_and_slot_two_the_fuel_of_the_real_forge()
    {
        var forge = new BlockEntityForge();
        forge.FuelSlot.Itemstack = Charcoal(3);
        IInventory view = new ForgeEnd(Api, forge).View;

        Assert.Equal(2, view.Count);
        Assert.True(view[ForgeView.WorkSlot].Empty);
        Assert.Equal(3, view[ForgeView.FuelSlot].StackSize);
        Assert.Null(view[2]);
    }

    [Fact]
    public void What_the_forge_calls_fuel_and_a_work_item()
    {
        Assert.True(ForgeSlot.IsFuel(null, Charcoal()));
        Assert.False(ForgeSlot.IsFuel(null, Firewood()));
        Assert.False(ForgeSlot.IsFuel(null, null));
        Assert.True(ForgeSlot.IsWorkItem(null, Iron()));
        Assert.True(ForgeSlot.IsWorkItem(null, Stack("game:metalplate-iron", 1)));
        Assert.True(ForgeSlot.IsWorkItem(null, Stack("game:workitem-iron", 1)));
        Assert.True(ForgeSlot.IsWorkItem(null, Bloom()));
        Assert.False(ForgeSlot.IsWorkItem(null, Stone()));
        Assert.False(ForgeSlot.IsWorkItem(null, Charcoal()));
    }

    static IItemTransfer Into(InventoryGeneric chest, FakeForge forge)
        => new EndRefreshTransfer(Api, new InventoryToInventoryTransfer(Api, chest, forge.View, At, 0, 0, Eval()), forge);

    static IItemTransfer OutOf(FakeForge forge, InventoryGeneric chest)
        => new EndRefreshTransfer(Api, new InventoryToInventoryTransfer(Api, forge.View, chest, At, 0, 0, Eval()), forge);

    static TransferEndRegistryTests.QuietInventory Chest(params ItemStack[] stacks)
    {
        var inv = new TransferEndRegistryTests.QuietInventory(4);
        for (int i = 0; i < stacks.Length; i++) inv[i].Itemstack = stacks[i];
        return inv;
    }

    /// <summary>The forge's two slots and its fuel level, without the block entity.</summary>
    sealed class FakeForge : ITransferEnd
    {
        readonly TransferEndRegistryTests.QuietInventory slots = new(2);
        public float PartlyBurnt;
        public int ChangedCount;

        public FakeForge() { View = new ForgeView(Api, Work, Fuel, () => Fuel.StackSize - PartlyBurnt); }

        public ItemSlot Work => slots[ForgeView.WorkSlot];
        public ItemSlot Fuel => slots[ForgeView.FuelSlot];
        public BlockPos Pos => At;
        public IInventory View { get; }
        public void Changed(ICoreAPI api) => ChangedCount++;
    }
}
