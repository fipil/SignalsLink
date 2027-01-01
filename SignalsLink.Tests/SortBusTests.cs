using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;

namespace SignalsLink.Tests;

/// <summary>
/// The sorting bus: the head offers what its chest holds to the junctions in line order, each
/// junction's paper runs as a damper paper pulling from that chest, and the first that takes
/// something ends the tick. These run the real inventory transfer under the dispatcher, so what
/// a junction paper can say is exactly what a damper paper can.
/// </summary>
public class SortBusTests
{
    static readonly ICoreAPI Api = DispatchProxy.Create<ICoreAPI, ServerTransferRegressionTests.NullApi>();
    static readonly Item Firewood = new SameItem { Code = new AssetLocation("game:firewood"), MaxStackSize = 64 };
    static readonly Item Sticks = new SameItem { Code = new AssetLocation("game:stick"), MaxStackSize = 64 };

    [Fact]
    public void The_first_junction_whose_paper_takes_the_item_gets_it()
    {
        var head = Chest(Firewood, 8, Sticks, 8);
        var a = new Stop(head, "game:stick");
        var b = new Stop(head, "*");

        int taken = SortBus.Dispatch(new[] { a, b }, out TransferOperationResult result);

        Assert.Equal(0, taken);
        Assert.True(result.Success);
        Assert.Equal(1, a.Inventory.Sum(s => s.StackSize));
        Assert.Equal(Sticks, a.Inventory.FirstNonEmptySlot.Itemstack.Collectible);
        Assert.All(b.Inventory, s => Assert.True(s.Empty));
    }

    [Fact]
    public void A_junction_that_refuses_is_passed_and_the_overflow_at_the_end_takes_the_rest()
    {
        var head = Chest(Firewood, 8);
        var a = new Stop(head, "game:stick");
        var overflow = new Stop(head, "*");

        int taken = SortBus.Dispatch(new[] { a, overflow }, out _);

        Assert.Equal(1, taken);
        Assert.Equal(Firewood, overflow.Inventory.FirstNonEmptySlot.Itemstack.Collectible);
    }

    [Fact]
    public void A_full_junction_lets_the_item_travel_on()
    {
        var head = Chest(Firewood, 8);
        var full = new Stop(head, "*", slots: 1);
        full.Inventory[0].Itemstack = new ItemStack(Sticks, 64);
        var next = new Stop(head, "*");

        int taken = SortBus.Dispatch(new[] { full, next }, out _);

        Assert.Equal(1, taken);
        Assert.Equal(64, full.Inventory[0].StackSize);
        Assert.Equal(Firewood, next.Inventory.FirstNonEmptySlot.Itemstack.Collectible);
    }

    [Fact]
    public void When_no_junction_takes_anything_nothing_leaves_the_head()
    {
        var head = Chest(Firewood, 8);
        var a = new Stop(head, "game:stick");

        int taken = SortBus.Dispatch(new[] { a }, out TransferOperationResult result);

        Assert.Equal(-1, taken);
        Assert.False(result.Success);
        Assert.Equal(8, head.Sum(s => s.StackSize));
    }

    [Fact]
    public void A_junction_that_is_not_ready_is_skipped_whatever_it_would_take()
    {
        // No paper, no host, a shut door: the head never asks it.
        var head = Chest(Firewood, 8);
        var idle = new Stop(head, "*") { Ready = false };
        var next = new Stop(head, "*");

        Assert.Equal(1, SortBus.Dispatch(new[] { idle, next }, out _));
        Assert.All(idle.Inventory, s => Assert.True(s.Empty));
    }

    [Fact]
    public void The_heads_prefilter_decides_what_is_offered_at_all()
    {
        // The head says `sort / game:stick`; a junction taking anything still sees only sticks.
        var head = Chest(Firewood, 8, Sticks, 8);
        var any = new Stop(head, "*") { Offered = stack => stack.Collectible == Sticks };

        Assert.Equal(0, SortBus.Dispatch(new[] { any }, out _));
        Assert.Equal(Sticks, any.Inventory.FirstNonEmptySlot.Itemstack.Collectible);
        Assert.Equal(8, head[0].StackSize);
    }

