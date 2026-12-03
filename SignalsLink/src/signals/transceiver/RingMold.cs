using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// The clay mold for modulator rings. Placed and fired, it takes a bed of crushed pigment thrown in by hand
/// (cinnabar, olivine, lapis lazuli, each up to 9 pieces, the rest spat out beside it); the bed's counts are the
/// channel and a plate on the cavity floors shows the mixed colour, grey when that channel is not the thrower's to
/// take. Then 100 units of modulator alloy go in and four rings come out, if the mold is cream-fired, the bed is
/// not empty and the channel is free or the thrower's own; otherwise the alloy sets dead and comes out as dust.
/// Nothing is said about any of it: the grey bed is the only hint. Picking the mold up spills the bed.
/// </summary>
public class BlockRingMold : BlockToolMold
{
    private static Pigment? HeldPigment(IPlayer player) =>
        Pigments.Of(player?.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Collectible?.Code?.Path);

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
    {
        if (world.BlockAccessor.GetBlockEntity(blockSel?.Position) is not BERingMold be) return base.OnBlockInteractStart(world, byPlayer, blockSel);

        if (be.TakesPigment && HeldPigment(byPlayer) is Pigment pigment)
        {
            bool onePiece = byPlayer.Entity.Controls.ShiftKey;
            if (world.Side == EnumAppSide.Server) be.Throw(byPlayer, byPlayer.InventoryManager.ActiveHotbarSlot, pigment, !onePiece);
            else
            {
                byPlayer.Entity.StartAnimation("interactstatic");
                int pieces = onePiece ? 1 : byPlayer.InventoryManager.ActiveHotbarSlot.Itemstack?.StackSize ?? 1;
                be.ThrowSeen(byPlayer, pigment, pieces);
            }
            return true;
        }

        // Picking the empty mold up (empty hand or another mold in hand, as vanilla has it) spills the bed first.
        var held = byPlayer?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
        bool pickingUp = be.FillLevel == 0 && !byPlayer.Entity.Controls.ShiftKey
            && (held == null || held.Collectible is BlockToolMold || held.Collectible is BlockIngotMold);
        if (pickingUp && !be.Bed.IsEmpty && world.Side == EnumAppSide.Server) be.Spill();

        return base.OnBlockInteractStart(world, byPlayer, blockSel);
    }

    public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
    {
        if (world.BlockAccessor.GetBlockEntity(pos) is not BERingMold be) return new[] { new ItemStack(this) };
        var stacks = new List<ItemStack>();
        if (be.GetStateAwareMold() is ItemStack[] mold) stacks.AddRange(mold);
        stacks.AddRange(be.BedStacks());
        if (be.IsFull && be.IsHardened) stacks.AddRange(be.Output());
        return stacks.ToArray();
    }
}

public class BERingMold : BlockEntityToolMold, ILiquidMetalSink
{
    public const int RingsPerMold = 4;
    /// <summary>Only this firing is inert to the alloy; every other colour casts dead.</summary>
    public const string LiveColour = "cream";
    /// <summary>How hot a fresh pour is taken to be: the fumes are full at this and gone below 100.</summary>
    public const float PourTemperature = 1100f;
    private static readonly AssetLocation DeadTexture = new("signalslink", "block/modulator-dead.png");

    public PigmentBed Bed { get; private set; } = new();
    /// <summary>The bed's channel is not the thrower's to take: the plate shows grey.</summary>
    public bool BedGrey { get; private set; }
    private string bedByUid, bedByName;

    /// <summary>Set by the first pour: the channel the rings will carry, or null for a dead cast.</summary>
    public Channel? CastChannel { get; private set; }
    public bool Dead { get; private set; }

    // Bumped by every throw and synced, so the client can drop the powder from the thrower's hand.
    public int ThrowPulse { get; private set; }
    public Pigment LastThrown { get; private set; }
    public int LastThrownPieces { get; private set; }
    public string ThrowerUid => bedByUid;

    // Client: the bed's colour changes only once the thrown powder has landed, so the plate keeps showing the
    // previous bed for the flight time after every throw.
    public const int ColourDelayMs = 400;   // settled in game 2026-12-03
    private PigmentBed shownBed = new();
    private bool shownGrey;
    private long holdUntil;
    private int shownPulse = -1;

