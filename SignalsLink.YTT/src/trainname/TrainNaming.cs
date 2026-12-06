using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace SignalsLink.YTT.src.trainname
{
    /// <summary>
    /// Naming a locomotive: a silver plaque in hand, sneaking. The click is caught in the server's
    /// interaction event, which runs before the entity's own handler and can stop it, so the other
    /// mod never sees it. Not the wrench: YTT's own wrench click on a locomotive starts taking it
    /// apart, and nobody should lose a locomotive to a typo. The first player to name one owns it.
    /// </summary>
    public sealed class TrainNaming
    {
        /// <summary>How far a player may stand from the locomotive they are naming.</summary>
        public const double Reach = 12;

        private readonly ICoreServerAPI api;
        private readonly TrainNameRegistry registry;
        private readonly IServerNetworkChannel channel;

        public TrainNaming(ICoreServerAPI api, TrainNameRegistry registry, IServerNetworkChannel channel)
        {
            this.api = api;
            this.registry = registry;
            this.channel = channel;
        }

        public void Start() => api.Event.OnPlayerInteractEntity += OnInteract;

        public void Stop() => api.Event.OnPlayerInteractEntity -= OnInteract;

        private void OnInteract(Entity entity, IPlayer byPlayer, ItemSlot slot, Vec3d hitPosition, int mode, ref EnumHandling handling)
        {
            // Mouse button 0 is the attack; anything else is the right hand.
            if (mode == 0 || !TrainName.IsLocomotive(entity) || !IsNamePlate(slot) || byPlayer?.Entity?.Controls?.Sneak != true) return;

            handling = EnumHandling.PreventDefault;

            if (byPlayer is IServerPlayer player) channel.SendPacket(Describe(entity, player), player);
        }

        /// <summary>The vanilla silver plaque (`game:plaque-fancy-silver-wall-*`), any facing.</summary>
        public static bool IsNamePlate(ItemSlot slot)
        {
            AssetLocation code = slot?.Itemstack?.Collectible?.Code;

            return code != null && code.Domain == "game" && code.Path.StartsWith("plaque-fancy-silver-", StringComparison.Ordinal);
        }

        private TrainNameOpenPacket Describe(Entity locomotive, IServerPlayer player, string error = "")
        {
            return new TrainNameOpenPacket
            {
                LocomotiveId = locomotive?.EntityId ?? 0,
                Name = TrainName.NameOf(locomotive) ?? "",
                OwnerName = TrainName.OwnerNameOf(locomotive) ?? "",
                CanEdit = locomotive != null && MayEdit(locomotive, player),
                Error = error ?? "",
            };
        }

        private static bool MayEdit(Entity locomotive, IServerPlayer player)
        {
            string owner = TrainName.OwnerOf(locomotive);

            return string.IsNullOrEmpty(owner) || owner == player.PlayerUID || player.HasPrivilege(Privilege.controlserver);
        }

        public void OnSet(IServerPlayer player, TrainNameSetPacket packet)
        {
            if (player == null || packet == null) return;

            Entity locomotive = api.World.GetEntityById(packet.LocomotiveId);

            if (!TrainName.IsLocomotive(locomotive) || !locomotive.Alive || !InReach(locomotive, player))
            {
                channel.SendPacket(Describe(null, player, "gone"), player);
                return;
            }

            if (!MayEdit(locomotive, player))
            {
                channel.SendPacket(Describe(locomotive, player, "notowner"), player);
                return;
            }

            string before = TrainName.NameOf(locomotive);
            string owner = TrainName.OwnerOf(locomotive);
            string name = packet.Name?.Trim() ?? "";

            if (string.IsNullOrEmpty(owner)) owner = player.PlayerUID;

            if (name.Length == 0)
            {
                registry.Release(before, owner);
                TrainName.Clear(locomotive);
                return;
            }

            if (!TrainName.IsValid(name))
            {
                channel.SendPacket(Describe(locomotive, player, "invalid"), player);
                return;
            }

            // Another player's name stays theirs, whoever asks - an admin included, or a dock
            // addressed by it would start loading somebody else's train.
            string holder = registry.OwnerOf(name);

            if (holder != null && holder != owner)
            {
                channel.SendPacket(Describe(locomotive, player, "taken"), player);
                return;
            }

            string ownerName = owner == player.PlayerUID ? player.PlayerName : TrainName.OwnerNameOf(locomotive);

            if (before != null && !string.Equals(before, name, StringComparison.OrdinalIgnoreCase)) registry.Release(before, owner);

            registry.Claim(name, owner, ownerName);
            TrainName.Write(locomotive, name, owner, ownerName);
        }

        private static bool InReach(Entity locomotive, IServerPlayer player)
        {
            Vec3d at = player.Entity?.Pos?.XYZ;

            return at != null && locomotive.Pos.XYZ.DistanceTo(at) <= Reach;
        }
    }
}
