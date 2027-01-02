using Atlas.XUnit;
using SignalsLink.src.signals.link;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Kovářství a skladování")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class MaterialScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    [AtlasTheory(DisplayName = "Kovářství a skladování · Omezení výšky hromady")]
    [InlineData("chute-piles", "ingot-copper", 192)]
    [InlineData("auto-ingots", "ingot-copper", 192)]
    [InlineData("paper-ground/1", "ingot-copper", 64)]
    [InlineData("paper-ground/2", "ingot-copper", 192)]
    [InlineData("auto-rusty", "gear-rusty", 64)]
    public async Task Piles(string id, string code, int limit)
    {
        await Line(Read(id), to: null, monitor: true);
        int size = Stack(code).Collectible.MaxStackSize;
        int left = limit + 1;
        Seed(Start, 0, "gear-temporal");
        for (int i = 1; left > 0; i++, left -= size) Seed(Start, i, code, Math.Min(size, left));
        await Drive(Pipe);
        await World.Until(() => Total(Start, code) == 1, 1800);
        await World.Ticks(20);
        Assert.Equal(1, Total(Start, code));
        Assert.Equal(1, Total(Start, "gear-temporal"));
        for (int i = 0; i < limit / 64; i++)
        {
            var pile = World.BlockEntityAt<BlockEntityGroundStorage>(End.UpCopy(i));
            Assert.Equal(64, pile.Inventory.Sum(slot => slot.StackSize));
        }
        Assert.Equal(0, World.BlockAt(End.UpCopy(limit / 64)).Id);
        if (id == "paper-ground/2") Assert.Equal(15, Signal(Terminal));
    }

    [AtlasTheory(DisplayName = "Kovářství a skladování · Vkládání materiálu do výhně")]
    [InlineData("chute-forge", 1, 0)]
    [InlineData("auto-forge", 1, 1)]
    [InlineData("auto-charcoal", 0, 1)]
    public async Task ForgeInput(string id, int ingots, int fuel)
    {
        await Line(Read(id), to: "forge");
        Seed(Start, 0, "charcoal");
        Seed(Start, 1, "ingot-copper");
        await Drive(Pipe);
        await World.Ticks(50);
        var forge = World.BlockEntityAt<BlockEntityForge>(End);
        Assert.Equal(ingots, forge.WorkItemSlot.StackSize);
        Assert.Equal(fuel == 1, forge.FuelLevel > 0);
        Assert.Equal(2 - ingots - fuel, Total(Start));
    }

    [AtlasTheory(DisplayName = "Kovářství a skladování · Výběr podle teploty")]
    [InlineData("forge-hot", 800)]
    [InlineData("paper-attributes/1", 1100)]
    public async Task ForgeTemperature(string id, int threshold)
    {
        await Line(Read(id), from: "forge");
        var slot = World.BlockEntityAt<BlockEntityForge>(Start).WorkItemSlot;
        slot.Itemstack = Stack("ingot-copper");
        void Heat(int temp)
        {
            slot.Itemstack.Collectible.SetTemperature(Game, slot.Itemstack, temp);
            slot.MarkDirty();
        }
        Heat(threshold - 10);
        await Drive(Pipe);
        await World.Ticks(30);
        Assert.Equal(0, Total(End));
        Heat(threshold + 50);
        await World.Until(() => Total(End, "ingot-copper") == 1, 120);
        Assert.True(slot.Empty);
    }

    [AtlasTheory(DisplayName = "Kovářství a skladování · Přenos přes truhlu a výběr receptu na kovadlině")]
    [InlineData("chute-anvil", false)]
    [InlineData("auto-anvil", false)]
    [InlineData("auto-bloom", true)]
    [InlineData("paper-inventory/1", false)]
    public async Task ForgeToAnvil(string id, bool bloom)
    {
        bool chest = id == "paper-inventory/1";
        await Line(Read(id), to: chest ? "chest" : "anvil-iron");
        if (chest)
        {
            Seed(Start, 0, "ingot-copper", 4);
            Seed(End, 1, "stick");
            await Drive(Pipe);
            await World.Ticks(30);
            Assert.Equal(4, Total(Start));
            Inv(End)[1].TakeOutWhole();
            Inv(End)[1].MarkDirty();
            await World.Ticks(40);
            Assert.Equal(1, Total(End, "ingot-copper"));
            return;
        }
        // A registered forge exports to a container. Feed the anvil through this buffer.
        var forge = P(0);
        Ground(forge);
        Put(forge, "forge");
        Put(P(1), "signalslink:managedchute-north-west");
        await World.Ticks(5);
        Apply(P(1), bloom ? "game:ironbloom" : Read("forge-hot"));
        Wire(Input, 0, P(1));
        var input = World.BlockEntityAt<BlockEntityForge>(forge).WorkItemSlot;
        var anvil = World.BlockEntityAt<BlockEntityAnvil>(End);
        input.Itemstack = Stack(bloom ? "ironbloom" : "ingot-copper");
        input.Itemstack.Collectible.SetTemperature(Game, input.Itemstack, bloom ? 1300 : 900);
        input.MarkDirty();
        await Drive(Pipe);
        if (!bloom)
        {
            await World.Ticks(25);
            Assert.Null(anvil.WorkItemStack);
            Assert.Equal(1, Total(Start, "ingot-copper"));
            input.Itemstack = Stack("ingot-copper");
            input.Itemstack.Collectible.SetTemperature(Game, input.Itemstack, 900);
            input.MarkDirty();
        }
        await World.Until(() => anvil.WorkItemStack != null, 120);
        Assert.True(input.Empty);
        Assert.Equal(0, Total(Start));
        Assert.NotNull(anvil.SelectedRecipe);
        Assert.Equal(bloom ? "ingot-iron" : "metalplate-copper", anvil.SelectedRecipe.Output.ResolvedItemstack.Collectible.Code.Path);
    }

    [AtlasTheory(DisplayName = "Kovářství a skladování · Doplnění koryta až po poslední porci")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefillTroughAfterLastPortion(bool sleeve)
    {
        const string feedFilter = "game:grain-*";
        const string troughCode = "trough-genericwood-small-ns";
        var source = sleeve ? P(4, 0, 3) : Start;
        if (sleeve)
        {
            PowerSource();
            Ground(source);
            Chest(source);
            Ground(End);
            Put(End, troughCode);
            var sender = P(3, 0, 3);
            Put(sender, "signalslink:sleevedamper-north-east");
            Put(Pipe, "signalslink:sleevedamper-north-east");
            await World.Ticks(5);
            Apply(Pipe, feedFilter);
            Link(sender, 2, Pipe, 2, LinkKind.Sleeve);
        }
        else await Line(feedFilter, to: troughCode);

        var trough = Assert.IsType<BlockEntityTrough>(Map.GetBlockEntity(End));
        Seed(End, 0, "grain-flax", 8);
        var sensor = P(5);
        Ground(sensor);
        Put(sensor, "signalslink:blocksensor-off-fwd-west-down");
        await World.Ticks(5);
        Apply(sensor, "inventoryEmpty\noutput 4");
        Wire(sensor, 1, Pipe);
        await Drive(sensor, 1);

        foreach (string feed in new[] { "grain-rye", "grain-flax", "grain-rye" })
        {
            for (int i = 0; i < 7; i++) Assert.True(trough.ConsumeOnePortion(null) > 0);
            await World.Ticks(25);
            Assert.Equal(1, Total(End));
            Assert.Equal(0, Signal(Pipe));

            Assert.True(trough.ConsumeOnePortion(null) > 0);
            Assert.Null(Inv(End)[0].Itemstack);
            // Hold back the supply until the eight-item request has reached the receiver.
            await World.Until(() => Signal(Pipe) == 4, 90);
            Seed(source, 0, feed, 8);
            await World.Until(() => Total(End, feed) == 8 && Signal(Pipe) == 0, 180);
            Assert.Equal(0, Total(source));
        }
    }

    [AtlasTheory(DisplayName = "Kovářství a skladování · Plnění speciálního cíle")]
    [InlineData("auto-crate", "crate", "ingot-copper")]
    [InlineData("auto-trough", "trough-genericwood-small-ns", "grain-rye")]
    [InlineData("anchor-charge", "signalslink:chunkanchor-off-north", "gear-temporal")]
    public async Task SpecialTarget(string id, string target, string code)
    {
        await Line(Read(id), to: target);
        Seed(Start, 0, "stick");
        Seed(Start, 1, code, code == "grain-rye" ? 8 : 1);
        if (id == "anchor-charge") Seed(Start, 2, code);
        await Drive(Pipe);
        await World.Ticks(60);
        Assert.Equal(1, Total(Start, "stick"));
        Assert.True(Inv(Start)[1].Empty);
        Assert.True(Total(End, code) > 0);
    }
}