    /// <summary>Client: the bed and greyness to draw right now.</summary>
    public (PigmentBed bed, bool grey) Displayed(long nowMs)
    {
        if (nowMs >= holdUntil) { shownBed = PigmentBed.Parse(Bed.Code); shownGrey = BedGrey; }
        return (shownBed, shownGrey);
    }

    private CastingFumes fumes;
    private RingMoldEffects effects;

    /// <summary>Client: the local player's click, before the server answers: the grains fly and the colour waits.</summary>
    public void ThrowSeen(IPlayer thrower, Pigment pigment, int pieces)
    {
        if (Api?.Side != EnumAppSide.Client) return;
        if (Api.World.ElapsedMilliseconds >= holdUntil) { shownBed = PigmentBed.Parse(Bed.Code); shownGrey = BedGrey; }
        holdUntil = Api.World.ElapsedMilliseconds + ColourDelayMs;
        effects?.ThrowNow(thrower, pigment, pieces);
    }

    public bool IsCream => Block?.Variant?["color"] == LiveColour;
    public bool TakesPigment => !Shattered && FillLevel == 0 && MetalContent == null && CanReceiveAny;

    /// <summary>0..1: how much temporal fume the cooling cast gives off right now.</summary>
    public float FumeIntensity => MetalContent == null ? 0 : GameMath.Clamp((Temperature - 100f) / (PourTemperature - 100f), 0f, 1f);

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        fumes = api.ModLoader.GetModSystem<CastingFumes>();
        fumes?.Add(this);
        if (api.Side == EnumAppSide.Client)
        {
            api.ModLoader.GetModSystem<RingMoldRenderer>()?.Add(this);
            effects = new RingMoldEffects(this, api as ICoreClientAPI);
            RegisterGameTickListener(effects.Tick, 100);
            // The base renderer names the metal's texture from its code; a dead cast shows dark alloy instead.
            RegisterGameTickListener(_ => { if (Dead && renderer != null && MetalContent != null) renderer.TextureName = DeadTexture; }, 200);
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
        fumes?.Remove(this);
        if (Api?.Side == EnumAppSide.Client) Api.ModLoader.GetModSystem<RingMoldRenderer>()?.Remove(this);
    }

    // ---------------------------------------------------------------- the bed

    /// <summary>Server: the player throws the stack in hand (or one piece); what does not fit lands beside the mold.</summary>
    public void Throw(IPlayer player, ItemSlot slot, Pigment pigment, bool wholeStack)
    {
        if (slot?.Itemstack == null || !TakesPigment) return;
        int pieces = wholeStack ? slot.Itemstack.StackSize : 1;
        int accepted = Bed.Add(pigment, pieces);
        var thrown = slot.TakeOut(pieces);
        slot.MarkDirty();
        int overflow = pieces - accepted;
        if (overflow > 0 && thrown != null)
        {
            thrown.StackSize = overflow;
            Api.World.SpawnItemEntity(thrown, Pos.ToVec3d().Add(0.5, 0.3, 0.5), new Vec3d(0.1 - Api.World.Rand.NextDouble() * 0.2, 0.1, 0.1 - Api.World.Rand.NextDouble() * 0.2));
        }
        bedByUid = player.PlayerUID;
        bedByName = player.PlayerName;
        BedGrey = Bed.Channel is Channel channel && (Api.ModLoader.GetModSystem<ModulatorChannels>()?.WouldRefuse(channel, bedByUid) ?? true);
        LastThrown = pigment;
        LastThrownPieces = pieces;
        ThrowPulse++;
        MarkDirty();
    }

