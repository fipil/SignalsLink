using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace SignalsLink.YTT.src.trainname
{
    /// <summary>
    /// Keeps a locomotive's name across being picked up and put down. The other mod hands the
    /// player a fresh item and spawns a fresh entity, so without this a collision - picked up,
    /// put back on the rails - would cost the name.
    ///
    /// Four Harmony patches, each found by name and left out with a log line when the member has
    /// moved: on pickup the name is copied onto the item, on placing it is copied onto the entity
    /// that spawned during the call, the item says whose it is, and the naming click (a silver
    /// plaque, sneaking) is kept from the locomotive's own handler, which would otherwise open
    /// its dialog on the client over ours. Patched once per process; the server-only ones check
    /// the side at run time.
    /// </summary>
    public static class TrainNameCarryOver
    {
        public const string HarmonyId = "signalslinkytt.trainname";

        private const BindingFlags Anywhere =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly object Gate = new object();
        private static bool applied;
        private static Harmony harmony;

        /// <summary>True once the pickup and placing patches are both in place.</summary>
        public static bool CarriesOver { get; private set; }

        /// <summary>Locomotives spawned while the placing call runs; null outside of it.</summary>
        private static List<Entity> spawning;

        private static bool complained;

        /// <summary>
        /// Patches once for the process, whichever side asks first. Never throws: a name that does
        /// not survive pickup is a pity, a bridge that takes the game down is not.
        /// </summary>
        public static void Apply(ICoreAPI api)
        {
            lock (Gate)
            {
                if (applied) return;
                applied = true;
            }

            try
            {
                Type item = api.ClassRegistry.GetItemClass("yangtransport.sglocomotive");

                if (item == null)
                {
                    api.Logger.Warning("[SignalsLink.YTT] the locomotive item class is not registered; train names will not survive pickup.");
                    return;
                }

                Type locomotive = TypeNamed(item.Assembly, "EntityStandardGaugeLocomotive");

                MethodInfo pickup = locomotive?.GetMethod("ServerTryPickup", Anywhere, null, new[] { typeof(EntityAgent) }, null);
                MethodInfo place = item.GetMethod("OnHeldInteractStart", Anywhere, null,
                    new[] { typeof(ItemSlot), typeof(EntityAgent), typeof(BlockSelection), typeof(EntitySelection), typeof(bool), typeof(EnumHandHandling).MakeByRefType() }, null);
                MethodInfo info = item.GetMethod("GetHeldItemInfo", Anywhere, null,
                    new[] { typeof(ItemSlot), typeof(StringBuilder), typeof(IWorldAccessor), typeof(bool) }, null);
                MethodInfo interact = locomotive?.GetMethod("OnInteract", Anywhere, null,
                    new[] { typeof(EntityAgent), typeof(ItemSlot), typeof(Vec3d), typeof(EnumInteractMode) }, null);

                harmony = new Harmony(HarmonyId);
                Type self = typeof(TrainNameCarryOver);

                if (pickup != null && place != null)
                {
                    harmony.Patch(pickup,
                        prefix: new HarmonyMethod(self.GetMethod(nameof(PickupPrefix), Anywhere)),
                        postfix: new HarmonyMethod(self.GetMethod(nameof(PickupPostfix), Anywhere)));
                    harmony.Patch(place,
                        prefix: new HarmonyMethod(self.GetMethod(nameof(PlacePrefix), Anywhere)),
                        postfix: new HarmonyMethod(self.GetMethod(nameof(PlacePostfix), Anywhere)));
                    CarriesOver = true;
                }
                else
                {
                    api.Logger.Warning("[SignalsLink.YTT] " + (pickup == null ? "EntityStandardGaugeLocomotive.ServerTryPickup" : "ItemStandardGaugeLocomotive.OnHeldInteractStart")
                        + " was not found; train names will not survive pickup.");
                }

                if (info != null)
                {
                    harmony.Patch(info, postfix: new HarmonyMethod(self.GetMethod(nameof(InfoPostfix), Anywhere)));
                }

                if (interact != null)
                {
                    harmony.Patch(interact, prefix: new HarmonyMethod(self.GetMethod(nameof(InteractPrefix), Anywhere)));
                }
                else
                {
                    api.Logger.Warning("[SignalsLink.YTT] EntityStandardGaugeLocomotive.OnInteract was not found; the naming click will also open the locomotive's own dialog.");
                }
            }
            catch (Exception e)
            {
                CarriesOver = false;
                api.Logger.Warning("[SignalsLink.YTT] patching the locomotive for train names failed; names will not survive pickup: " + e.Message);
            }
        }

        /// <summary>Server only: which locomotives come into being, so placing can find its own.</summary>
        public static void Watch(ICoreServerAPI api)
        {
            api.Event.OnEntitySpawn += OnSpawn;
        }

        public static void Unwatch(ICoreServerAPI api)
        {
            api.Event.OnEntitySpawn -= OnSpawn;
        }

        private static void OnSpawn(Entity entity)
        {
            if (spawning != null && TrainName.IsLocomotive(entity)) spawning.Add(entity);
        }

        private static Type TypeNamed(Assembly assembly, string name)
        {
            foreach (Type type in assembly.GetTypes())
            {
                if (type.Name == name) return type;
            }

            return null;
        }

        // ------------------------------------------------------------------ pickup

        private static void PickupPrefix(Entity __instance, out ITreeAttribute __state)
        {
            __state = __instance?.World?.Side == EnumAppSide.Server ? TrainName.Copy(TrainName.TreeOf(__instance)) : null;
        }

        private static void PickupPostfix(Entity __instance, EntityAgent byEntity, ITreeAttribute __state)
        {
            if (__state == null) return;

            try
            {
                // Still alive means the pickup was refused; the name stays where it is.
                if (__instance.Alive) return;

                ItemSlot slot = FreshStackIn(byEntity as EntityPlayer, __instance.Code);

                if (slot != null)
                {
                    TrainName.Write(slot.Itemstack, __state);
                    slot.MarkDirty();
                    return;
                }

                // The inventory was full and the item fell to the ground.
                Entity[] dropped = __instance.World.GetEntitiesAround(__instance.Pos.XYZ, 4, 4,
                    e => e is EntityItem item && item.Itemstack?.Collectible?.Code == __instance.Code && TrainName.TreeOf(item.Itemstack) == null);

                if (dropped != null && dropped.Length > 0 && dropped[0] is EntityItem fallen)
                {
                    ItemStack stack = fallen.Itemstack;
                    TrainName.Write(stack, __state);
                    fallen.Itemstack = stack;
                }
            }
            catch (Exception e)
            {
                Complain(__instance?.World, "pickup", e);
            }
        }

        /// <summary>The locomotive item this player just received: same code, no name yet, hotbar first.</summary>
        private static ItemSlot FreshStackIn(EntityPlayer player, AssetLocation code)
        {
            IPlayerInventoryManager manager = player?.Player?.InventoryManager;
            if (manager == null) return null;

            foreach (string className in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
            {
                IInventory inventory = manager.GetOwnInventory(className);
                if (inventory == null) continue;

                foreach (ItemSlot slot in inventory)
                {
                    ItemStack stack = slot?.Itemstack;
                    if (stack?.Collectible?.Code == null || !stack.Collectible.Code.Equals(code)) continue;
                    if (TrainName.TreeOf(stack) != null) continue;

                    return slot;
                }
            }

            return null;
        }

        // ------------------------------------------------------------------ placing

        private static void PlacePrefix(ItemSlot slot, EntityAgent byEntity, out ITreeAttribute __state)
        {
            __state = null;

            if (byEntity?.World?.Side != EnumAppSide.Server) return;

            __state = TrainName.Copy(TrainName.TreeOf(slot?.Itemstack));
            if (__state != null) spawning = new List<Entity>();
        }

        private static void PlacePostfix(EntityAgent byEntity, ITreeAttribute __state)
        {
            if (__state == null) return;

            List<Entity> spawned = spawning;
            spawning = null;

            try
            {
                if (spawned == null) return;

                foreach (Entity entity in spawned)
                {
                    if (TrainName.TreeOf(entity) == null) TrainName.Write(entity, __state);
                }
            }
            catch (Exception e)
            {
                Complain(byEntity?.World, "placing", e);
            }
        }

        // ------------------------------------------------------------------ the naming click

        /// <summary>
        /// The naming click is ours on both sides: false skips the locomotive's handler, so the
        /// client opens no dialog of its own and the server runs nothing the event did not already
        /// stop.
        /// </summary>
        private static bool InteractPrefix(EntityAgent byEntity, ItemSlot itemSlot, EnumInteractMode mode)
        {
            return !(mode == EnumInteractMode.Interact && byEntity?.Controls?.Sneak == true && TrainNaming.IsNamePlate(itemSlot));
        }

        // ------------------------------------------------------------------ the item

        private static void InfoPostfix(ItemSlot inputSlot, StringBuilder description)
        {
            try
            {
                ITreeAttribute tree = TrainName.TreeOf(inputSlot?.Itemstack);
                if (tree == null) return;

                description.AppendLine(Lang.Get("signalslinkytt:trainname-iteminfo",
                    tree.GetString(TrainName.NameKey, ""), tree.GetString(TrainName.OwnerNameKey, "")));
            }
            catch (Exception)
            {
                // A tooltip is never worth an exception in the other mod's method.
            }
        }

        private static void Complain(IWorldAccessor world, string what, Exception e)
        {
            if (complained) return;
            complained = true;

            world?.Logger?.Warning("[SignalsLink.YTT] carrying a train name over on " + what + " failed: " + e.Message);
        }
    }
}
