using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace SignalsLink.src.signals.transceiver;

/// <summary>A cast modulator ring; its channel rides in the stack attributes, so rings of one channel stack.</summary>
public class ItemModulatorRing : Item
{
    public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
    {
        base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
        AppendChannel(inSlot.Itemstack, dsc);
    }

    public static void AppendChannel(ItemStack stack, StringBuilder dsc)
    {
        var channel = ModulatorCasting.ChannelOf(stack);
        dsc.AppendLine(channel is Channel c
            ? Lang.Get("signalslink:modulator-channel", c.Label, "#" + c.LightRgb.ToString("X6"))
            : Lang.Get("signalslink:modulator-nochannel"));
    }
}