    /// <summary>Server: the bed falls out as loose powder where the mold stands.</summary>
    public void Spill()
    {
        foreach (var stack in BedStacks())
            Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 0.2, 0.5));
        Bed.Clear();
        BedGrey = false;
        MarkDirty();
    }

    /// <summary>The bed as items, by pigment.</summary>
    public ItemStack[] BedStacks()
    {
        var stacks = new List<ItemStack>();
        for (int i = 0; i < Pigments.Codes.Length; i++)
        {
            int n = Bed.Count((Pigment)i);
            if (n <= 0) continue;
            var item = Api.World.GetItem(new AssetLocation("game", Pigments.Codes[i]));
            if (item != null) stacks.Add(new ItemStack(item, n));
        }
        return stacks.ToArray();
    }

    // ---------------------------------------------------------------- the pour

    // Re-implements the sink: the vanilla method is not virtual and the first pour is where the cast is decided.
    public new void ReceiveLiquidMetal(ItemStack metal, ref int amount, float temperature)
    {
        if (Api.Side == EnumAppSide.Server && FillLevel == 0 && MetalContent == null) Judge();
        base.ReceiveLiquidMetal(metal, ref amount, temperature);
    }

    private void Judge()
    {
        bool live = false;
        if (IsCream && Bed.Channel is Channel channel)
        {
            var verdict = Api.ModLoader.GetModSystem<ModulatorChannels>()?.Claim(channel, bedByUid, bedByName) ?? ChannelClaims.Verdict.Taken;
            live = verdict is ChannelClaims.Verdict.Granted or ChannelClaims.Verdict.Owned;
            if (live) CastChannel = channel;
        }
        Dead = !live;
        if (Dead) CastChannel = null;
        Bed.Clear();
        BedGrey = false;
        MarkDirty();
    }

    /// <summary>What a full, hardened mold gives: four rings of the channel, or four piles of dust.</summary>
    public ItemStack[] Output()
    {
        if (MetalContent == null) return Array.Empty<ItemStack>();
        if (Dead || CastChannel == null)
        {
            var dust = Api.World.GetItem(new AssetLocation(Modulator.DustCode));
            return dust == null ? Array.Empty<ItemStack>() : new[] { new ItemStack(dust, RingsPerMold) };
        }
        var ring = Api.World.GetItem(new AssetLocation(Modulator.RingCode));
        if (ring == null) return Array.Empty<ItemStack>();
        var stack = new ItemStack(ring, RingsPerMold);
        stack.Attributes.SetString(Modulator.ChannelAttr, CastChannel.Value.Code);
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
            CastChannel = null;
            MarkDirty();
        }
        UpdateRenderer();
        return true;
    }

    // ---------------------------------------------------------------- persistence

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolve)
    {
        base.FromTreeAttributes(tree, worldForResolve);
        Bed = PigmentBed.Parse(tree.GetString("bed"));
        BedGrey = tree.GetBool("bedGrey");
        bedByUid = tree.GetString("bedByUid");
        bedByName = tree.GetString("bedByName");
        CastChannel = Channel.TryParse(tree.GetString("castChannel"), out var c) ? c : null;
        Dead = tree.GetBool("dead");
        ThrowPulse = tree.GetInt("throwPulse");
        LastThrown = (Pigment)tree.GetInt("lastThrown");
        LastThrownPieces = tree.GetInt("lastThrownPieces");
        if (Api?.Side == EnumAppSide.Client)
        {
            // a new throw: hold the old colour while the powder is in the air; the first sync shows the bed as it is
            long now = Api.World.ElapsedMilliseconds;
            if (shownPulse >= 0 && ThrowPulse != shownPulse) { if (now >= holdUntil) holdUntil = now + ColourDelayMs; }   // our own click already set it
            else if (now >= holdUntil) { shownBed = PigmentBed.Parse(Bed.Code); shownGrey = BedGrey; }
            shownPulse = ThrowPulse;
        }
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        tree.SetString("bed", Bed.Code);
        tree.SetBool("bedGrey", BedGrey);
        if (bedByUid != null) tree.SetString("bedByUid", bedByUid);
        if (bedByName != null) tree.SetString("bedByName", bedByName);
        if (CastChannel is Channel c) tree.SetString("castChannel", c.Code);
        tree.SetBool("dead", Dead);
        tree.SetInt("throwPulse", ThrowPulse);
        tree.SetInt("lastThrown", (int)LastThrown);
        tree.SetInt("lastThrownPieces", LastThrownPieces);
    }
}
