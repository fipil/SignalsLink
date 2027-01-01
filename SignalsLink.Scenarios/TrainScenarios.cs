#if EXTRAS
using SignalsLink.src.signals.cargo;
using SignalsLink.src.signals.paperConditions;
using SignalsLink.src.signals.vehicle;
using SignalsLink.YTT.src;
using SignalsLink.YTT.src.train;
using Vintagestory.API.Common.Entities;
using Atlas.XUnit;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Železnice a Hradlař")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Rozšíření")]
public class TrainScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    private BlockPos Dock=>P(4,0,6);

    [AtlasTheory(DisplayName = "Železnice a Hradlař · Výběr soupravy a přenos nákladu")]
    [InlineData("train-cargo","sgwagon_boxcar","boxcar")]
    [InlineData("signalman-unload","sgwagon_boxcar","boxcar")]
    [InlineData("train-filter/1","sgwagon_boxcar","north5")]
    [InlineData("train-filter/2","sgwagon_fridge","fridge")]
    [InlineData("train-filter/3","sgwagon_fridge","ice")]
    [InlineData("train-yard/1","minecart","cart")]
    [InlineData("train-yard/2","minecart","cart")]
    [InlineData("train-name","sglocomotive-standard","Expres")]
    [InlineData("stoker-supply","sglocomotive-standard","engine")]
    public async Task Train(string id,string vehicle,string filter)
    {
        Assert.True(World.Api.ModLoader.GetModSystem<SignalsLinkYttMod>().Enabled);
        PowerSource();
        Ground(Dock);
        Put(Dock,"signalslink:manageddock-oak");
        await World.Ticks(5);
        var registry=World.Api.ModLoader.GetModSystem<CargoHolderRegistry>();
        var paper=Read(id);
        Apply(Dock,paper);
        var errors=new List<PaperConditionError>();
        var section=PaperConditionsParser.Parse(paper,errors).Sections.First();
        var tokens=section.SourceTokens.FirstOrDefault()=="train"?section.SourceTokens:section.TargetTokens;
        Assert.True(registry.TryResolve(tokens,section.Header,new PaperErrorSink(errors),out var request));
        var selector=Assert.IsType<TrainSelector>(request.Selector);
        switch(filter)
        {
            case "north5": Assert.Equal(BlockFacing.NORTH,selector.Direction); Assert.Equal(5,selector.Distance); break;
            case "fridge": Assert.Equal(BlockFacing.SOUTH,selector.Direction); Assert.Equal(2,selector.WagonIndex); Assert.Equal("fridge",selector.Kind); break;
            case "ice": Assert.True(selector.IceOnly); break;
            case "engine": Assert.True(selector.EngineOnly); break;
            case "Expres": Assert.Equal(filter,selector.Name); break;
            default: Assert.Equal(filter,selector.Kind); break;
        }
        var pos=filter=="north5"?Dock.NorthCopy(5):Dock.SouthCopy(2);
        Ground(pos);
        var entity=Game.ClassRegistry.CreateEntity(Game.GetEntityType(new AssetLocation("yangtransport:"+vehicle)));
        entity.Pos.SetPos(pos.X+.5,pos.Y,pos.Z+.5);
        Game.SpawnEntity(entity);
        Entity partner=null;
        try
        {
            await World.Ticks(8);
            Assert.True(TrainCargoHolderFinder.IsVehicle(entity));
            if(filter=="cart")
            {
                var hooks=entity.GetBehavior<EntityBehaviorAttachable>();
                var bag=Stack("chest-east");
                bag.Attributes.SetString("type","normal-generic");
                hooks.Inventory[0].Itemstack=bag;
                hooks.storeInv();
            }
            if(filter is "fridge" or "Expres")
            {
                Assert.False(request.Finder.TryFind(Game,Dock,selector,out _));
                string second=filter=="Expres"?"sgwagon_boxcar":vehicle;
                partner=Game.ClassRegistry.CreateEntity(Game.GetEntityType(new AssetLocation("yangtransport:"+second)));
                var next=pos.SouthCopy(3);
                Ground(next);
                partner.Pos.SetPos(next.X+.5,next.Y,next.Z+.5);
                Game.SpawnEntity(partner);
                await World.Ticks(6);
                if(filter=="Expres") SignalsLink.YTT.src.trainname.TrainName.Write(entity,"Expres","test","Atlas");
                // Two stationary vehicles using YTT's saved convoy identity and ordering.
                entity.Attributes.SetLong("convoyHeadId",entity.EntityId);
                partner.Attributes.SetLong("convoyHeadId",entity.EntityId);
                entity.Attributes.SetInt("convoyIndex",0);
                partner.Attributes.SetInt("convoyIndex",1);
            }
            Assert.True(request.Finder.TryFind(Game,Dock,selector,out var holder));
            var inv=holder.Holds.First().Inventory;
            if(filter=="fridge") Assert.EndsWith(" "+partner.EntityId,holder.Holds.First().Code);
            if(id=="train-cargo")
            {
                partner=Game.ClassRegistry.CreateEntity(Game.GetEntityType(new AssetLocation("yangtransport:sglocomotive-standard")));
                var next=pos.SouthCopy(3);
                Ground(next);
                partner.Pos.SetPos(next.X+.5,next.Y,next.Z+.5);
                Game.SpawnEntity(partner);
                await World.Ticks(6);
                Seed(Dock,1,"charcoal",20);
            }
            bool load=filter is "engine" or "ice" or "fridge" || id=="train-yard/2";
            var cargo=filter switch {"engine"=>"charcoal","ice"=>"ice-glacier","cart"=>"firewood",_=>"ingot-copper"};
            if(filter=="cart")
            {
                Put(Dock.NorthCopy().DownCopy(),"signalslink:yardtileplank-oak");
                Put(Dock.NorthCopy(2).DownCopy(),"signalslink:yardtileplank-oak");
                if(load)
                {
                    Apply(Dock,Read("auto-firewood"));
                    Seed(Dock,0,cargo);
                    await Drive(Dock);
                    await World.Until(()=>Total(Dock)==0,120);
                    Apply(Dock,paper);
                }
            }
            if(!load)
            {
                inv[0].Itemstack=Stack(cargo);
                inv[0].MarkDirty();
                holder.Holds.First().MarkDirty();
            }
            else if(filter!="cart") Seed(Dock,0,cargo,filter=="engine"?20:filter=="ice"?3:1);
            if(id=="stoker-supply") Seed(Dock,1,"waterportion",500);
            if(id=="signalman-unload")
            {
                var detector=pos.SouthCopy();
                Ground(detector);
                Put(detector,"signalslinkytt:signalman-both-north-down");
                await World.Ticks(5);
                Assert.Equal(0,Total(Dock));
                Wire(detector,1,Dock);
                await World.Until(()=>Signal(Dock)==2,140);
            }
            else if(id!="train-yard/2") await Drive(Dock);
            await World.Ticks(80);
            if(filter=="ice")
            {
                // A running fridge consumes one ice block immediately.
                Assert.Equal(0,Total(Dock,cargo));
                Assert.Equal(2,inv.Sum(s=>s.StackSize));
            }
            else if(filter=="engine")
            {
                Assert.Equal(16,inv[0].StackSize);
                Assert.Equal(500,inv[1].StackSize);
            }
            else if(load) Assert.Equal(1,inv.Sum(s=>s.StackSize));
            else
            {
                if(id=="train-cargo")
                {
                    Assert.Equal(4,Total(Dock,"charcoal"));
                    var engine=new YttEngine(World.Api.ModLoader.GetModSystem<SignalsLinkYttMod>().Surface);
                    Assert.Equal(16,engine.InventoryOf(partner)[0].StackSize);
                }
                Assert.True(inv[0].Empty);
                if(filter=="cart") Assert.Equal(1,World.BlockEntityAt<BlockEntityGroundStorage>(Dock.NorthCopy()).Inventory[0].StackSize);
                else Assert.Equal(1,Total(Dock,cargo));
            }
        }
        finally { Map.SetBlock(0,Dock); partner?.Die(EnumDespawnReason.Removed); entity.Die(EnumDespawnReason.Removed); }
    }
}
#endif


