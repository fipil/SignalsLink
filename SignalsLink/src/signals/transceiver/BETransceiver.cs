using System;
using System.Text;
using signals.src;
using signals.src.signalNetwork;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// The transceiver. Pin 0 = Input, pin 1 = Output. While charged it puts its input on its channel (see
/// <see cref="Transceivers"/>) and its output is the channel's highest value. The charge pays per edge
/// (<see cref="TransceiverCharge"/>); receiving is free. The block's <c>state</c> variant follows: off, charged
/// (the ring glows the channel colour) or transmitting (the antennas glow, motes rise, stability drops nearby). Glow only: the block casts no light.
/// </summary>
public class BETransceiver : BlockEntity, IBESignalReceptor
{
    public const int INPUT = 0;
    public const int OUTPUT = 1;
    public const int Pins = 2;

    public Channel? Channel { get; private set; }
    public TransceiverCharge Charge { get; } = new();
    public int Input { get; private set; }
    public int Output { get; private set; }
    /// <summary>What this block transmits: its input while charged, else 0.</summary>
    public int OnAir { get; private set; }

    public bool Charged => Channel != null && Charge.Charged;
    public bool Transmitting => Charged && OnAir > 0;

    private SignalNetworkMod signalMod;
    private Transceivers hub;
    private int? lastPushed;

