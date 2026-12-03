using Vintagestory.API.Common;

namespace SignalsLink.src.signals.transceiver;

/// <summary>Item codes and the stack attribute the channel rides in, shared by rings, transceivers and molds.</summary>
public static class Modulator
{
    public const string AlloyCode = "signalslink:modulatoralloy-modulator";
    public const string RingCode = "signalslink:modulatorring-modulator";
    public const string DustCode = "signalslink:modulatordust";
    public const string ChannelAttr = "channel";

    /// <summary>The channel of a ring or transceiver stack, if it carries one.</summary>
    public static Channel? ChannelOf(ItemStack stack)
    {
        string code = stack?.Attributes?.GetString(ChannelAttr);
        return Channel.TryParse(code, out var channel) ? channel : null;
    }
}
