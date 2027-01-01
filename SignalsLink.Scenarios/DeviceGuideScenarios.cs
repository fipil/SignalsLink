using SignalsLink.src.signals.entitysensor;
using SignalsLink.src.signals.transceiver;
using SignalsLink.src.signals.managedchute;
using Vintagestory.API.Datastructures;
using Atlas.XUnit;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Senzory, vysílače a stěny")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class DeviceGuideScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    private void Resistor(BlockPos pos, int value)
    {
        Ground(pos);
        Put(pos, $"signals:blockresistor-{15 - value}-north-down");
    }

    [AtlasScenario(DisplayName = "Senzory, vysílače a stěny · Nejsilnější signál na společném kanálu")]
    public async Task Radio()
    {
        PowerSource();
        var second = P(6);
        var toggle = P(5, 0, 2);
        Ground(toggle);
        Put(toggle, "signals:knifeswitch-north-down-off");
        foreach (var pos in new[] { Start, second })
        {
            Ground(pos);
            Put(pos, "signalslink:transceiver-off-north-down");
            var attrs = new TreeAttribute();
            attrs.SetString("channel", "1-2-3");
            attrs.SetInt("units", 1000);
            World.BlockEntityAt<BETransceiver>(pos).Adopt(attrs);
        }
        Resistor(P(4, 0, 2), 11);
        await Monitor(second, 1);
        await Drive(Start, 4);
        Wire(Input, 0, P(4, 0, 2));
        Wire(P(4, 0, 2), 1, toggle);
        Wire(toggle, 1, second);
        await World.Until(() => Signal(Terminal) == 4, 100);
        foreach (int strength in new[] { 11, 4 })
        {
            Map.GetBlock(toggle).Activate(Game, new Caller(), new BlockSelection { Position = toggle, Face = BlockFacing.UP });
            await World.Until(() => Signal(Terminal) == strength, 100);
            Assert.Equal(strength, World.BlockEntityAt<BETransceiver>(Start).Output);
        }
    }

    [AtlasTheory(DisplayName = "Senzory, vysílače a stěny · Měření bytostí dvěma výstupy")]
    [InlineData("chicken-hen", 1, 2, 1, 2)]
    [InlineData("chicken-baby", 5, 6, 1, 2)]
    [InlineData("wolf-eurasian-adult-male", 2, 6, 3, 3)]
    [InlineData("drifter-normal", 2, 6, 4, 4)]
    [InlineData("wolf-eurasian-adult-male", 2, 6, 3, 15, "tameddeer-elk-female-adult")]
    [InlineData("tameddeer-elk-male-adult", 1, 2, 1, 2)]
    [InlineData("tameddeer-elk-male-adult", 3, 4, 2, 1)]
    [InlineData("tameddeer-elk-male-adult", 5, 6, 2, 2)]
    [InlineData("tameddeer-elk-female-adult", 1, 2, 1, 2)]
    [InlineData("tameddeer-elk-female-adult", 3, 4, 2, 2)]
    [InlineData("tameddeer-elk-female-adult", 5, 6, 2, 2)]
    [InlineData("tameddeer-albinoelk-male-adult", 1, 2, 1, 2)]
    [InlineData("tameddeer-albinoelk-male-adult", 3, 4, 2, 1)]
    [InlineData("tameddeer-albinoelk-male-adult", 5, 6, 2, 2)]
    [InlineData("tameddeer-albinoelk-female-adult", 1, 2, 1, 2)]
    [InlineData("tameddeer-albinoelk-female-adult", 3, 4, 2, 2)]
    [InlineData("tameddeer-albinoelk-female-adult", 5, 6, 2, 2)]
    public async Task Animals(string code, int mode1, int mode2, int expected1, int expected2, string companion = null)
    {
        PowerSource();
        var sensor = P(4, 0, 5);
        Ground(sensor);
        Put(sensor, "signalslink:entitysensor-off-north-down");
        var be = World.BlockEntityAt<BEEntitySensor>(sensor);
        be.SetCurrentCharge(1000);
        int[] values = { 3, 2, 3, 0, mode1, mode2 };
        int[] pins = { 0, 1, 2, 4, 5 };
        foreach (int i in pins) Resistor(P(i + 1, 0, 1), values[i]);
        var first = P(6, 0, 5);
        var second = P(7, 0, 5);
        foreach (var output in new[] { first, second })
        {
            Ground(output);
            Put(output, "signals:connection-down");
        }
        await World.Ticks(5);
        Wire(sensor, 6, first);
        Wire(sensor, 7, second);
        foreach (int i in pins)
        {
            Wire(Input, 0, P(i + 1, 0, 1));
            Wire(P(i + 1, 0, 1), 1, sensor, i);
        }
        await World.Until(() => be.output1config == mode1 && be.output2config == mode2, 100);
        Assert.Equal(0, Signal(first));
        Assert.Equal(0, Signal(second));
        var animals = new List<Vintagestory.API.Common.Entities.Entity>();
        try
        {
            // Give both animals room to stand without pushing each other out of the scan.
            for (int x = 1; x <= 3; x++)
                for (int z = 1; z <= 3; z++) Ground(sensor.NorthCopy(z).EastCopy(x));
            foreach (var type in new[] { code, companion }.Where(t => t != null))
            {
                var animal = Game.ClassRegistry.CreateEntity(Game.GetEntityType(new AssetLocation("game:" + type)));
                var pos = sensor.NorthCopy(companion == null ? 2 : 1 + 2 * animals.Count).EastCopy(2);

                animal.Pos.SetPos(pos.X + .5, pos.Y, pos.Z + .5);
                Game.SpawnEntity(animal);
                animals.Add(animal);
            }
            await World.Until(() => be.GetEntitiesInScanRegion(3, 2, 3).Count() == animals.Count, 100);
            await World.Until(() => Signal(first) == expected1 && Signal(second) == expected2, 140);
            Assert.Equal(expected1, Signal(first));
            Assert.Equal(expected2, Signal(second));
        }
        finally
        {
            foreach (var animal in animals) animal.Die(EnumDespawnReason.Removed);
        }
        await World.Until(() => Signal(first) == 0 && Signal(second) == 0, 140);
    }

    [AtlasScenario(DisplayName = "Senzory, vysílače a stěny · Těsnění a přenos trubkou ve zdi")]
    public async Task Wall()
    {
        PowerSource();
        Chest(Start);
        Chest(End);
        Put(Pipe, "signalslink:managedwallchute-wood-oak-north-west");
        await World.Ticks(5);
        var be = World.BlockEntityAt<BEManagedChute>(Pipe);
        Assert.True(be.SupportsRetentionMode);
        foreach (int mode in new[] { RetentionMode.Cooling, RetentionMode.Insulating, RetentionMode.Open })
        {
            Assert.Equal(mode, be.RetentionMode);
            be.CycleRetentionMode();
        }
        Assert.Equal(RetentionMode.Cooling, be.RetentionMode);
        Apply(Pipe, "game:resin");
        Seed(Start, 0, "resin");
        Seed(Start, 1, "stick");
        await Drive(Pipe);
        await World.Until(() => Total(End, "resin") == 1, 100);
        Assert.Equal(1, Total(Start, "stick"));
    }
}