    // client: motes off the antenna tips while transmitting
    private TransceiverEffects effects;

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        hub = api.ModLoader.GetModSystem<Transceivers>();
        hub?.Add(this);
        if (api.Side == EnumAppSide.Server)
        {
            signalMod = api.ModLoader.GetModSystem<SignalNetworkMod>();
            signalMod?.RegisterSignalTickListener(OnSignalTick);
            Apply();
        }
        else
        {
            api.ModLoader.GetModSystem<TransceiverRenderer>()?.Add(this);
            effects = new TransceiverEffects(this, api as ICoreClientAPI);
            RegisterGameTickListener(effects.Tick, 100);
        }
    }

    public override void OnBlockUnloaded()
    {
        base.OnBlockUnloaded();
        Leave();
    }

    public override void OnBlockRemoved()
    {
        base.OnBlockRemoved();
        Leave();
    }

    private void Leave()
    {
        signalMod?.DisposeSignalTickListener(OnSignalTick);
        hub?.Remove(this);
        if (Api?.Side == EnumAppSide.Client) Api.ModLoader.GetModSystem<TransceiverRenderer>()?.Remove(this);
    }

    // ---------------------------------------------------------------- placing, charging

    /// <summary>Server: the channel and charge the block item carried.</summary>
    public void Adopt(ITreeAttribute attributes)
    {
        if (attributes == null) return;
        if (transceiver.Channel.TryParse(attributes.GetString(ModulatorCasting.ChannelAttr), out var channel)) Channel = channel;
        Charge.Restore(attributes.GetInt(BlockTransceiver.UnitsAttr), attributes.GetInt(BlockTransceiver.LastSentAttr));
        Apply();
    }

    /// <summary>Writes what a dropped or picked block must keep.</summary>
    public void Carry(ITreeAttribute attributes)
    {
        if (Channel is Channel c) attributes.SetString(ModulatorCasting.ChannelAttr, c.Code);
        if (Charge.Units > 0)
        {
            attributes.SetInt(BlockTransceiver.UnitsAttr, Charge.Units);
            attributes.SetInt(BlockTransceiver.LastSentAttr, Charge.LastSent);
        }
    }

    /// <summary>Server: a temporal gear from the player's hand.</summary>
    public bool TryAddGear(IServerPlayer player)
    {
        var sapi = Api as ICoreServerAPI;
        if (Channel == null)
        {
            sapi?.SendIngameError(player, "nomodulator", Lang.Get("signalslink:transceiver-nomodulator"));
            return false;
        }
        if (!Charge.CanAddGear)
        {
            sapi?.SendIngameError(player, "fullycharged", Lang.Get("signalslink:transceiver-full", TransceiverCharge.MaxGears));
            return false;
        }
        var slot = player.InventoryManager.ActiveHotbarSlot;
        if (slot?.Itemstack == null) return false;
        Charge.AddGear();
        slot.TakeOut(1);
        slot.MarkDirty();
        Api.World.PlaySoundAt(new AssetLocation("sounds/effect/teleport"), Pos.X + .5, Pos.Y + .5, Pos.Z + .5, player);
        sapi?.SendIngameDiscovery(player, "charged", Lang.Get("signalslink:transceiver-charged", TransceiverCharge.UnitsPerGear, Charge.Units, TransceiverCharge.MaxUnits));
        Apply();
        return true;
    }

    // ---------------------------------------------------------------- signals

    public void OnValueChanged(NodePos pos, byte value)
    {
        if (pos.index != INPUT) return;
        Input = value;
        if (Api?.Side == EnumAppSide.Server) Apply();
    }

    /// <summary>Server: settles charge, air and block state after any change.</summary>
    private void Apply()
    {
        if (Api?.Side != EnumAppSide.Server) return;
        OnAir = Channel != null ? Charge.OnInput(Input) : 0;
        if (Charged) hub?.Publish(this, Channel.Value, OnAir);
        else hub?.Silence(this);
        UpdateState();
        MarkDirty();
    }

    /// <summary>Server, from the hub: the channel's value.</summary>
    public void Receive(int value)
    {
        Output = Charged ? value : 0;
    }

    private void OnSignalTick()
    {
        var beh = GetBehavior<BEBehaviorSignalConnector>();
        if (beh == null || lastPushed == Output) return;
        beh.UpdateSource(new NodePos(Pos, OUTPUT), (byte)Output);
        lastPushed = Output;
        MarkDirty();
    }

    // ---------------------------------------------------------------- block state

    private void UpdateState()
    {
        if (Block?.Variant == null) return;
        string wanted = !Charged ? "off" : OnAir > 0 ? "transmitting" : "charged";
        if (Block.Variant["state"] == wanted) return;
        var next = Api.World.GetBlock(Block.CodeWithVariant("state", wanted));
        if (next == null) return;
        Api.World.BlockAccessor.ExchangeBlock(next.BlockId, Pos);
    }

    // ---------------------------------------------------------------- persistence, tooltip

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolve)
    {
        base.FromTreeAttributes(tree, worldForResolve);
        Channel = transceiver.Channel.TryParse(tree.GetString(ModulatorCasting.ChannelAttr), out var channel) ? channel : null;
        Charge.Restore(tree.GetInt("units"), tree.GetInt("lastSent"));
        Input = tree.GetInt("input");
        Output = tree.GetInt("output");
        OnAir = tree.GetInt("onAir");
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        if (Channel is Channel c) tree.SetString(ModulatorCasting.ChannelAttr, c.Code);
        tree.SetInt("units", Charge.Units);
        tree.SetInt("lastSent", Charge.LastSent);
        tree.SetInt("input", Input);
        tree.SetInt("output", Output);
        tree.SetInt("onAir", OnAir);
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
    {
        base.GetBlockInfo(forPlayer, dsc);
        // Looking at a pin: only its name (appended by BlockConnection after this) belongs in the tooltip.
        var sel = forPlayer?.CurrentBlockSelection;
        if (sel != null && sel.Position.Equals(Pos) && sel.SelectionBoxIndex < Pins) return;
        if (Channel is Channel channel) dsc.AppendLine(Lang.Get("signalslink:modulator-channel", channel.Label, "#" + channel.LightRgb.ToString("X6")));
        else dsc.AppendLine(Lang.Get("signalslink:transceiver-nomodulator"));
        dsc.AppendLine(Lang.Get("signalslink:transceiver-units", Charge.Units, TransceiverCharge.MaxUnits));
        if (Charged) dsc.AppendLine(Lang.Get("signalslink:transceiver-air", OnAir, Output));
    }
}