    [Fact]
    public void A_junction_paper_keeps_every_directive_a_damper_paper_has()
    {
        var head = Chest(Firewood, 20);
        var batch = new Stop(head, "game:firewood\namount 8");

        Assert.Equal(0, SortBus.Dispatch(new[] { batch }, out TransferOperationResult result));
        Assert.Equal(8, result.MovedAmount);
        Assert.Equal(8, result.TriggerCost);
        Assert.Equal(12, head[0].StackSize);
    }

    [Fact]
    public void Liquid_offer_checks_default_liquid_once_and_keeps_explicit_slots_and_actions()
    {
        var water = new ItemLiquidPortion
        {
            Code = new AssetLocation("game:waterportion"),
            MatterState = EnumMatterState.Liquid,
            Attributes = new Vintagestory.API.Datastructures.JsonObject(
                Newtonsoft.Json.Linq.JToken.Parse("{waterTightContainerProps:{containable:true,itemsPerLitre:100}}"))
        };
        var source = Chest(Sticks, 1, water, 100);
        int checks = 0;
        var offer = new SortOffer(source, stack => { checks++; return true; }, liquid: true);
        var paper = new PaperConditionsEvaluator();
        paper.SetConditionsText("game:milkportion");
        Assert.False(offer.MayMatch(paper));
        paper.SetConditionsText("game:water*");
        Assert.True(offer.MayMatch(paper));
        Assert.Equal(1, checks);
        paper.SetConditionsText("game:milkportion\nsource 3");
        Assert.True(offer.MayMatch(paper));
        paper.SetConditionsText("game:milkportion\ndo seal");
        Assert.True(offer.MayMatch(paper));
        Assert.False(new SortOffer(source, _ => false, liquid: true).Accepts(source[1].Itemstack));
    }

    private sealed class ItemLiquidPortion : Item { }

    // ---------------------------------------------------------------- plumbing

    /// <summary>A junction on the line: its own chest, its own paper, the head's chest as source.</summary>
    sealed class Stop : ISortStop
    {
        public readonly QuietInventory Inventory;
        readonly QuietInventory head;
        readonly PaperConditionsEvaluator paper = new();

        public bool Ready { get; set; } = true;
        public System.Func<ItemStack, bool> Offered { get; set; }

        public Stop(QuietInventory head, string paperText, int slots = 4)
        {
            this.head = head;
            Inventory = new QuietInventory(slots);
            paper.SetConditionsText(paperText);
        }

        public TransferOperationResult TryMove()
        {
            var transfer = new InventoryToInventoryTransfer(Api, head, Inventory, null, 0, 0, paper)
            {
                TargetIsCrate = false,
                SourceFilter = Offered,
            };
            return transfer.TryMove(new ItemStackMoveOperation(null, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, 1));
        }
    }

    static QuietInventory Chest(params object[] itemsAndCounts)
    {
        var inv = new QuietInventory(4);
        for (int i = 0; i + 1 < itemsAndCounts.Length; i += 2)
        {
            inv[i / 2].Itemstack = new ItemStack((Item)itemsAndCounts[i], (int)itemsAndCounts[i + 1]);
        }
        return inv;
    }

    class SameItem : Item { public override bool Equals(ItemStack a, ItemStack b, params string[] ignored) => ReferenceEquals(a.Collectible, b.Collectible); }
    public class QuietInventory : InventoryGeneric { public QuietInventory(int n) : base(n, "test-sortbus", null, (i, inv) => new QuietSlot(inv)) { } public override void DidModifyItemSlot(ItemSlot s, ItemStack extracted = null) { } }
    class QuietSlot : ItemSlot { public QuietSlot(InventoryBase inv) : base(inv) { } public override void OnItemSlotModified(ItemStack s) { } public override void MarkDirty() { } }
}
