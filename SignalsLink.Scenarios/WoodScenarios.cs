#if SCENARIO_WOOD
using Atlas.XUnit;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Štípačka")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Štípačka")]
public class WoodScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    [AtlasScenario(DisplayName = "Štípačka · Doplnění špalku a výměna hlavy štípačky")]
    public async Task Chop()
    {
        await Line(Read("chopper-logs")+"\n\n"+Read("chopper-head"),to:null);
        var bottom=End.DownCopy();
        Ground(bottom);
        Put(bottom,"immersivewoodworking:chopper-frame-west");
        var chopper=Map.GetBlockEntity(bottom);
        var state=new Vintagestory.API.Datastructures.TreeAttribute();
        chopper.ToTreeAttributes(state);
        foreach(var part in new[]{"hasDrive","hasArm","hasBed"}) state.SetBool(part,true);
        chopper.FromTreeAttributes(state,Game);
        chopper.GetType().GetMethod("PlaceFootprintGhosts").Invoke(chopper,null);
        Assert.NotNull(Map.GetBlockEntity(End));
        Seed(Start,0,"log-placed-oak-ud",8);
        Seed(Start,1,"immersivewoodworking:chopperhead-copper");
        Seed(Start,2,"immersivewoodworking:chopperhead-copper");
        await Drive(Pipe);
        await World.Ticks(90);

        var slots=Assert.IsAssignableFrom<IInventory>(chopper.GetType().GetProperty("Inventory")?.GetValue(chopper));
        Assert.Equal(1,slots[0].StackSize);
        Assert.Equal("chopperhead-copper",Assert.IsType<ItemStack>(chopper.GetType().GetProperty("HeadStack").GetValue(chopper)).Collectible.Code.Path);
        Assert.Equal(8,Total(Start));
        slots[0].TakeOutWhole();
        slots[0].MarkDirty();
        await World.Until(()=>slots[0].StackSize==1,120);
        Assert.Equal(7,Total(Start));
    }

}
#endif
