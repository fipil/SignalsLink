using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// The fired clay mold for modulator rings: a tool mold that takes 100 units of modulator alloy and gives four
/// rings of its channel. The first pour decides whether the pourer may cast that channel; refused, the alloy
/// cools dead and comes out as useless dust.
/// </summary>
public class BlockRingMold : BlockToolMold
{
    public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
    {
        if (world.BlockAccessor.GetBlockEntity(pos) is not BERingMold be) return new[] { new ItemStack(this) };
        var stacks = new List<ItemStack>();
        if (be.GetStateAwareMold() is ItemStack[] mold) stacks.AddRange(mold);
        if (be.IsFull && be.IsHardened) stacks.AddRange(be.Output());
        return stacks.ToArray();
    }
}

public class BERingMold : BlockEntityToolMold, ILiquidMetalSink
{
    public const int RingsPerMold = 4;
    public const string RingCode = "signalslink:modulatorring";
    public const string DustCode = "signalslink:modulatordust";
    private static readonly AssetLocation DeadTexture = new("signalslink", "block/modulator-dead.png");

    /// <summary>The claim was refused at the first pour: the alloy is dead and comes out as dust.</summary>
    public bool Dead;
    private string refusedFor;

    public Channel? Channel => ModulatorCasting.ChannelOf(MetalContent);

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        // The base renderer names the metal's texture from its code; a dead mold shows dark alloy instead.
        if (api.Side == EnumAppSide.Client) RegisterGameTickListener(_ => { if (Dead && renderer != null && MetalContent != null) renderer.TextureName = DeadTexture; }, 200);
    }

    // Re-implements the sink: the vanilla method is not virtual and the first pour is where the claim is judged.
    public new void ReceiveLiquidMetal(ItemStack metal, ref int amount, float temperature)
    {
        if (Api.Side == EnumAppSide.Server && FillLevel == 0 && MetalContent == null) Judge(metal);
        base.ReceiveLiquidMetal(metal, ref amount, temperature);
    }

    private void Judge(ItemStack metal)
    {
        var channel = ModulatorCasting.ChannelOf(metal);
        if (channel == null) return;
        var channels = Api.ModLoader.GetModSystem<ModulatorChannels>();
        var pourer = ModulatorCasting.Pourer;
        var verdict = channels.Claim(channel.Value, pourer);
        Dead = verdict is not (ChannelClaims.Verdict.Granted or ChannelClaims.Verdict.Owned);
        refusedFor = null;
        if (Dead)
        {
            refusedFor = verdict == ChannelClaims.Verdict.Taken ? channels.Owner(channel.Value)?.PlayerName : null;
            if (pourer is IServerPlayer player)
            {
                string key = verdict == ChannelClaims.Verdict.Taken ? "signalslink:modulator-taken" : "signalslink:modulator-overlimit";
                (Api as ICoreServerAPI)?.SendIngameError(player, "modulatorrefused", Lang.Get(key, refusedFor ?? "?", channels.Limit));
            }
        }
        MarkDirty();
    }

    /// <summary>What a full, hardened mold gives: four rings of the channel, or four piles of dust.</summary>
    public ItemStack[] Output()
    {
        if (MetalContent == null) return System.Array.Empty<ItemStack>();
        if (Dead)
        {
            var dust = Api.World.GetItem(new AssetLocation(DustCode));
            return dust == null ? System.Array.Empty<ItemStack>() : new[] { new ItemStack(dust, RingsPerMold) };
        }
        var ring = Api.World.GetItem(new AssetLocation(RingCode));
        var channel = Channel;
        if (ring == null || channel == null) return System.Array.Empty<ItemStack>();
        var stack = new ItemStack(ring, RingsPerMold);
        stack.Attributes.SetString(ModulatorCasting.ChannelAttr, channel.Value.Code);
        return new[] { stack };
    }

    protected override bool TryTakeContents(IPlayer byPlayer)
    {
        if (Shattered || MetalContent == null || FillLevel == 0) return false;
        if (!IsFull || !IsHardened) return false;

        Api.World.PlaySoundAt(new AssetLocation("sounds/block/ingot"), Pos, -0.5, byPlayer, false);
        if (Api is ICoreServerAPI)
        {
            foreach (var stack in Output())
            {
                int quantity = stack.StackSize;
                if (!byPlayer.InventoryManager.TryGiveItemstack(stack)) Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 0.2, 0.5));
                Api.World.Logger.Audit("{0} Took {1}x{2} from Ring mold at {3}.", byPlayer.PlayerName, quantity, stack.Collectible.Code, Pos);
            }
            MetalContent = null;
            FillLevel = 0;
            Dead = false;
            refusedFor = null;
            MarkDirty();
        }
        UpdateRenderer();
        return true;
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolve)
    {
        base.FromTreeAttributes(tree, worldForResolve);
        Dead = tree.GetBool("dead");
        refusedFor = tree.GetString("refusedFor");
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        tree.SetBool("dead", Dead);
        if (refusedFor != null) tree.SetString("refusedFor", refusedFor);
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
    {
        base.GetBlockInfo(forPlayer, dsc);
        if (Channel is Channel channel) dsc.AppendLine(Lang.Get("signalslink:modulator-channel", channel.Label, "#" + channel.LightRgb.ToString("X6")));
        if (Dead) dsc.AppendLine(Lang.Get(refusedFor == null ? "signalslink:modulator-dead" : "signalslink:modulator-dead-taken", refusedFor));
    }
}
