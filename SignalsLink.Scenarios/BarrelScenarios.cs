using Atlas.XUnit;
using signals.src;
using signals.src.hangingwires;
using signals.src.signalNetwork;
using SignalsLink.src.signals.hose;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.API.Server;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Sudy a výroba taninu")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class BarrelScenarios(ITestOutputHelper log) : HandbookScenario(log)
{
    private BlockPos At(int x, int y = 0) => World.Spawn.AddCopy(x, y + 3, 0);
    private BlockEntityBarrel Barrel => World.BlockEntityAt<BlockEntityBarrel>(At(0));
    private string BarrelPaper(string id, int? number = null) =>
        Paper("signalslink:handbooktext-vanilla-barrel", id, number);

    private void Power(BlockPos pos)
    {
        var wires = World.Api.ModLoader.GetModSystem<HangingWiresMod>();
        Assert.True(wires.TryToAddConnection(new WireConnection(new NodePos(At(-2), 0), new NodePos(pos, 0))));
    }

    private async Task Build(string paper, bool powered = true)
    {
        foreach (var x in new[] { -2, 0, 4 })
            World.SetBlock("game:rock-granite", At(x, -1));
        World.SetBlock("signals:blocksource-north-down", At(-2));
        World.SetBlock("game:barrel", At(0));
        World.SetBlock("signalslink:hosevalve-north-west", At(1));
        World.SetBlock("game:water-still-7", At(4));
        World.SetBlock("signalslink:hoseintake", At(4));
        await World.Ticks(5);
        var links = World.Api.ModLoader.GetModSystem<LinkNetworkMod>();
        Assert.Equal(LinkNetworkMod.AddResult.Added, links.TryToAddConnection(
            new LinkConnection(new NodePos(At(1), BlockEntityHoseValve.HOSE), new NodePos(At(4), 0))));
        World.BlockEntityAt<BlockEntityHoseValve>(At(1)).ConditionsText = paper;
        if (powered) Power(At(1));
    }

    [AtlasScenario(DisplayName = "Sudy a výroba taninu · Výroba slabého taninu", FreshWorld = true)]
    public async Task Handbook_Barrel_Tannin()
    {
        await Build(BarrelPaper("barrel-items", 2) + "\n\n" + BarrelPaper("barrel-seal"));
        var chest = World.Api.World.GetBlock(new AssetLocation("game:chest-east"));
        var stack = new ItemStack(chest);
        stack.Attributes.SetString("type", "normal-generic");
        World.Api.World.BlockAccessor.SetBlock(chest.Id, At(0, 2), stack);
        World.SetBlock("signalslink:managedchute-north-up", At(0, 1));
        await World.Ticks(60);
        Assert.True(Barrel.Inventory[1].Empty);
        Assert.Equal(15, World.BlockEntityAt<BlockEntityHoseValve>(At(1)).signalState);
        var source = World.BlockEntityAt<BlockEntityGenericTypedContainer>(At(0, 2)).Inventory;
        source[0].Itemstack = new ItemStack(World.Api.World.GetBlock(new AssetLocation("game:log-placed-oak-ud")), 5);
        source[0].MarkDirty();
        World.BlockEntityAt<BEManagedChute>(At(0, 1)).ConditionsText = BarrelPaper("barrel-items", 1);
        var fills = new List<int>();
        Barrel.Inventory.SlotModified += slot =>
        {
            if (slot == 1 && !Barrel.Inventory[1].Empty) fills.Add(Barrel.Inventory[1].StackSize);
        };
        Power(At(0, 1));
        await World.Until(() => Barrel.Inventory[0].StackSize == 5, 180);
        Assert.True(source[0].Empty);

        await World.Until(() => Barrel.Sealed, 650);
        Assert.Equal(5000, Barrel.Inventory[1].StackSize);
        Assert.Equal(Enumerable.Range(1, 10).Select(n => n * 500), fills.Distinct());
        World.Calendar.Add(25);
        await World.Until(() => !Barrel.Sealed, 300);
        Assert.True(Barrel.Inventory[0].Empty);
        Assert.Equal("game:weaktanninportion", Barrel.Inventory[1].Itemstack.Collectible.Code.ToString());
        Assert.Equal(5000, Barrel.Inventory[1].StackSize);
    }

    [AtlasScenario(DisplayName = "Sudy a výroba taninu · Plnění pouze prázdného sudu", FreshWorld = true)]
    public async Task Handbook_Barrel_FillOnlyIfEmpty()
    {
        await Build(BarrelPaper("barrel-liquid"));
        await World.Until(() => !Barrel.Inventory[1].Empty, 650);
        var liquid = Barrel.Inventory[1];
        Assert.Equal("game:waterportion", liquid.Itemstack.Collectible.Code.ToString());
        Assert.Equal(5000, liquid.StackSize);
        liquid.TakeOut(4000);
        liquid.MarkDirty();
        await World.Ticks(360);
        Assert.Equal(1000, liquid.StackSize);
    }

    [AtlasScenario(DisplayName = "Sudy a výroba taninu · Přečerpání do druhého sudu", FreshWorld = true)]
    public async Task Handbook_Barrel_DrainToSecondBarrel()
    {
        foreach (var x in new[] { -2, 0, 5 })
            World.SetBlock("game:rock-granite", At(x, -1));
        World.SetBlock("signals:blocksource-north-down", At(-2));
        World.SetBlock("game:barrel", At(0));
        World.SetBlock("game:barrel", At(5));
        World.SetBlock("signalslink:hosevalve-north-west", At(1));
        World.SetBlock("signalslink:hosevalve-north-east", At(4));
        await World.Ticks(5);
        var links = World.Api.ModLoader.GetModSystem<LinkNetworkMod>();
        Assert.Equal(LinkNetworkMod.AddResult.Added, links.TryToAddConnection(new LinkConnection(
            new NodePos(At(1), BlockEntityHoseValve.HOSE), new NodePos(At(4), BlockEntityHoseValve.HOSE))));
        World.BlockEntityAt<BlockEntityHoseValve>(At(1)).ConditionsText = BarrelPaper("barrel-empty");
        var source = World.BlockEntityAt<BlockEntityBarrel>(At(5)).Inventory[1];
        source.Itemstack = new ItemStack(World.Api.World.GetItem(new AssetLocation("game:waterportion")), 500);
        source.MarkDirty();
        await World.Ticks(30);
        Assert.Equal(500, source.StackSize);
        Assert.True(Barrel.Inventory[1].Empty);
        Power(At(1));
        await World.Until(() => source.Empty, 180);
        Assert.Equal(500, Barrel.Inventory[1].StackSize);
        Assert.Equal("game:waterportion", Barrel.Inventory[1].Itemstack.Collectible.Code.ToString());
    }

    [AtlasScenario(DisplayName = "Sudy a výroba taninu · Udržování 20 litrů vody", FreshWorld = true)]
    public async Task Handbook_WaterKeepTwenty()
    {
        await Build(Paper("signalslink:usageinfo-paperconditions-text", "paper-transfer", 5));
        var water = Barrel.Inventory[1];
        await World.Until(() => water.StackSize == 2000, 330);
        await World.Ticks(60);
        Assert.Equal(2000, water.StackSize);
        water.TakeOut(300);
        water.MarkDirty();
        await World.Until(() => water.StackSize == 2000, 180);
        await World.Ticks(60);
        Assert.Equal(2000, water.StackSize);
    }

    [AtlasTheory(DisplayName = "Sudy a výroba taninu · Výstup při dosažení hladiny", FreshWorld = true)]
    [InlineData(true, 2000, 15)]
    [InlineData(false, 1250, 1)]
    public async Task Handbook_WaterThreshold(bool valvePage, int threshold, int expected)
    {
        var paper = valvePage ? Paper("signalslink:block-handbooktext-hosevalve", "valve-output")
            : Paper("signalslink:usageinfo-paperconditions-text", "paper-quantity", 3);
        await Build(paper);
        var terminal = At(1).AddCopy(0, 0, 2);
        World.SetBlock("game:rock-granite", terminal.DownCopy());
        World.SetBlock("signals:connection-down", terminal);
        await World.Ticks(5);
        var wires = World.Api.ModLoader.GetModSystem<HangingWiresMod>();
        Assert.True(wires.TryToAddConnection(new WireConnection(new NodePos(At(1), 1), new NodePos(terminal, 0))));
        var network = World.Api.ModLoader.GetModSystem<SignalNetworkMod>();
        int Output() => network.GetDeviceAt(terminal)?.GetNodeAt(new NodePos(terminal, 0))?.value ?? -1;
        var water = Barrel.Inventory[1];
        await World.Ticks(30);
        Assert.True(water.Empty);
        foreach (var amount in new[] { threshold - 1, threshold, threshold + 1, threshold - 1 })
        {
            water.Itemstack = new ItemStack(World.Api.World.GetItem(new AssetLocation("game:waterportion")), amount);
            water.MarkDirty();
            await World.Ticks(30);
            Assert.Equal(amount, water.StackSize);
            Assert.Equal(amount >= threshold ? expected : 0, Output());
        }
    }

    [AtlasScenario(DisplayName = "Sudy a výroba taninu · Dávkování vody", FreshWorld = true)]
    public async Task Handbook_WaterBatch()
    {
        await Build(Paper("signalslink:block-handbooktext-hosevalve", "valve-batch"), powered: false);
        var wires = World.Api.ModLoader.GetModSystem<HangingWiresMod>();
        var valve = World.BlockEntityAt<BlockEntityHoseValve>(At(1));
        foreach (var strength in new[] { 3, 1 })
        {
            var resistor = At(0).AddCopy(0, 0, strength == 3 ? 2 : -2);
            var lever = resistor.AddCopy(2, 0, 0);
            World.SetBlock("game:rock-granite", lever.DownCopy());
            World.SetBlock("signals:knifeswitch-north-down-off", lever);
            World.SetBlock("game:rock-granite", resistor.DownCopy());
            World.SetBlock($"signals:blockresistor-{15 - strength}-east-down", resistor);
            await World.Ticks(5);
            Power(resistor);
            Assert.True(wires.TryToAddConnection(new WireConnection(new NodePos(resistor, 1), new NodePos(lever, 0))));
            Assert.True(wires.TryToAddConnection(new WireConnection(new NodePos(lever, 1), new NodePos(At(1), 0))));
            void Toggle() => World.BlockAt(lever).Activate(World.Api.World, new Caller(),
                new BlockSelection { Position = lever, Face = BlockFacing.UP });
            await World.Ticks(10);
            Toggle();
            await World.Ticks(15);
            Assert.Equal(strength, valve.signalState);
            await World.Ticks(60);
            Assert.Equal(strength == 3 ? 0 : 500, Barrel.Inventory[1].StackSize);
            Toggle();
            await World.Until(() => valve.signalState == 0, 120);
        }
    }
}
