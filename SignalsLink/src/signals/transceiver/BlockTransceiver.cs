using System.Text;
using signals.src.signalNetwork;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// The transceiver block: variants state x orientation x side, placed freely through Signals'
/// <c>BlockBehaviorCoverWithDirection</c>. The channel comes from the modulator ring in the crafting grid and
/// travels with the block item, as does an unspent charge.
/// </summary>
public class BlockTransceiver : BlockConnection
{
    public const string UnitsAttr = "units";
    public const string LastSentAttr = "lastSent";
    private const string RingCode = "modulatorring";

    private Block BaseVariant(IWorldAccessor world)
    {
        var loc = CodeWithVariants(new[] { "state", "orientation", "side" }, new[] { "off", "north", "down" });
        var block = world.GetBlock(loc);
        return block == null || block.IsMissing ? this : block;
    }

    private ItemStack Carried(IWorldAccessor world, BlockPos pos)
    {
        var stack = new ItemStack(BaseVariant(world));
        if (world.BlockAccessor.GetBlockEntity(pos) is BETransceiver be) be.Carry(stack.Attributes);
        return stack;
    }

    public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
        => new[] { Carried(world, pos) };

    public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos) => Carried(world, pos);

    public override void OnBlockPlaced(IWorldAccessor world, BlockPos blockPos, ItemStack byItemStack)
    {
        base.OnBlockPlaced(world, blockPos, byItemStack);
        if (world.Side == EnumAppSide.Server && world.BlockAccessor.GetBlockEntity(blockPos) is BETransceiver be)
            be.Adopt(byItemStack?.Attributes);
    }

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
    {
        // Both sides must claim the click when a gear is in hand, else the client lets the gear start its own
        // "set spawn" action. Same pattern as the entity sensor and the igniter.
        var held = byPlayer?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
        if (held?.Collectible?.Code?.Path == "gear-temporal")
        {
            if (world.Side == EnumAppSide.Server && byPlayer is IServerPlayer player
                && world.BlockAccessor.GetBlockEntity(blockSel.Position) is BETransceiver be) be.TryAddGear(player);
            return true;
        }
        return base.OnBlockInteractStart(world, byPlayer, blockSel);
    }

    /// <summary>The ring in the grid gives the transceiver its channel.</summary>
    public override void OnCreatedByCrafting(ItemSlot[] allInputslots, ItemSlot outputSlot, IRecipeBase byRecipe)
    {
        base.OnCreatedByCrafting(allInputslots, outputSlot, byRecipe);
        foreach (var slot in allInputslots)
        {
            if (slot?.Itemstack?.Collectible?.Code?.Path != RingCode) continue;
            if (ModulatorCasting.ChannelOf(slot.Itemstack) is Channel channel)
                outputSlot.Itemstack?.Attributes.SetString(ModulatorCasting.ChannelAttr, channel.Code);
            return;
        }
    }

    public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
    {
        base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
        var stack = inSlot.Itemstack;
        if (stack == null) return;
        var channel = ModulatorCasting.ChannelOf(stack);
        dsc.AppendLine(channel is Channel c
            ? Lang.Get("signalslink:modulator-channel", c.Label, "#" + c.LightRgb.ToString("X6"))
            : Lang.Get("signalslink:transceiver-nomodulator"));
        int units = stack.Attributes.GetInt(UnitsAttr);
        if (units > 0) dsc.AppendLine(Lang.Get("signalslink:transceiver-units", units, TransceiverCharge.MaxUnits));
    }
}
