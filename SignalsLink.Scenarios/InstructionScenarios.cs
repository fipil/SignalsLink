using Atlas.XUnit;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

// Prose-only examples are independent of the copied paper count.
[Trait("Oblast", "Dveře a osvětlení")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class InstructionScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    [AtlasTheory(DisplayName = "Dveře a osvětlení · Detekce otevřených dveří a poklopů")]
    [InlineData("door-solid-oak", 15)]
    [InlineData("door-solid-oak", 14)]
    [InlineData("trapdoor-solid-oak-1", 15)]
    public async Task Cellar(string code, int power)
    {
        PowerSource();
        Ground(End);
        Put(End, code);
        Ground(Pipe);
        Put(Pipe, "signalslink:blocksensor-off-fwd-east-down");
        await Monitor(Pipe, 1);
        await Drive(Pipe, power);
        var be = Map.GetBlockEntity(End);
        foreach (bool open in new[] { false, true, false })
        {
            if (code.StartsWith("trapdoor")) be.GetBehavior<BEBehaviorTrapDoor>().ToggleDoorState(null, open);
            else be.GetBehavior<BEBehaviorDoor>().ToggleDoorState(null, open);
            await World.Ticks(25);
            Assert.Equal(power == 14 || open ? 1 : 0, Signal(Terminal));
        }
    }

    [AtlasScenario(DisplayName = "Dveře a osvětlení · Večerní osvětlení řízené hodinami", FreshWorld = true)]
    public async Task EveningLight()
    {
        Ground(Start);
        Ground(Pipe);
        Ground(End);
        Put(Start, "signalslink:clock-north-down");
        Put(Pipe, "signals:blockresistor-11-north-down");
        Put(End, "signals:blocklightbulb-off-north-down");
        await World.Ticks(6);
        Wire(Start, 0, Pipe);
        Wire(Pipe, 1, End);
        var calendar = Game.Calendar;
        foreach (float hour in new[] { 17.5f, 18.1f, 23.5f, .1f })
        {
            World.Calendar.Add((float)((hour - calendar.HourOfDay + 24) % 24));
            await World.Ticks(24);
            int phase = (int)(hour / 1.5);
            Assert.Equal(phase, Signal(Pipe));
            Assert.Equal(Math.Max(0, phase - 11), Signal(End));
            Assert.Contains(phase > 11 ? "-on-" : "-off-", Map.GetBlock(End).Code.Path);
        }
    }
}
