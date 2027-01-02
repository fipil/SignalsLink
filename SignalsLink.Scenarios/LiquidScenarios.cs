using Atlas.XUnit;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Ventily a kapaliny")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class LiquidScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    private BlockPos Valve => End.EastCopy();
    private async Task Water(string paper)
    {
        var inlet = P(8);
        Ground(inlet);
        Put(Valve, "signalslink:hosevalve-north-west");
        Put(inlet, "water-still-7");
        Put(inlet, "signalslink:hoseintake");
        await World.Ticks(5);
        Link(Valve, 2, inlet, 0, LinkKind.Hose);
        Apply(Valve, paper);
        await Drive(Valve);
    }

    [AtlasTheory(DisplayName = "Ventily a kapaliny · Plnění a uzavření sudu")]
    [InlineData("paper-devices/2", 400)]
    [InlineData("paper-inventory/3", 500)]
    [InlineData("paper-output/3", 5000)]
    public async Task Barrel(string id, int amount)
    {
        PowerSource();
        Ground(End);
        Put(End, "barrel");
        var barrel = World.BlockEntityAt<BlockEntityBarrel>(End);
        var fills = new List<int>();
        barrel.Inventory.SlotModified += i =>
        {
            if (i == 1 && !barrel.Inventory[1].Empty) fills.Add(barrel.Inventory[1].StackSize);
        };
        if (amount == 5000) Seed(End, 0, "log-placed-oak-ud", 5);
        await Water(Read(id));
        if (amount == 500)
        {
            await World.Ticks(60);
            Assert.Empty(fills);
            Seed(End, 0, "log-placed-oak-ud");
            await World.Until(() => fills.Distinct().Count() >= 2, 180);
            Assert.Equal(new[] { 500, 1000 }, fills.Distinct().Take(2));
            return;
        }
        await World.Until(() => barrel.Inventory[1].StackSize == amount, 650);
        if (amount == 5000) await World.Until(() => barrel.Sealed, 120);
        await World.Ticks(40);
        Assert.Equal(amount, barrel.Inventory[1].StackSize);
    }

    [AtlasScenario(DisplayName = "Ventily a kapaliny · Položení a naplnění vědra")]
    public async Task PlacedBucket()
    {
        await Line(Read("bucket-place"), to: null);
        Seed(Start, 0, "woodbucket");
        await Drive(Pipe);
        await World.Until(() => Total(Start) == 0, 120);
        var bucket = Assert.IsAssignableFrom<BlockLiquidContainerBase>(Map.GetBlock(End));
        await Water(Read("bucket-place/2"));
        await World.Ticks(100);
        Assert.Equal(500, bucket.GetContent(End).StackSize);
    }

    private ItemStack Bucket(int portions = 0)
    {
        var bucket = Stack("woodbucket");
        if (portions > 0) ((BlockLiquidContainerBase)bucket.Block).SetContent(bucket, Stack("spiritportion-apple", portions));
        return bucket;
    }
    private int Contents()
    {
        var bucket = Inv(End)[1].Itemstack;
        return ((BlockLiquidContainerBase)bucket.Block).GetContent(bucket)?.StackSize ?? 0;
    }

    [AtlasTheory(DisplayName = "Ventily a kapaliny · Oddělení chladicí vody a vědra")]
    [InlineData("valve-bucket/2", false)]
    [InlineData(null, true)]
    [InlineData("condenser-water", false)]
    public async Task Fill(string id, bool bucket)
    {
        PowerSource();
        Ground(End);
        Put(End, "condenser-north");
        Seed(End, 1, Bucket());
        // Keep the slot-2 filling regression test independent of the distillation guide.
        await Water(bucket ? "game:water-*\ntarget 2 ifEmpty\namount 5" : Read(id));
        await World.Ticks(110);
        Assert.Equal(bucket ? 500 : 0, Contents());
        Assert.Equal(bucket, Inv(End)[0].Empty);
    }

    [AtlasScenario(DisplayName = "Ventily a kapaliny · Dvě hadice na jednom ventilu kondenzátoru")]
    public async Task SharedCondenserValve()
    {
        PowerSource();
        Ground(End);
        Put(End, "condenser-north");
        Seed(End, 1, Bucket(500));
        Ground(Start);
        Put(Start, "barrel");
        Put(Pipe, "signalslink:hosevalve-north-west");
        await World.Ticks(5);
        Apply(Pipe, Read("valve-bucket"));
        await Water(Read("valve-bucket/2"));
        Link(Pipe, 2, Valve, 2, LinkKind.Hose);
        await Drive(Pipe);
        await World.Ticks(150);
        Assert.Equal(500, Total(Start, "spiritportion-apple"));
        Assert.Equal(0, Contents());
        Assert.True(Total(End, "waterportion") > 0);
    }

    [AtlasTheory(DisplayName = "Ventily a kapaliny · Odsávání z vědra kondenzátoru")]
    [InlineData("valve-bucket")]
    [InlineData("condenser-drain")]
    public async Task Drain(string id)
    {
        PowerSource();
        Ground(End);
        Put(End, "condenser-north");
        Seed(End, 1, Bucket(500));
        Seed(End, 0, "waterportion", 200);
        Ground(Start);
        Put(Start, "barrel");
        Put(Pipe, "signalslink:hosevalve-north-west");
        Put(Valve, "signalslink:hosevalve-north-west");
        await World.Ticks(5);
        Apply(Pipe, Read(id));
        Link(Pipe, 2, Valve, 2, LinkKind.Hose);
        await Drive(Pipe);
        await World.Ticks(90);
        Assert.Equal(500, Total(Start, "spiritportion-apple"));
        Assert.Equal(0, Contents());
        Assert.Equal(200, Total(End, "waterportion"));
    }
}

