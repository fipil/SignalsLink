using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SignalsLink.YTT.src.probe;
using SignalsLink.YTT.src.train;
using SignalsLink.YTT.src.trainname;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;

namespace SignalsLink.YTT.src.trainmap
{
    /// <summary>
    /// Answers a player's map with their own named locomotives: the loaded ones from the world,
    /// the off-screen ones from the other mod's simulation. Nobody hears of another player's
    /// trains. TrainMapMarkers in signalslinkytt.json switches the whole thing off.
    /// </summary>
    public class TrainMapServer
    {
        private readonly ICoreServerAPI api;
        private readonly YttSurface surface;
        private readonly IServerNetworkChannel channel;
        private bool virtualsFailed;

        /// <summary>Name and owner read once per snapshot: its bytes do not change while the train is virtual.</summary>
        private readonly ConditionalWeakTable<object, Tag> tags = new ConditionalWeakTable<object, Tag>();

        private sealed class Tag
        {
            public string Name;
            public string Owner;
        }

        public TrainMapServer(ICoreServerAPI api, YttSurface surface, IServerNetworkChannel channel)
        {
            this.api = api;
            this.surface = surface;
            this.channel = channel;
        }

        private static bool Enabled => SignalsLinkYttConfigLoader.Current?.TrainMapMarkers ?? true;

        public void OnRequest(IServerPlayer player, TrainMapRequest request)
        {
            if (player?.Entity == null) return;

            if (!Enabled)
            {
                channel.SendPacket(new TrainMapPacket { Disabled = true }, player);
                return;
            }

            string uid = player.PlayerUID;
            int dimension = player.Entity.Pos.Dimension;
            List<TrainMapEntry> trains = new List<TrainMapEntry>();

            foreach (Entity entity in api.World.LoadedEntities.Values)
            {
                if (!TrainName.IsLocomotive(entity) || TrainName.OwnerOf(entity) != uid) continue;
                if (entity.Pos.Dimension != dimension) continue;

                trains.Add(new TrainMapEntry
                {
                    Name = TrainName.NameOf(entity) ?? "",
                    X = entity.Pos.X,
                    Z = entity.Pos.Z,
                    Yaw = entity.Pos.Yaw,
                });
            }

            AddVirtual(trains, uid, dimension);

            channel.SendPacket(new TrainMapPacket { Trains = trains.ToArray() }, player);
        }

        /// <summary>The simulation's trains, vehicle by vehicle; a pose per vehicle, same index.</summary>
        private void AddVirtual(List<TrainMapEntry> trains, string uid, int dimension)
        {
            if (virtualsFailed || surface == null || !surface.CanReadVirtualTrains || surface.SnapshotBytesField == null) return;

            try
            {
                if (surface.VirtualConvoysField.GetValue(surface.OffscreenSystem) is not IDictionary convoys) return;

                foreach (object convoy in convoys.Values)
                {
                    if (surface.ConvoyOrphanedField.GetValue(convoy) is true) continue;
                    if (surface.ConvoyVehiclesField.GetValue(convoy) is not IList vehicles) continue;
                    if (surface.ConvoyPosesField.GetValue(convoy) is not IList poses) continue;

                    for (int i = 0; i < vehicles.Count && i < poses.Count; i++)
                    {
                        object vehicle = vehicles[i];
                        if (!IsLocomotive(surface.SnapshotCodeField.GetValue(vehicle) as string)) continue;

                        Tag tag = TagOf(vehicle);
                        if (string.IsNullOrEmpty(tag.Owner) || tag.Owner != uid) continue;

                        object pose = poses[i];
                        // The simulation keeps a dimension per pose on newer versions; older ones ran in the normal world only.
                        int poseDimension = surface.PoseDimensionField != null ? (int)surface.PoseDimensionField.GetValue(pose) : 0;
                        if (poseDimension != dimension) continue;

                        trains.Add(new TrainMapEntry
                        {
                            Name = tag.Name ?? "",
                            X = (double)surface.PoseXField.GetValue(pose),
                            Z = (double)surface.PoseZField.GetValue(pose),
                            Yaw = surface.PoseYawField != null ? (float)surface.PoseYawField.GetValue(pose) : 0f,
                            Virtual = true,
                        });
                    }
                }
            }
            catch (Exception e)
            {
                virtualsFailed = true;
                api.Logger.Error("[SignalsLink.YTT] could not read the off-screen trains for the map: " + e
                    + " The map shows loaded trains only for the rest of this session.");
            }
        }

        /// <summary>The snapshot's code, with or without its domain.</summary>
        private static bool IsLocomotive(string code)
        {
            if (string.IsNullOrEmpty(code)) return false;

            int colon = code.IndexOf(':');
            if (colon >= 0)
            {
                if (code.Substring(0, colon) != TrainCargoHolderFinder.Domain) return false;
                code = code.Substring(colon + 1);
            }

            return code.StartsWith("sglocomotive", StringComparison.Ordinal);
        }

        /// <summary>Read once per snapshot. See SnapshotAttributes.</summary>
        private Tag TagOf(object vehicle)
        {
            if (tags.TryGetValue(vehicle, out Tag tag)) return tag;

            tag = new Tag();
            SnapshotAttributes.ReadName(surface.SnapshotBytesField.GetValue(vehicle) as byte[], out tag.Name, out tag.Owner);

            tags.Add(vehicle, tag);
            return tag;
        }
    }
}
