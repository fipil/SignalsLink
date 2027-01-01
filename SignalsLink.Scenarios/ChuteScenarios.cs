using Atlas.XUnit;
using signals.src;
using signals.src.hangingwires;
using signals.src.signalNetwork;
using SignalsLink.src.signals.managedchute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;
using Xunit.Abstractions;

[assembly: CollectionBehavior(DisableTestParallelization = true)]
#if SCENARIO_WOOD
[assembly: AtlasMods("mods/signals.zip", "mods/signalslink", "mods/immersivewoodworking_1.3.6.zip")]
#elif EXTRAS
[assembly: AtlasMods("mods/signals.zip", "mods/signalslink", "mods/signalstubes", "mods/signalsmachines",
    "mods/signalslinkytt", "mods/yangtransport.zip", "mods/collisionflowfields.zip",
    "mods/evilinteractionrangehack.zip", "mods/integratedmodmanager.zip",
    "mods/orekiwoofsbeehives_v2.0.0-v1.21.0.zip")]
#else
[assembly: AtlasMods("mods/signals.zip", "mods/signalslink")]
#endif

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Řízené trubky")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class ChuteScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    private BlockPos At(int x, int y = 0) => P(x, y);
    private BlockPos Switch => At(2);
    private BlockPos Chute => At(4, 1);
    private BlockPos Output => At(6);
    private IInventory Chest(int y) =>
        Assert.IsAssignableFrom<IBlockEntityContainer>(World.Api.World.BlockAccessor.GetBlockEntity(At(4, y))).Inventory;
    private IInventory Source => Chest(2);
    private IInventory Target => Chest(0);

    private int Signal(BlockPos pos) => World.Api.ModLoader.GetModSystem<SignalNetworkMod>()
        .GetDeviceAt(pos)?.GetNodeAt(new NodePos(pos, 0))?.value ?? -1;

    private void Toggle() => World.BlockAt(Switch).Activate(World.Api.World, new Caller(),
        new BlockSelection { Position = Switch, Face = BlockFacing.UP });

    private async Task Build(string paper, int strength = 15)
    {
        foreach (int x in new[] { 0, 2, 4, 6 })
            World.SetBlock("game:rock-granite", At(x, -1));
        World.SetBlock("signals:blocksource-north-down", At(0));
        World.SetBlock("signals:knifeswitch-north-down-off", Switch);
        World.SetBlock("signals:connection-down", Output);
        var chest = World.Api.World.GetBlock(new AssetLocation("game:chest-east"));
        foreach (int y in new[] { 0, 2 })
        {
            var stack = new ItemStack(chest);
            stack.Attributes.SetString("type", "normal-generic");
            World.Api.World.BlockAccessor.SetBlock(chest.Id, At(4, y), stack);
        }
        World.SetBlock("signalslink:managedchute-north-up", Chute);
        if (strength != 15)
        {
            World.SetBlock("game:rock-granite", At(1, -1));
            World.SetBlock($"signals:blockresistor-{15 - strength}-east-down", At(1));
        }
        await World.Ticks(5);
        var wires = World.Api.ModLoader.GetModSystem<HangingWiresMod>();
        void Connect(BlockPos from, int pin, BlockPos to) =>
            Assert.True(wires.TryToAddConnection(new WireConnection(new NodePos(from, pin), new NodePos(to, 0))));
        if (strength == 15) Connect(At(0), 0, Switch);
        else
        {
            Connect(At(0), 0, At(1));
            Connect(At(1), 1, Switch);
        }
        Connect(Switch, 1, Chute);
        Connect(Chute, 3, Output);
        await World.Until(() => Signal(Chute) == 0 && Signal(Output) == 0, 150);
        World.BlockEntityAt<BEManagedChute>(Chute).ConditionsText = paper;
    }

    private void Seed(IInventory inventory, int slot, int count, string code = "game:firewood")
    {
        var location = new AssetLocation(code);
        var item = World.Api.World.GetItem(location);
        inventory[slot].Itemstack = item != null ? new ItemStack(item, count)
            : new ItemStack(World.Api.World.GetBlock(location), count);
        inventory[slot].MarkDirty();
    }

    [AtlasScenario(DisplayName = "Řízené trubky · Osm kusů dříví a výstup 9")]
    public async Task EightFirewoodProduceNineAtTerminal()
    {
        await Build("game:firewood\namount 8\n\nin target\ngame:firewood 8+\noutput 9");
        Seed(Source, 0, 8);
        await World.Ticks(30);
        Assert.Equal(8, Source[0].StackSize);
        Assert.All(Target, slot => Assert.True(slot.Empty));
        Toggle();
        await World.Until(() => Signal(Chute) == 15 && Target[0].StackSize == 8, 300);
        Toggle();
        await World.Until(() => Signal(Chute) == 0 && Signal(Output) == 9, 300);
        Assert.All(Source, slot => Assert.True(slot.Empty));
        Assert.Equal("game:firewood", Target[0].Itemstack.Collectible.Code.ToString());
        Assert.Equal(8, Target.Sum(slot => slot.StackSize));
        Target[0].TakeOutWhole();
        Target[0].MarkDirty();
        await World.Until(() => Signal(Output) == 0, 300);
    }

    [AtlasScenario(DisplayName = "Řízené trubky · Dříví ze druhého slotu do třetího")]
    public async Task Handbook_ChuteSlots_OnlyFirewoodFromSecondIntoThird()
    {
        var paper = Paper("signalslink:block-handbooktext-managedchute", "chute-slots");
        await Build(paper);
        Seed(Source, 0, 3);
        Seed(Source, 1, 7, "game:stick");
        Toggle();
        await World.Until(() => Signal(Chute) == 15, 150);
        await World.Ticks(60);
        Assert.All(Target, slot => Assert.True(slot.Empty));
        Assert.Equal(7, Source[1].StackSize);
        Seed(Source, 1, 5);
        await World.Until(() => Target[2].StackSize == 5, 300);
        await World.Ticks(30);
        Assert.Equal(3, Source[0].StackSize);
        Assert.True(Source[1].Empty);
        Assert.Equal("game:firewood", Target[2].Itemstack.Collectible.Code.ToString());
        Assert.Equal(5, Target[2].StackSize);
        Assert.Equal(5, Target.Sum(slot => slot.StackSize));
    }

    [AtlasScenario(DisplayName = "Řízené trubky · Přednost přesného množství")]
    public async Task Handbook_Quantity_ExactMatchTakesPriority()
    {
        await Build(Paper("signalslink:usageinfo-paperconditions-text", "paper-quantity", 1));
        foreach (var (count, output) in new[] { (10, 1), (11, 2), (9, 3), (10, 1) })
        {
            Seed(Target, 0, count);
            await World.Until(() => Signal(Output) == output, 180);
            Assert.Equal(count, Target[0].StackSize);
            Assert.All(Source, slot => Assert.True(slot.Empty));
        }
    }

    [AtlasTheory(DisplayName = "Řízené trubky · Výběr předmětů podle kódu")]
    [InlineData("auto-rot", "game:rot", "game:vegetable-carrot", null)]
    [InlineData("auto-paper", "game:firewood", "game:stick", null)]
    [InlineData("intro-grain", "game:grain-rye", "game:stick", null)]
    [InlineData("paper-first", "game:firewood", "game:stick", null)]
    [InlineData("paper-parchment", "game:ingot-copper", "game:ingot-tin", null)]
    [InlineData("paper-code", "game:ingot-tin", "game:ingot-copper", 1)]
    [InlineData("paper-code", "game:ingot-iron", "game:ingot-tin", 3)]
    [InlineData("paper-code", "game:log-placed-oak-ud", "game:log-placed-pine-ud", 4)]
    [InlineData("paper-code", "game:log-placed-maple-ud", "game:log-placed-pine-ud", 4)]
    public async Task Handbook_Filter(string section, string accepted, string rejected, int? number)
    {
        var page = section == "intro-grain" ? "signalslink:usageinfo-signalslink-text"
            : section.StartsWith("auto-") ? "signalslink:handbooktext-vanilla-" + section[5..]
            : "signalslink:usageinfo-paperconditions-text";
        await Build(Paper(page, section, number));
        Seed(Source, 0, 3, rejected);
        Seed(Source, 1, 4, accepted);
        Toggle();
        await World.Until(() => Target[0].StackSize == 4, 240);
        await World.Ticks(30);
        Assert.Equal(accepted, Target[0].Itemstack.Collectible.Code.ToString());
        Assert.Equal(4, Target.Sum(slot => slot.StackSize));
        Assert.True(Source[1].Empty);
        Assert.Equal(3, Source[0].StackSize);
    }

    [AtlasScenario(DisplayName = "Řízené trubky · Doplňování truhly")]
    public async Task Handbook_KeepChest()
    {
        await Build(Paper("signalslink:handbooktext-vanilla-chest", "auto-chest"));
        Seed(Source, 0, 16);
        Toggle();
        await World.Until(() => Target[0].StackSize == 8, 240);
        await World.Ticks(30);
        Assert.Equal(8, Source[0].StackSize);
        Target[0].TakeOut(3);
        Target[0].MarkDirty();
        await World.Until(() => Target[0].StackSize == 8, 180);
        await World.Ticks(30);
        Assert.Equal(5, Source[0].StackSize);
        Assert.Equal(8, Target.Sum(slot => slot.StackSize));
    }

    [AtlasScenario(DisplayName = "Řízené trubky · Doplňování směsi ingotů")]
    public async Task Handbook_KeepMixedIngots()
    {
        await Build(Paper("signalslink:usageinfo-paperconditions-text", "paper-transfer", 4));
        Seed(Source, 0, 10, "game:ingot-copper");
        Seed(Target, 0, 15, "game:ingot-tin");
        Toggle();
        await World.Until(() => Target.Sum(slot => slot.StackSize) == 17, 180);
        await World.Ticks(30);
        Assert.Equal(8, Source[0].StackSize);
        Assert.Equal(15, Target[0].StackSize);
        Assert.Equal(2, Target[1].StackSize);
    }

    [AtlasScenario(DisplayName = "Řízené trubky · Detekce prázdné truhly")]
    public async Task Handbook_EmptyChestSignal()
    {
        await Build(Paper("signalslink:block-handbooktext-managedchute", "chute-output"));
        Seed(Source, 0, 2);
        await World.Until(() => Signal(Output) == 15, 150);
        Seed(Target, 0, 1);
        await World.Until(() => Signal(Output) == 0, 150);
        Target[0].TakeOutWhole();
        Target[0].MarkDirty();
        await World.Until(() => Signal(Output) == 15, 150);
        Assert.Equal(2, Source[0].StackSize);
    }

    [AtlasTheory(DisplayName = "Řízené trubky · Velikost dávky podle zásob")]
    [InlineData(1, 3, 0)]
    [InlineData(1, 8, 4)]
    [InlineData(2, 3, 3)]
    [InlineData(2, 8, 4)]
    [InlineData(3, 3, 0)]
    [InlineData(3, 8, 8)]
    public async Task Handbook_Amount(int number, int supply, int expected)
    {
        await Build(Paper("signalslink:usageinfo-paperconditions-text", "paper-transfer", number), 1);
        Seed(Source, 0, supply);
        Toggle();
        await World.Until(() => Signal(Chute) == 1, 120);
        await World.Ticks(45);
        Toggle();
        await World.Until(() => Signal(Chute) == 0, 120);
        Assert.Equal(expected, Target.Sum(slot => slot.StackSize));
        Assert.Equal(supply - expected, Source.Sum(slot => slot.StackSize));
    }

    private string Rule(string section, int? number = null) =>
        Paper("signalslink:usageinfo-paperconditions-text", section, number);

    [AtlasScenario(DisplayName = "Řízené trubky · Plnění volných slotů")]
    public async Task Handbook_Rule_OnlyEmptySlots()
    {
        await Build(Rule("paper-scope", 3));
        Seed(Source, 0, 4, "game:ingot-copper");
        Toggle();
        await World.Until(() => !Target[1].Empty, 150);
        await World.Ticks(30);
        Assert.Equal(1, Target[0].StackSize);
        Assert.Equal(1, Target[1].StackSize);
        Assert.Equal(2, Source[0].StackSize);
        Target[0].TakeOutWhole();
        Target[0].MarkDirty();
        await World.Until(() => !Target[0].Empty, 120);
        Assert.Equal(1, Source[0].StackSize);
    }

    [AtlasScenario(DisplayName = "Řízené trubky · Výběr slotů pro klády")]
    public async Task Handbook_Rule_LogSlots()
    {
        await Build(Rule("paper-scope", 2));
        Seed(Source, 0, 4, "game:log-placed-maple-ud");
        Seed(Source, 1, 2, "game:log-placed-oak-ud");
        Toggle();
        await World.Until(() => Target[2].StackSize == 2, 150);
        Assert.Equal("game:log-placed-oak-ud", Target[2].Itemstack.Collectible.Code.ToString());
        Assert.Equal(4, Source[0].StackSize);
        Assert.True(Source[1].Empty);
    }

    [AtlasTheory(DisplayName = "Řízené trubky · Podmínka přítomnosti pryskyřice")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handbook_Rule_ResinGate(bool targetGate)
    {
        await Build(targetGate ? Rule("paper-scope", 1) : Rule("paper-quantity", 2));
        Seed(Source, 0, 2, "game:resin");
        Seed(Source, 1, 3);
        Seed(Source, 2, 8);
        Toggle();
        await World.Until(() => Signal(Chute) == 15, 120);
        await World.Ticks(40);
        Assert.All(Target, slot => Assert.True(slot.Empty));
        if (targetGate) Seed(Target, 0, 1);
        else Seed(Source, 1, 4);
        await World.Until(() => Source[0].Empty, 120);
        var resin = Target[targetGate ? 1 : 0];
        Assert.Equal("game:resin", resin.Itemstack.Collectible.Code.ToString());
        Assert.Equal(2, resin.StackSize);
    }

    [AtlasScenario(DisplayName = "Řízené trubky · Výstup podle počtu ingotů")]
    public async Task Handbook_Rule_IngotThreshold()
    {
        await Build(Rule("paper-output", 1));
        Seed(Target, 0, 15, "game:ingot-tin");
        await World.Ticks(30);
        Assert.Equal(0, Signal(Output));
        Seed(Target, 1, 1, "game:ingot-copper");
        await World.Until(() => Signal(Output) == 15, 120);
        Target[1].TakeOutWhole();
        Target[1].MarkDirty();
        await World.Until(() => Signal(Output) == 0, 120);
    }

    [AtlasScenario(DisplayName = "Řízené trubky · Podmínka na velikost jednoho stohu")]
    public async Task Handbook_Rule_OneStackMustQualify()
    {
        await Build(Rule("paper-attributes", 2), 1);
        Seed(Source, 0, 8);
        Seed(Source, 1, 8);
        Toggle();
        await World.Until(() => Signal(Chute) == 1, 120);
        await World.Ticks(40);
        Assert.All(Target, slot => Assert.True(slot.Empty));
        Seed(Source, 1, 16);
        await World.Until(() => Target[0].StackSize == 1, 120);
        Assert.Equal(15, Source[1].StackSize);
        Assert.Equal(8, Source[0].StackSize);
    }
    [AtlasScenario(DisplayName = "Řízené trubky · Zástupný znak pro dva kovy")]
    public async Task Handbook_WildcardMovesBothMetals()
    {
        await Build(Rule("paper-code", 2));
        Seed(Source, 0, 3, "game:ingot-copper");
        Seed(Source, 1, 4, "game:ingot-tin");
        Seed(Source, 2, 2, "game:stick");
        Toggle();
        await World.Until(() => Source[0].Empty && Source[1].Empty, 240);
        await World.Ticks(30);
        Assert.Equal(2, Source[2].StackSize);
        Assert.Equal(7, Target.Sum(slot => slot.StackSize));
        Assert.Contains(Target, slot => slot.Itemstack?.Collectible.Code.ToString() == "game:ingot-copper" && slot.StackSize == 3);
        Assert.Contains(Target, slot => slot.Itemstack?.Collectible.Code.ToString() == "game:ingot-tin" && slot.StackSize == 4);
    }

    [AtlasScenario(DisplayName = "Řízené trubky · Negace nad celým zdrojem")]
    public async Task Handbook_NegationChecksTheWholeSource()
    {
        await Build(Rule("paper-code", 5));
        Seed(Source, 0, 4, "game:stick");
        Seed(Source, 1, 3, "game:resin");
        Seed(Source, 2, 2);
        Toggle();
        await World.Until(() => Signal(Chute) == 15, 120);
        await World.Ticks(60);
        Assert.All(Target, slot => Assert.True(slot.Empty));
        Assert.Equal(4, Source[0].StackSize);
        Assert.Equal(3, Source[1].StackSize);
        Source[1].TakeOutWhole();
        Source[1].MarkDirty();
        await World.Until(() => Target[0].StackSize == 4, 240);
        await World.Ticks(30);
        Assert.True(Source[0].Empty);
        Assert.Equal("game:stick", Target[0].Itemstack.Collectible.Code.ToString());
        Assert.Equal(2, Source[2].StackSize);
        Assert.Equal(4, Target.Sum(slot => slot.StackSize));
    }

    [AtlasScenario(DisplayName = "Řízené trubky · Negace na výstupu podle obsahu cíle")]
    public async Task NegatedOutputTracksAbsenceInTarget()
    {
        await Build("!game:resin\noutput 9");
        Seed(Source, 0, 3, "game:resin");
        await World.Until(() => Signal(Output) == 9, 150);
        Seed(Target, 0, 2, "game:stick");
        Seed(Target, 1, 1, "game:resin");
        await World.Until(() => Signal(Output) == 0, 150);
        Target[1].TakeOutWhole();
        Target[1].MarkDirty();
        await World.Until(() => Signal(Output) == 9, 150);
        Assert.Equal(2, Target[0].StackSize);
        Assert.Equal(3, Source[0].StackSize);
    }
}
