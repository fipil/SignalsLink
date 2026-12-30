using SignalsLink.src.signals.managedchute.transporting;
using SignalsLink.src.signals.manageddock;
using Vintagestory.API.Common;

namespace SignalsLink.Tests;

/// <summary>
/// The dock holds a hundred litres of loose liquid in all, a barrel's worth to a slot. A dock
/// that already holds more keeps it, gives it out, and takes none until it is back under.
/// </summary>
public class DockLiquidLimitTests
{
    static readonly ICoreAPI Api = AnchorLifecycleTests.Proxy.Make<ICoreAPI>((m, a) => AnchorLifecycleTests.Proxy.Unhandled);
    static readonly Item WaterItem = new SameItem();

    // The stock comparison needs a running game.
    class SameItem : Item { public override bool Equals(ItemStack a, ItemStack b, params string[] ignored) => ReferenceEquals(a.Collectible, b.Collectible); }

    static ItemStack Water(int litres) => TestStacks.Liquid(WaterItem, "game:waterportion", litres * 100);

    static InventoryGeneric Dock(int slots = 6)
        => new InventoryGeneric(slots, "signalslink-dock", null, (id, inv) => new ItemSlotGoodsOrLiquid(inv));

    /// <summary>Pours from an endless source until the dock takes no more; returns the litres taken.</summary>
    static decimal Fill(InventoryGeneric dock)
    {
        var service = new LiquidTransferService(Api, dock, null);
        ItemSlot source = new DummySlot(Water(1000));
        decimal poured = 0;

        for (int i = 0; i < 20; i++)
        {
            ItemSlot target = service.GetTargetSlot(source.Itemstack, 0);
            if (target == null) break;

            TransferOperationResult moved = service.TryMoveFromItemSlot(source, target, 1000, false);
            if (!moved.Success) break;
            poured += moved.MovedAmount;
        }

        return poured;
    }

    [Fact]
    public void An_empty_dock_takes_a_hundred_litres_and_no_more()
    {
        InventoryGeneric dock = Dock();

        Assert.Equal(100m, Fill(dock));
        Assert.Equal(5000, dock[0].StackSize);
        Assert.Equal(5000, dock[1].StackSize);
        Assert.True(dock[2].Empty);
        Assert.Equal(100f, ItemSlotGoodsOrLiquid.LitresIn(dock));
    }

    [Fact]
    public void A_dock_over_the_limit_keeps_its_liquid_and_takes_none()
    {
        InventoryGeneric dock = Dock();
        for (int i = 0; i < 3; i++) dock[i].Itemstack = Water(50);

        Assert.Equal(0m, Fill(dock));
        Assert.Equal(150f, ItemSlotGoodsOrLiquid.LitresIn(dock));
    }

    [Fact]
    public void It_takes_again_only_what_brings_it_back_to_the_limit()
    {
        InventoryGeneric dock = Dock();
        for (int i = 0; i < 3; i++) dock[i].Itemstack = Water(50);

        dock[0].TakeOutWhole();
        dock[1].TakeOut(3000);      // 70 l left: 20 + 50

        Assert.Equal(30m, Fill(dock));
        Assert.Equal(100f, ItemSlotGoodsOrLiquid.LitresIn(dock));
    }

    [Fact]
    public void The_slot_reports_the_room_the_dock_has_left()
    {
        InventoryGeneric dock = Dock();
        dock[0].Itemstack = Water(50);
        dock[1].Itemstack = Water(30);

        Assert.Equal(50f, ((ILiquidHoldingSlot)dock[0]).CapacityLitres);
        Assert.Equal(50f, ((ILiquidHoldingSlot)dock[1]).CapacityLitres);
        Assert.Equal(20f, ((ILiquidHoldingSlot)dock[2]).CapacityLitres);
        Assert.Equal(2000, dock[2].GetRemainingSlotSpace(Water(1)));
        Assert.Equal(2000, dock[1].GetRemainingSlotSpace(Water(1)));
        Assert.Equal(0, dock[0].GetRemainingSlotSpace(Water(1)));
    }

    [Fact]
    public void Goods_do_not_count_as_liquid()
    {
        InventoryGeneric dock = Dock();
        dock[0].Itemstack = new ItemStack(new SameItem { Code = new AssetLocation("game:firewood") }, 32);

        Assert.Equal(0f, ItemSlotGoodsOrLiquid.LitresIn(dock));
        Assert.Equal(100m, Fill(dock));
    }
}
