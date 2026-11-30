using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// Teaches the vanilla crucible the modulator alloy. The crucible only melts loads of metals into alloys from a
/// fixed list, and an alloy output cannot carry a channel; so the three methods that decide what a crucible load
/// becomes get a prefix that takes the modulator load (see <see cref="ModulatorRecipe"/>) and leaves everything
/// else to the game. A fourth prefix remembers who is pouring, which the ring mold needs to judge the claim.
/// </summary>
public class ModulatorCasting : ModSystem
{
    public const string AlloyCode = "signalslink:modulatoralloy-modulator";
    public const string ChannelAttr = "channel";

    private static ICoreAPI api;
    private Harmony harmony;

    /// <summary>The player pouring a crucible right now, for the mold that receives the metal; null between pours.</summary>
    public static IPlayer Pourer { get; private set; }

    public override void Start(ICoreAPI api)
    {
        ModulatorCasting.api = api;
        harmony = new Harmony("signalslink.modulatorcasting");
        harmony.Patch(AccessTools.Method(typeof(BlockSmeltingContainer), nameof(BlockSmeltingContainer.CanSmelt)),
            prefix: new HarmonyMethod(AccessTools.Method(typeof(ModulatorCasting), nameof(CanSmeltPrefix))));
        harmony.Patch(AccessTools.Method(typeof(BlockSmeltingContainer), nameof(BlockSmeltingContainer.DoSmelt)),
            prefix: new HarmonyMethod(AccessTools.Method(typeof(ModulatorCasting), nameof(DoSmeltPrefix))));
        harmony.Patch(AccessTools.Method(typeof(BlockSmeltingContainer), nameof(BlockSmeltingContainer.GetOutputText)),
            prefix: new HarmonyMethod(AccessTools.Method(typeof(ModulatorCasting), nameof(GetOutputTextPrefix))));
        harmony.Patch(AccessTools.Method(typeof(BlockSmeltedContainer), nameof(BlockSmeltedContainer.OnHeldInteractStep)),
            prefix: new HarmonyMethod(AccessTools.Method(typeof(ModulatorCasting), nameof(PourPrefix))),
            finalizer: new HarmonyMethod(AccessTools.Method(typeof(ModulatorCasting), nameof(PourFinalizer))));
    }

    public override void Dispose()
    {
        harmony?.UnpatchAll("signalslink.modulatorcasting");
        harmony = null;
        Pourer = null;
        base.Dispose();
    }

    /// <summary>The channel of a modulator alloy or ring stack, if it carries one.</summary>
    public static Channel? ChannelOf(ItemStack stack)
    {
        string code = stack?.Attributes?.GetString(ChannelAttr);
        return Channel.TryParse(code, out var channel) ? channel : null;
    }

    public static ItemStack AlloyStack(IWorldAccessor world, Channel channel)
    {
        var item = world.GetItem(new AssetLocation(AlloyCode));
        if (item == null) return null;
        var stack = new ItemStack(item);
        stack.Attributes.SetString(ChannelAttr, channel.Code);
        return stack;
    }

    private static bool TryMatch(BlockSmeltingContainer crucible, IWorldAccessor world, ISlotProvider slots, out Channel channel)
    {
        channel = default;
        if (slots == null) return false;
        var stacks = crucible.GetIngredients(world, slots);
        var load = new List<(string, int)>();
        foreach (var stack in stacks)
            if (stack?.Collectible?.Code != null) load.Add((stack.Collectible.Code.ToShortString(), stack.StackSize));
        return ModulatorRecipe.TryMatch(load, out channel);
    }

    // ---------------------------------------------------------------- crucible

    public static bool CanSmeltPrefix(BlockSmeltingContainer __instance, IWorldAccessor world, ISlotProvider cookingSlotsProvider, ref bool __result)
    {
        if (!TryMatch(__instance, world, cookingSlotsProvider, out _)) return true;
        __result = world.GetItem(new AssetLocation(AlloyCode)) != null;
        return false;
    }

    public static bool DoSmeltPrefix(BlockSmeltingContainer __instance, IWorldAccessor world, ISlotProvider cookingSlotsProvider, ItemSlot inputSlot, ItemSlot outputSlot)
    {
        if (!TryMatch(__instance, world, cookingSlotsProvider, out var channel)) return true;
        var smelted = AlloyStack(world, channel);
        if (smelted == null) return true;

        var stacks = __instance.GetIngredients(world, cookingSlotsProvider);
        Block block = world.GetBlock(__instance.CodeWithVariant("type", "smelted"));
        var outputStack = new ItemStack(block);
        ((BlockSmeltedContainer)block).SetContents(outputStack, smelted, ModulatorRecipe.Units);
        outputStack.Collectible.SetTemperature(world, outputStack, __instance.GetIngredientsTemperature(world, stacks));
        outputSlot.Itemstack = outputStack;
        inputSlot.Itemstack = null;
        for (int i = 0; i < cookingSlotsProvider.Slots.Length; i++) cookingSlotsProvider.Slots[i].Itemstack = null;
        return false;
    }

    public static bool GetOutputTextPrefix(IWorldAccessor world, ISlotProvider cookingSlotsProvider, ItemSlot inputSlot, ref string __result)
    {
        if (inputSlot?.Itemstack?.Collectible is not BlockSmeltingContainer crucible) return true;
        if (!TryMatch(crucible, world, cookingSlotsProvider, out var channel)) return true;
        __result = Lang.Get("signalslink:crucible-modulator", ModulatorRecipe.Units, channel.Label);
        return false;
    }

    // ---------------------------------------------------------------- who pours

    public static void PourPrefix(EntityAgent byEntity)
    {
        Pourer = byEntity is EntityPlayer player ? byEntity.World.PlayerByUid(player.PlayerUID) : null;
    }

    public static void PourFinalizer()
    {
        Pourer = null;
    }
}
