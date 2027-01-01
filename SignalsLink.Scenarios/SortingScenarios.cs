using Atlas.XUnit;
using SignalsLink.src.signals.link;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Třídění a rozbočovače")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class SortingScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    private BlockPos Bin(int i) => P(3, 0, i * 3);
    private BlockPos Head(int i) => P(4, 0, i * 3);

    private async Task Route(bool water, params string[] texts)
    {
        PowerSource();
        for (int i = 0; i < texts.Length; i++)
        {
            Ground(Bin(i));
            if (water) Put(Bin(i), "barrel");
            else Chest(Bin(i));
            var part = water ? (i == 0 ? "hosevalve" : "hosejunction") : (i == 0 ? "sleevedamper" : "sleevejunction");
            Put(Head(i), $"signalslink:{part}-north-west");
        }
        await World.Ticks(5);
        for (int i = 0; i < texts.Length; i++)
        {
            Apply(Head(i), texts[i]);
            if (i > 0) Link(Head(i - 1), i == 1 ? 2 : 1, Head(i), 0, water ? LinkKind.Hose : LinkKind.Sleeve);
        }
    }

    [AtlasTheory(DisplayName = "Třídění a rozbočovače · Třídění předmětů")]
    [InlineData("junction-example")]
    [InlineData("paper-sort")]
    [InlineData("damper-sort")]
    public async Task SortSolids(string section)
    {
        bool all = section == "junction-example";
        if (all) await Route(false, Read("junction-example/1"), Read("junction-example/2"),
            Read("junction-example/3"), Read("junction-example/4"));
        else await Route(false, Read(section), Read("paper-sort/2"), Read("paper-sort/3"));
        Seed(Bin(0), 0, "ingot-tin", 2);
        Seed(Bin(0), 1, "stick", 3);
        Seed(Bin(0), 2, "ingot-copper", 4);
        await Drive(Head(0));
        await World.Until(() => Total(Bin(1), "ingot-copper") == 4 && Total(Bin(2), "ingot-tin") == 2, 200);
        await World.Ticks(35);
        Assert.Equal(4, Total(Bin(1)));
        Assert.Equal(2, Total(Bin(2)));
        Assert.Equal(3, Total(Bin(all ? 3 : 0), "stick"));
        Assert.Equal(all ? 0 : 3, Total(Bin(0)));
    }

    [AtlasScenario(DisplayName = "Třídění a rozbočovače · Udržování zásob přes rozbočovač")]
    public async Task KeepAtJunction()
    {
        await Route(false, Read("damper-sort"), Read("junction-target"));
        Seed(Bin(0), 0, "ingot-copper", 9);
        await Drive(Head(0));
        await World.Ticks(60);
        Assert.Equal(4, Inv(Bin(1))[2].StackSize);
        Assert.Equal(5, Total(Bin(0)));
    }

    [AtlasTheory(DisplayName = "Třídění a rozbočovače · Rozdělení vody mezi nádoby")]
    [InlineData("hosejunction-example/1")]
    [InlineData("paper-sort/4")]
    [InlineData("valve-sort")]
    public async Task SortWater(string id)
    {
        await Route(true, Read(id), Read("hosejunction-example/2"), Read("hosejunction-example/3"));
        Seed(Bin(0), 1, "waterportion", 1200);
        await Drive(Head(0));
        await World.Until(() => Total(Bin(0)) == 0, 240);
        Assert.Equal(500, Total(Bin(1), "waterportion"));
        Assert.Equal(700, Total(Bin(2), "waterportion"));
        Inv(Bin(1))[1].TakeOut(200);
        Inv(Bin(1))[1].MarkDirty();
        Seed(Bin(0), 1, "waterportion", 200);
        await World.Until(() => Total(Bin(1)) == 500, 120);
        Assert.Equal(700, Total(Bin(2)));
    }

    [AtlasTheory(DisplayName = "Třídění a rozbočovače · Přenos rukávem")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sleeve(bool ground)
    {
        PowerSource();
        Ground(Bin(0));
        Chest(Bin(0));
        Put(Head(0), "signalslink:sleevedamper-north-west");
        var receiver = Head(1);
        if (ground)
        {
            Ground(receiver);
            Ground(receiver.EastCopy());
            Put(receiver, "signalslink:sleevedamperstand-north-east");
        }
        else
        {
            Ground(Bin(1));
            Chest(Bin(1));
            Put(receiver, "signalslink:sleevedamper-north-west");
        }
        await World.Ticks(5);
        Apply(receiver, Read(ground ? "damper-ground" : "damper-transfer"));
        Link(Head(0), 2, receiver, 2, LinkKind.Sleeve);
        Seed(Bin(0), 0, ground ? "ingot-copper" : "resin", 3);
        Seed(Bin(0), 1, "resin", 4);
        await Drive(receiver);
        await World.Until(() => Inv(Bin(0))[0].Empty, 120);
        Assert.Equal(4, Total(Bin(0)));
        if (ground) Assert.Equal(3, World.BlockEntityAt<BlockEntityGroundStorage>(receiver.EastCopy()).Inventory.Sum(s => s.StackSize));
        else Assert.Equal(3, Inv(Bin(1))[1].StackSize);
    }
}
