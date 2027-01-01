using SignalsLink.src.signals.vehicle;
using SignalsLink.src.signals.yard;
using Atlas.XUnit;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Překladiště a sklady")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class DockScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    private BlockPos Dock => P(4, 0, 5);
    private BlockPos Pile => Dock.NorthCopy();
    private async Task Build(string id, bool named = false)
    {
        PowerSource();
        Ground(Dock);
        Put(Dock, "signalslink:manageddock-oak");
        Put(Pile.DownCopy(), "signalslink:yardtileplank-oak");
        Put(Pile.NorthCopy().DownCopy(), "signalslink:yardtileplank-oak");
        if (named)
        {
            Put(Pile.NorthCopy(), "signalslink:yardsign-north");
            World.BlockEntityAt<BEYardSign>(Pile.NorthCopy()).YardName = "Severní halda";
        }
        await World.Ticks(5);
        Apply(Dock, Read(id));
    }

    private int Stock => (Map.GetBlockEntity(Pile) as BlockEntityGroundStorage)?.Inventory.Sum(x => x.StackSize) ?? 0;

    [AtlasTheory(DisplayName = "Překladiště a sklady · Ukládání na skladovou plochu")]
    [InlineData("yard-stacks", false, "ingot-copper")]
    [InlineData("dock-partner", true, "ingot-copper")]
    [InlineData("yardsign-name", true, "firewood")]
    [InlineData("auto-firewood", false, "firewood")]
    public async Task Store(string id, bool named, string code)
    {
        await Build(id, named);
        Seed(Dock, 0, code, 4);
        await Drive(Dock);
        await World.Until(() => Stock == 4, 150);
        Assert.Equal(0, Total(Dock));
        if (code == "ingot-copper")
        {
            Apply(Dock, Read("dock-routes/2"));
            await World.Until(() => Total(Dock, "ingot-copper") == 4, 150);
            Assert.Equal(0, Stock);
        }
    }

    [AtlasTheory(DisplayName = "Překladiště a sklady · Překládka nákladu mezi lodí, losem a skladem")]
    [InlineData("dock-start", 15)]
    [InlineData("auto-boat", 15)]
    [InlineData("dock-routes/3", 15)]
    [InlineData("dock-routes/1", 15)]
    [InlineData("dock-input", 1)]
    [InlineData("dock-input", 2)]
    [InlineData("paper-when/2", 1)]
    [InlineData("paper-when/2", 5)]
    [InlineData("paper-when/1", 15)]
    [InlineData("dock-output", 15)]
    public async Task Carrier(string id, int strength)
    {
        await Build(id);
        bool elk = id == "dock-routes/1";
        bool load = elk || strength == 2 || strength == 5;
        var type = Game.GetEntityType(new AssetLocation(elk ? "game:tameddeer-elk-male-adult" : "game:boat-sailed-oak"));
        var entity = Game.ClassRegistry.CreateEntity(type);
        var pos = Dock.SouthCopy(2);
        for (int x = -2; x <= 2; x++) for (int z = -1; z <= 3; z++) Ground(pos.AddCopy(x, 0, z));
        entity.Pos.SetPos(pos.X + .5, pos.Y, pos.Z + .5);

        Game.SpawnEntity(entity);
        try
        {
            await World.Ticks(6);
            var hooks = entity.GetBehavior<EntityBehaviorAttachable>();
            var bag = Stack(elk ? "hoovedwearables-lowerbackside-saddlebags1" : "chest-east");
            if (!elk) bag.Attributes.SetString("type", "normal-generic");
            hooks.Inventory[elk ? 6 : 0].Itemstack = bag;
            hooks.storeInv();
            var hold = Assert.Single(HungContainers.HoldsOf(entity));
            string goods = elk || strength == 5 || id == "paper-when/1" ? "firewood" : "ingot-copper";
            int size = elk ? 4 : 1;
            if (id == "dock-output")
            {
                Apply(Dock, Read("yard-stacks"));
                Seed(Dock, 0, goods);
                await Monitor(Dock, 1);
                await Drive(Dock);
                await World.Until(() => Stock == 1, 120);
                Apply(Dock, Read(id));
            }
            else
            {
                if (load) Seed(Dock, 0, goods, size);
                else
                {
                    hold.Inventory[0].Itemstack = Stack(goods, size);
                    hold.Inventory[0].MarkDirty();
                    hold.MarkDirty();
                }
                await Drive(Dock, strength);
            }
            bool yard = id is "dock-routes/3" or "paper-when/1";
            await World.Until(() => load || id == "dock-output" ? hold.Inventory[0].StackSize == size :
                yard ? Stock == size : Total(Dock, goods) == size, 180);
            if (id == "dock-output") await World.Until(() => Signal(Terminal) == 15, 100);
            Assert.Equal(size, Total(Dock) + Stock + hold.Inventory.Sum(slot => slot.StackSize));
        }
        finally { Map.SetBlock(0, Dock); entity.Die(EnumDespawnReason.Removed); }
    }
}


