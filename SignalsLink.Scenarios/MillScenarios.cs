using Atlas.XUnit;
using signals.src.hangingwires;
using signals.src.signalNetwork;
using SignalsLink.src.signals.managedchute;
using SignalsLink.src.signals.paperConditions;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Mlýnek")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class MillScenarios(ITestOutputHelper log) : HandbookScenario(log)
{
    private BlockPos At(int x, int z = 0) => World.Spawn.AddCopy(x, 2, z);

    private IInventory Inventory(int x) =>
        Assert.IsAssignableFrom<IBlockEntityContainer>(World.Api.World.BlockAccessor.GetBlockEntity(At(x))).Inventory;

    private void ApplyAndCopy(IPlayer player, int x, string text)
    {
        // The first four selection boxes are wire pins. Click the chute body.
        var body = World.BlockAt(At(x)).GetSelectionBoxes(World.Api.World.BlockAccessor, At(x)).Length - 1;
        var selection = new BlockSelection { Position = At(x), Face = BlockFacing.UP, SelectionBoxIndex = body };
        Assert.True(World.Api.World.Claims.TryAccess(player, At(x), EnumBlockAccessFlags.Use), "Access denied");
        var hand = player.InventoryManager.ActiveHotbarSlot;
        var paper = World.Api.World.GetItem(new AssetLocation("game:paper-parchment"));
        hand.Itemstack = new ItemStack(paper);
        PaperTextUtil.SetPaperText(hand.Itemstack, text);
        hand.MarkDirty();
        World.BlockAt(At(x)).OnBlockInteractStart(World.Api.World, player, selection);
        Assert.Equal(text, World.BlockEntityAt<BEManagedChute>(At(x)).ConditionsText);
        hand.Itemstack = new ItemStack(paper);
        hand.MarkDirty();
        World.BlockAt(At(x)).OnBlockInteractStart(World.Api.World, player, selection);
        Assert.Equal(text, PaperTextUtil.GetPaperText(hand.Itemstack));
        hand.TakeOutWhole();
        hand.MarkDirty();
    }

    [AtlasTheory(DisplayName = "Mlýnek · Ruční mletí a přenos obilí", FreshWorld = true)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Handbook_Mill(bool reserveGrain)
    {
        var miller = await World.JoinPlayer("Miller");
        var power = At(0, -2);
        World.SetBlock("game:rock-granite", power.DownCopy());
        World.SetBlock("signals:blocksource-north-down", power);
        for (int x = -2; x <= 2; x++) World.SetBlock("game:rock-granite", At(x).DownCopy());
        World.SetBlock("game:quern-granite", At(0));
        foreach (int side in new[] { -1, 1 })
        {
            var stack = new ItemStack(World.Api.World.GetBlock(new AssetLocation("game:chest-east")));
            stack.Attributes.SetString("type", "normal-generic");
            World.Api.World.BlockAccessor.SetBlock(stack.Block.Id, At(side * 2), stack);
            World.SetBlock("signalslink:managedchute-north-west", At(side));
        }
        await miller.TeleportTo(At(0, 1));
        await World.Ticks(10);
        const string page = "signalslink:handbooktext-vanilla-quern";
        ApplyAndCopy(miller.Player, -1, reserveGrain ? Paper("signalslink:handbooktext-vanilla-grain", "auto-grain")
            : Paper(page, "auto-quern", 1));
        ApplyAndCopy(miller.Player, 1, Paper(page, "auto-quern", 2));
        int reserve = reserveGrain ? 16 : 0;
        var grain = Inventory(-2)[0];
        grain.Itemstack = new ItemStack(World.Api.World.GetItem(new AssetLocation("game:grain-rye")), reserve + 1);
        grain.MarkDirty();
        var wires = World.Api.ModLoader.GetModSystem<HangingWiresMod>();
        foreach (var x in new[] { -1, 1 })
            Assert.True(wires.TryToAddConnection(new WireConnection(new NodePos(power, 0), new NodePos(At(x), 0))));
        await World.Until(() => Inventory(0)[0].StackSize == 1, 180);
        await World.Ticks(30);
        Assert.Equal(reserve, grain.StackSize);
        Assert.All(Inventory(2), slot => Assert.True(slot.Empty));

        // Use the quern's manual interaction to exercise the real grinding recipe without a power train.
        var mill = World.BlockAt(At(0));
        var selection = new BlockSelection { Position = At(0), Face = BlockFacing.UP, SelectionBoxIndex = 1 };
        Assert.True(mill.OnBlockInteractStart(World.Api.World, miller.Player, selection));
        for (int tick = 1; tick <= 240 && !Inventory(0)[0].Empty; tick++)
        {
            mill.OnBlockInteractStep(tick / 30f, World.Api.World, miller.Player, selection);
            await World.Ticks(1);
        }
        mill.OnBlockInteractStop(8, World.Api.World, miller.Player, selection);
        await World.Until(() => !Inventory(2)[0].Empty, 150);
        Assert.Equal("game:flour-rye", Inventory(2)[0].Itemstack.Collectible.Code.ToString());
        Assert.All(Inventory(0), slot => Assert.True(slot.Empty));
        Assert.Equal(reserve, grain.StackSize);
    }
}
