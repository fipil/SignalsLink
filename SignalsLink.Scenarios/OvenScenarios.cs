using SignalsLink.src.signals.igniter;
using Atlas.XUnit;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Koksovací pec")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class OvenScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    [AtlasScenario(DisplayName = "Koksovací pec · Naplnění pece, zapálení a odvoz koksu")]
    public async Task Coke()
    {
        PowerSource();
        var pile = P(5, 0, 4);
        var roof = pile.UpCopy();
        var spark = pile.SouthCopy().WestCopy();
        for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
                for (int z = -1; z <= 1; z++)
                {
                    var pos = pile.AddCopy(x, y, z);
                    if (!pos.Equals(pile)) Put(pos, "claybricks-good-fire");
                }
        Put(pile.SouthCopy(), "cokeovendoor-closed-south");
        Put(spark, "signalslink:igniter-fwdright-north-down");
        Put(roof, "signalslink:refractorydamper-fire-down-north");
        var source = P(4, 4);
        var valve = P(5, 4);
        Chest(source);
        Put(valve, "signalslink:sleevedamper-north-west");
        await Monitor(roof, 1);
        var igniter = World.BlockEntityAt<BEIgniter>(spark);
        igniter.SetCurrentCharge(10000);
        Link(valve, 2, roof, 2, LinkKind.Sleeve);
        Apply(roof, Read("cokeoven-fill") + "\n\n" + Read("cokeoven-ignite"));
        Seed(source, 0, "ore-bituminouscoal", 16);
        Wire(roof, 1, spark);
        await Drive(roof);
        await World.Until(() => Total(source) == 0, 240);
        var coal = World.BlockEntityAt<BlockEntityCoalPile>(pile);
        Assert.Equal(16, coal.inventory[0].StackSize);
        await World.Until(() => coal.IsBurning && Signal(Terminal) == 0, 220);
        Assert.True(igniter.GetCurrentCharge() < 10000);
        Apply(roof, Read("refractory-fill"));
        await World.Until(() => Signal(Terminal) == 1, 100);
        Apply(roof, Read("cokeoven-burning"));
        await World.Ticks(30);
        Assert.Equal(1, Signal(Terminal));
        World.Calendar.Add(13);
        await World.Until(() => !coal.IsBurning, 350);
        Assert.Equal("coke", coal.inventory[0].Itemstack.Collectible.Code.Path);
        int amount = coal.inventory[0].StackSize;
        await World.Until(() => Signal(Terminal) == 0, 100);
        var unload = Read("cokeoven-unload");
        Assert.Equal(unload, Read("auto-coke"));
        Apply(valve, unload);
        await Drive(valve);
        await World.Until(() => Total(source, "coke") == amount, 170);
    }
}

