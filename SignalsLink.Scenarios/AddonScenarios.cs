#if EXTRAS
using SignalsMachines.src.craftingmachine;
using SignalsTubes.src.circuit;
using SignalsTubes.src.copier;
using SignalsTubes.src.programtube;
using Atlas.XUnit;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Stroje, kopírka a úly")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Rozšíření")]
public class AddonScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    [AtlasScenario(DisplayName = "Stroje, kopírka a úly · Výměna desek a detekce plného úlu")]
    public async Task Honey()
    {
        const string frame="orekiwoofsbeehives:beehiveframe-";
        await Line(Read("beehive-refill")+"\n\n"+Read("beehive-full"),to:"orekiwoofsbeehives:beehive-north",monitor:true);
        for(int i=0;i<7;i++) Seed(End,i,frame+"filled");
        Seed(Start,0,frame+"empty");
        await Drive(Pipe);
        await World.Ticks(60);
        Assert.Equal(0,Total(Start));
        Assert.Equal(0,Signal(Terminal));
        int last=Enumerable.Range(0,Inv(End).Count).Single(i=>Inv(End)[i].Itemstack?.Collectible.Code.Path=="beehiveframe-empty");
        Seed(End,last,frame+"filled");
        await World.Until(()=>Signal(Terminal)==15,90);
        Chest(P(6));
        Put(P(5),"signalslink:managedchute-north-west");
        await World.Ticks(5);
        Apply(P(5),Read("beehive-collect"));
        await Drive(P(5));
        await World.Until(()=>Total(P(6),"beehiveframe-filled")==8,150);
        Assert.Equal(0,Signal(Terminal));
    }

    [AtlasScenario(DisplayName = "Stroje, kopírka a úly · Kopírování programu do prázdné elektronky")]
    public async Task Copy()
    {
        await Line(Read("copier-auto"),to:"signalstubes:tubecopier-north");
        var be=World.BlockEntityAt<BETubeCopier>(End);
        Assert.True(be.AddCharge(new DummySlot(Stack("gear-temporal")),null));
        var tube=Stack("signalstubes:programtube-blue");
        var sample=new CircuitProgram { NodeCount=2, Pins={Pin.Input(0,0),Pin.Output(1,1)}, Links={new SignalsTubes.src.circuit.Link(0,1,1)} };
        tube.Attributes.SetString(ProgramCodec.AttributeKey,ProgramCodec.ToJson(sample));
        Assert.NotNull(TubeProgram.Get(tube,World.Api));
        Seed(End,0,tube);
        Seed(Start,0,"signalstubes:programtube-blue");
        Chest(P(6));
        Put(P(5),"signalslink:managedchute-north-west");
        await World.Ticks(5);
        Apply(P(5),Read("copier-auto/2"));
        await Drive(P(5));
        await Drive(Pipe);
        await World.Until(()=>!Inv(End)[1].Empty,120);
        Assert.True(TubeProgram.IsBlank(Inv(End)[1].Itemstack));
        await Drive(End);
        await World.Until(()=>Total(P(6))==1,260);
        Assert.True(Inv(End)[1].Empty);
        Assert.Same(tube,Inv(End)[0].Itemstack);
        Assert.Equal(ProgramCodec.ToJson(sample),ProgramCodec.ToJson(TubeProgram.Get(Inv(P(6))[0].Itemstack,World.Api)));
    }

    [AtlasTheory(DisplayName = "Stroje, kopírka a úly · Příprava dávek ve výrobním stroji")]
    [InlineData("machine-transfer",4,1)]
    [InlineData("machine-recipe/1",8,0)]
    [InlineData("machine-recipe/1",12,3)]
    [InlineData("machine-recipe/2",8,2)]
    [InlineData("machine-recipe/2",16,3)]
    [InlineData("machine-recipe/3",8,0)]
    [InlineData("machine-recipe/3",16,4)]
    [InlineData("machine-fill",4,1)]
    [InlineData("paper-special/3",4,1)]
    [InlineData("paper-special/3",0,2)]
    public async Task Recipe(string id,int pulp,int batches)
    {
        var bottom=End.DownCopy();
        await Line(Read(id),to:null);
        Ground(bottom);
        Put(bottom,"signalsmachines:craftingmachine-north");
        var be=World.BlockEntityAt<BECraftingMachine>(bottom);
        await Drive(bottom,15,4);
        await Drive(bottom,15,5);
        await World.Until(()=>be.DoorFullyOpen(4) && be.DoorFullyOpen(5),100);
        Seed(Start,0,"sieve-linen");
        if(id=="paper-special/3")
        {
            Seed(Start,2,"axe-felling-iron");
            Seed(Start,3,"log-placed-oak-ud",4);
        }
        Seed(Start,1,"pulp-linen",pulp==0?4:pulp);
        if(id=="machine-fill") Seed(bottom,9,"paper-parchment");
        await Drive(Pipe,id=="paper-special/3"?(pulp==0?2:1):15);
        if(id=="machine-fill")
        {
            await World.Ticks(40);
            Assert.Equal(0,be.OccupiedCells);
            Chest(P(6));
            Put(P(5),"signalslink:managedchute-north-west");
            await World.Ticks(5);
            Apply(P(5),Read("machine-transfer/2"));
            await Drive(P(5));
            await World.Until(()=>Total(P(6),"paper-parchment")==1,100);
        }
        await World.Ticks(60);
        Assert.Equal(batches>0?2:0,be.OccupiedCells);
        if(pulp==0)
        {
            Assert.Equal(2,Total(bottom,"log-placed-oak-ud"));
            Assert.Equal(1,Total(bottom,"axe-felling-iron"));
            Assert.NotNull(be.Recipe);
            return;
        }
        Assert.Equal(batches*4,Total(bottom,"pulp-linen"));
        Assert.Equal(pulp-4*batches,Total(Start,"pulp-linen"));
        if(batches>0)
        {
            Assert.Equal(1,Total(bottom,"sieve-linen"));
            Assert.NotNull(be.Recipe);
        }
    }
}
#endif
