using Atlas.XUnit;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Podmínky na pergamenu")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class RuleScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    [AtlasTheory(DisplayName = "Podmínky na pergamenu · Volba sekce podle signálu")]
    [InlineData(1, 4, 0, 1)]
    [InlineData(2, 8, 1, 0)]
    public async Task Sections(int power, int resin, int sticks, int metal)
    {
        await Line(Read("paper-structure"));
        Seed(Start, 0, "resin", 8);
        Seed(Start, 1, "stick");
        Seed(Start, 2, "ingot-copper");
        await Drive(Pipe, power);
        await World.Ticks(85);
        Assert.Equal(resin, Total(Start, "resin"));
        Assert.Equal(sticks, Total(Start, "stick"));
        Assert.Equal(metal, Total(Start, "ingot-copper"));
        Assert.Equal(10, Total(Start) + Total(End));
    }

    [AtlasTheory(DisplayName = "Podmínky na pergamenu · Aktivace podmínky podle síly signálu")]
    [InlineData(1, "firewood")]
    [InlineData(2, "resin")]
    public async Task When(int power, string expected)
    {
        await Line(Read("paper-when/3"));
        Seed(Start, 0, "resin");
        Seed(Start, 1, "firewood");
        await Drive(Pipe, power);
        await World.Ticks(60);
        Assert.Equal(1, Total(End));
        Assert.Equal(1, Total(End, expected));
    }

    [AtlasTheory(DisplayName = "Podmínky na pergamenu · První vyhovující pravidlo")]
    [InlineData(4, "firewood")]
    [InlineData(5, "resin")]
    [InlineData(20, "resin")]
    [InlineData(21, "firewood")]
    public async Task FirstMatch(int count, string expected)
    {
        await Line(Read("paper-blocks"));
        Seed(Start, 0, "firewood");
        Seed(Start, 1, "resin", count);
        await Drive(Pipe, 1);
        await World.Until(() => Total(End) > 0, 100);
        Assert.Equal(expected, Inv(End)[0].Itemstack.Collectible.Code.Path);
    }

    [AtlasScenario(DisplayName = "Podmínky na pergamenu · Pořadí přenosu a měření")]
    public async Task SeparateOutput()
    {
        await Line(Read("paper-order"), monitor: true);
        await World.Until(() => Signal(Terminal) == 2, 90);
        Seed(Start, 0, "firewood", 1);
        await Drive(Pipe, 1);
        await World.Until(() => Signal(Terminal) == 15 && Total(End) > 0, 100);
        Assert.Equal(1, Total(End));
        Seed(End, 0, (ItemStack)null);
        await World.Until(() => Signal(Terminal) == 2, 100);
    }

    [AtlasTheory(DisplayName = "Podmínky na pergamenu · Výběr podle opotřebení nástroje")]
    [InlineData("paper-attributes/3", true)]
    [InlineData("paper-attributes/4", false)]
    public async Task Durability(string id, bool healthy)
    {
        await Line(Read(id));
        var axe = Stack("axe-felling-iron");
        int max = axe.Collectible.GetMaxDurability(axe);
        Assert.True(max >= 200);
        int limit = healthy ? (int)Math.Ceiling(max * .75) : 20;
        foreach (int i in new[] { 0, 1 })
        {
            var tool = axe.Clone();
            tool.Attributes.SetInt("durability", limit - i);
            Seed(Start, i, tool);
        }
        await Drive(Pipe);
        await World.Ticks(65);
        Assert.Equal(1, Total(End));
        Assert.Equal(healthy ? limit : 19, Inv(End)[0].Itemstack.Attributes.GetInt("durability"));
    }

    [AtlasScenario(DisplayName = "Podmínky na pergamenu · Přítomnost předmětu v cíli")]
    public async Task NonEmpty()
    {
        await Line(Read("paper-inventory/2"), monitor: true);
        await World.Ticks(35);
        Assert.Equal(0, Signal(Terminal));
        Seed(End, 3, "resin");
        await World.Until(() => Signal(Terminal) == 1, 100);
        Seed(End, 3, (ItemStack)null);
        await World.Until(() => Signal(Terminal) == 0, 100);
    }

    [AtlasScenario(DisplayName = "Podmínky na pergamenu · Doplnění do požadovaného množství")]
    public async Task Keep()
    {
        await Line(Read("paper-devices"));
        Seed(Start, 0, "firewood", 10);
        Seed(End, 3, "firewood", 2);
        await Drive(Pipe);
        await World.Ticks(80);
        Assert.Equal(4, Total(End));
        Assert.Equal(8, Total(Start));
    }

    [AtlasScenario(DisplayName = "Podmínky na pergamenu · Měření slotu a výchozí výstup senzoru")]
    public async Task Sensor()
    {
        PowerSource();
        Chest(End);
        Ground(Pipe);
        Put(Pipe, "signalslink:blocksensor-off-fwd-east-down");
        await Monitor(Pipe, 1);
        Apply(Pipe, Read("sensor-paper"));
        Seed(End, 3, "firewood");
        await Drive(Pipe);
        await World.Until(() => Signal(Terminal) == 4, 100);
        Apply(Pipe, Read("paper-output/2"));
        await World.Until(() => Signal(Terminal) == 0, 100);
        for (int i = 0; i < 8; i++) Seed(End, i, "resin", Stack("resin").Collectible.MaxStackSize);
        await World.Until(() => Signal(Terminal) > 0, 100);
        await World.Ticks(25);
        int value = Signal(Terminal);
        Apply(Pipe, "");
        await World.Ticks(40);
        Assert.Equal(value, Signal(Terminal));
    }
}

