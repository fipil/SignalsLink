using Atlas.XUnit;
using SignalsLink.src.signals.igniter;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Ohniště a kotle")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class HeatScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    [AtlasTheory(DisplayName = "Ohniště a kotle · Stavba ohniště nebo doplnění kotle")]
    [InlineData("firepit-build")]
    [InlineData("paper-ground/3")]
    [InlineData("boiler-fuel")]
    public async Task Tinder(string id)
    {
        bool boiler = id == "boiler-fuel";
        await Line(Read(id), to: boiler ? "verticalboiler-north" : null);
        Seed(Start, 0, "firewood", boiler ? 10 : 4);
        Seed(Start, 1, "drygrass");
        await Drive(Pipe);
        await World.Ticks(130);
        Assert.True(Inv(Start)[1].Empty);
        if (boiler)
        {
            var target = World.BlockEntityAt<BlockEntityBoiler>(End);
            Assert.Equal(5, target.firepitStage);
            Assert.Equal(8, target.fuelHours);
            Assert.Equal(6, Total(Start));
            target.fuelHours = 6;
            await World.Until(() => target.fuelHours == 8, 120);
            Assert.Equal(5, Total(Start));
        }
        else
        {
            Assert.NotNull(World.BlockEntityAt<BlockEntityFirepit>(End));
            Assert.Equal(0, Total(Start));
        }
    }

    [AtlasTheory(DisplayName = "Ohniště a kotle · Zapálení ohniště a detekce hoření")]
    [InlineData("firepit-ignite")]
    [InlineData("igniter-firepit")]
    [InlineData("paper-state/1")]
    public async Task StartFire(string id)
    {
        await Line(Read("firepit-fuel") + "\n\n" + Read(id), to: "firepit-cold", monitor: true);
        var spark = End.EastCopy();
        Ground(spark);
        Put(spark, "signalslink:igniter-fwd-west-down");
        await World.Ticks(5);
        var igniter = World.BlockEntityAt<BEIgniter>(spark);
        igniter.SetCurrentCharge(10000);
        Wire(Pipe, 3, spark);
        Assert.Equal(0, Signal(Terminal));
        Seed(Start, 0, "firewood", 8);
        await Drive(Pipe);
        await World.Until(() => Signal(Terminal) == 1, 150);
        var fire = World.BlockEntityAt<BlockEntityFirepit>(End);
        await World.Until(() => fire.IsBurning, 200);
        await World.Until(() => Signal(Terminal) == 0 && fire.Inventory[0].StackSize == 4, 160);
        Assert.True(igniter.GetCurrentCharge() < 10000);
        Apply(Pipe, Read("firepit-burning"));
        await World.Until(() => Signal(Terminal) == 1, 120);
    }

    [AtlasScenario(DisplayName = "Ohniště a kotle · Výstup po vychladnutí ohniště")]
    public async Task Cooling()
    {
        await Line(Read("paper-state/2"), to: "firepit-extinct", monitor: true);
        var fire = World.BlockEntityAt<BlockEntityFirepit>(End);
        fire.furnaceTemperature = 350;
        await World.Ticks(30);
        Assert.Equal(0, Signal(Terminal));
        fire.furnaceTemperature = 160;
        await World.Until(() => Signal(Terminal) == 1, 120);
    }

    [AtlasScenario(DisplayName = "Ohniště a kotle · Dávkování surovin do hrnce")]
    public async Task PotIngredients()
    {
        await Line(Read("firepit-cook"), to: "firepit-cold");
        Seed(Start, 0, "vegetable-carrot", 6);
        Seed(Start, 1, "vegetable-turnip", 6);
        Seed(Start, 2, "claypot-blue-fired");
        await Drive(Pipe);
        await World.Ticks(130);
        Assert.Equal("claypot-blue-fired", Inv(End)[1].Itemstack.Collectible.Code.Path);
        Assert.Equal(4, Inv(End)[3].StackSize);
        Assert.Equal(4, Inv(End)[4].StackSize);
        Assert.Equal(4, Total(Start));
    }
}

