using System;
using System.Collections.Generic;
using SignalsLink.src.signals.cargo;
using SignalsLink.src.signals.paperConditions;
using SignalsLink.src.signals.vehicle;
using SignalsLink.YTT.src.probe;
using SignalsLink.YTT.src.trainname;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace SignalsLink.YTT.src.train
{
    /// <summary>What <c>unload train north 3 engine</c> asked for.</summary>
    public sealed class TrainSelector : ICargoSelector
    {
        /// <summary>Narrows the search to one side of the device, or null for all round.</summary>
        public BlockFacing Direction { get; }

        /// <summary>
        /// How many blocks away the track is, counted by stepping off the device - <c>north5</c>.
        /// Null means any distance on that side.
        /// </summary>
        public int? Distance { get; }

        /// <summary>Which vehicle, counted from the head of the convoy; null for all of them.</summary>
        public int? WagonIndex { get; }

        /// <summary>Only the steam engine's own holds - its fuel and its water.</summary>
        public bool EngineOnly { get; }

        /// <summary>
        /// Only vehicles of this kind (see <see cref="TrainVehicleKind"/>), or null for any. With a
        /// kind, <see cref="WagonIndex"/> counts among vehicles of that kind.
        /// </summary>
        public string Kind { get; }

        /// <summary>Only the refrigerant slots of refrigerated wagons - where the ice goes.</summary>
        public bool IceOnly { get; }

        /// <summary>
        /// Only a train whose locomotive answers to this name - <c>#Expres</c>, or <c>#Fipil-*</c>
        /// for every name with that beginning. Null for any train. See <see cref="TrainName"/>.
        /// </summary>
        public string Name { get; }

        public TrainSelector(BlockFacing direction, int? wagonIndex, bool engineOnly, int? distance = null,
            string kind = null, bool iceOnly = false, string name = null)
        {
            Direction = direction;
            WagonIndex = wagonIndex;
            EngineOnly = engineOnly;
            Distance = distance;
            Kind = kind;
            IceOnly = iceOnly;
            Name = name;
        }
    }

    /// <summary>One storage point of one vehicle.</summary>
    public sealed class TrainHold : ICargoHold
    {
        private readonly YttPersistence persistence;
        private readonly Entity entity;
        private readonly InventoryBase inventory;
        private readonly Action<Entity> onSaved;

        public TrainHold(YttPersistence persistence, Entity entity, InventoryBase inventory, string code,
            Action<Entity> onSaved = null)
        {
            this.persistence = persistence;
            this.entity = entity;
            this.inventory = inventory;
            this.onSaved = onSaved;

            Code = code + " " + entity.EntityId;
        }

        public string Code { get; }

        public IInventory Inventory => inventory;

        /// <summary>A wagon is an inventory, not a place: its slots are written to directly.</summary>
        public BlockPos Pos => null;

        public bool IsEmpty => inventory.Empty;

        public void MarkDirty()
        {
            // A wagon saves itself off its dirty slots; an engine has to be asked.
            onSaved?.Invoke(entity);

            persistence.VerifyFirstTransfer(entity, snapshot);
        }

        /// <summary>Before anything moves, and only while that one check is still to come.</summary>
        public string TakeSnapshot()
        {
            if (persistence?.NeedsSnapshot != true) return null;

            snapshot ??= persistence.Snapshot(entity);
            return snapshot;
        }

        private string snapshot;
    }

    /// <summary>
    /// A train standing at the platform: every hold of every vehicle that matched, nearest first.
    /// </summary>
    public sealed class TrainHolder : ICargoHolder
    {
        public IReadOnlyList<ICargoHold> Holds { get; }

        /// <summary>Stopped - which for a train is what "ready" means.</summary>
        public bool IsReady { get; }

        public TrainHolder(IReadOnlyList<ICargoHold> holds, bool ready)
        {
            Holds = holds;
            IsReady = ready;
        }

        public void Refresh()
        {
            foreach (ICargoHold hold in Holds)
            {
                if (hold is TrainHold train) train.TakeSnapshot();
            }
        }
    }

    /// <summary>
    /// Finds the train standing at the dock: the nearest vehicle in reach names it, and the whole
    /// convoy is taken. Vehicles are recognised by the domain of their entity code and the name
    /// of a behavior, never by a type.
    /// </summary>
    public class TrainCargoHolderFinder : ICargoHolderFinder
    {
        public const string KeywordText = "train";

        /// <summary>The mod whose vehicles these are.</summary>
        public const string Domain = "yangtransport";

        /// <summary>
        /// How far from the device to look for the nearest vehicle. Measured to a vehicle's
        /// position, which sits about a block behind its front, not to its body.
        /// </summary>
        public const int SearchRadius = 12;

        private readonly YttSurface surface;
        private readonly YttPersistence persistence;
        private readonly YttStorage storage;
        private readonly YttEngine engine;
        private readonly StandingWatch standing = new StandingWatch();
        private readonly VehicleSightings sightings = new VehicleSightings();

        /// <summary>
        /// The probe is left out when only the header vocabulary is wanted - reading a header must
        /// work with no game and no other mod.
        /// </summary>
        public TrainCargoHolderFinder(YttSurface surface = null, YttPersistence persistence = null)
        {
            this.surface = surface;
            this.persistence = persistence;
            storage = new YttStorage(surface, persistence);
            engine = new YttEngine(surface);
            refrigeration = new YttRefrigeration(surface, persistence);
        }

        private readonly YttRefrigeration refrigeration;

        public string Keyword => KeywordText;

        /// <summary>
        /// A train moves, so nothing about it may be remembered between ticks - and stopped-or-not
        /// needs a fresh look anyway.
        /// </summary>
        public bool Cacheable => false;

        public bool TryParseHeader(IReadOnlyList<string> tokens, PaperErrorSink errors, out ICargoSelector selector)
        {
            selector = null;

            BlockFacing direction = null;
            int? distance = null;
            int? wagon = null;
            bool engine = false;
            string kind = null;
            string kindToken = null;
            bool ice = false;
            string name = null;

            foreach (string token in tokens ?? Array.Empty<string>())
            {
                // A name is marked, so a misspelt word is still reported rather than hunted for.
                if (token.Length > 0 && token[0] == TrainName.HeaderMark)
                {
                    string pattern = token.Substring(1);

                    if (!TrainName.IsValidPattern(pattern))
                    {
                        errors?.Add(token, "holderspec");
                        return false;
                    }

                    name = pattern;
                    continue;
                }

                BlockFacing facing = HeaderDirection.TryParse(token, out int? steps);

                if (facing != null)
                {
                    // Out of reach can never match, and a header that matches nothing is the
                    // hardest kind to debug. Say so while the paper is being written.
                    if (steps != null && (steps < 1 || steps > SearchRadius))
                    {
                        errors?.Add(token, "holderspec");
                        return false;
                    }

                    direction = facing;
                    distance = steps;
                    continue;
                }

                if (token.Equals("engine", StringComparison.OrdinalIgnoreCase))
                {
                    engine = true;
                    continue;
                }

                if (token.Equals("ice", StringComparison.OrdinalIgnoreCase))
                {
                    ice = true;
                    continue;
                }

                string named = TrainVehicleKind.FromToken(token);
                if (named != null)
                {
                    kind = named;
                    kindToken = token;
                    continue;
                }

                if (int.TryParse(token, out int index) && index >= 1)
                {
                    wagon = index;
                    continue;
                }

                // Reported rather than ignored, or the header quietly means something else.
                errors?.Add(token, "holderspec");
                return false;
            }

            // Words that cannot both be meant. Said now, or the header simply never matches.
            if (engine && (kind != null || ice))
            {
                errors?.Add(kindToken ?? "ice", "holderspec");
                return false;
            }

            if (ice && kind != null && kind != TrainVehicleKind.Fridge)
            {
                errors?.Add(kindToken, "holderspec");
                return false;
            }

            // Only a refrigerated wagon has ice slots, so `ice` alone names the kind as well.
            if (ice) kind = TrainVehicleKind.Fridge;

            selector = new TrainSelector(direction, wagon, engine, distance, kind, ice, name);
            return true;
        }

        public bool TryFind(IWorldAccessor world, BlockPos devicePos, ICargoSelector selector, out ICargoHolder holder)
        {
            holder = null;

            // Deliberately NOT gated on the probe or on the save check. Those belong to the other
            // mod's own inventories, and each of the three readers below asks for itself: wagons
            // and the engine stand down when the surface moved, a cart carries a vanilla bag and
            // has nothing to stand down from. So a YTT update that moves a private field costs the
            // wagons and leaves the carts working.
            if (world?.Api is not Vintagestory.API.Server.ICoreServerAPI) return false;

            TrainSelector wanted = selector as TrainSelector ?? new TrainSelector(null, null, false);
            Vec3d centre = devicePos.ToVec3d().Add(0.5, 0.5, 0.5);

            IReadOnlyList<Entity> found = VehiclesNear(world, devicePos, centre);
            if (found.Count == 0) return false;

            long now = world.ElapsedMilliseconds;
            List<Entity> vehicles = new List<Entity>();

            foreach (Entity entity in found)
            {
                if (!Reaches(entity, centre, wanted)) continue;

                vehicles.Add(entity);
            }

            // By age, not by what this one device can see: one finder serves every dock, and
            // clearing the rest wiped the other dock's train on every tick.
            standing.Forget(now);

            if (vehicles.Count == 0) return false;

            vehicles.Sort((a, b) => Distance(a, centre).CompareTo(Distance(b, centre)));

            // The nearest vehicle names the train, and the train is taken whole, out-of-reach
            // vehicles included: a convoy is longer than the search, and a dock that only saw the
            // wagons in reach left the last one loaded. The next convoy is tried only when this
            // one has nothing the header asks for.
            HashSet<long> tried = new HashSet<long>();

            foreach (Entity nearest in vehicles)
            {
                if (!tried.Add(ConvoyOf(nearest))) continue;

                List<Entity> convoy = ConvoyMembers(world, nearest);
                convoy.Sort((a, b) => Distance(a, centre).CompareTo(Distance(b, centre)));

                // Somebody else's train is not this dock's business when the paper names one.
                if (wanted.Name != null && !TrainName.ConvoyHas(convoy, wanted.Name)) continue;

                List<ICargoHold> holds = Collect(convoy, wanted, now, out bool ready);
                if (holds.Count == 0) continue;

                TrainHolder train = new TrainHolder(holds, ready);
                train.Refresh();

                holder = train;
                return true;
            }

            return false;
        }

        /// <summary>The holds the header asks for, over one convoy; <paramref name="ready"/> says whether every vehicle in use stands.</summary>
        private List<ICargoHold> Collect(IReadOnlyList<Entity> convoy, TrainSelector wanted, long now, out bool ready)
        {
            // Whether this convoy drives itself: the conductor sits on one vehicle, the action code
            // is written on all of them, and it is only worth believing where there is a conductor.
            bool automated = false;
            foreach (Entity entity in convoy)
            {
                if (TrainSignals.HasConductorLocust(entity)) automated = true;
            }

            List<ICargoHold> holds = new List<ICargoHold>();
            ready = true;

            foreach (Entity entity in convoy)
            {
                if (!Matches(entity, wanted, convoy)) continue;

                int before = holds.Count;

                if (wanted.IceOnly)
                {
                    // Only when asked for by name, like the engine: ice on a plain `load train`
                    // is cargo, and goes where cargo goes.
                    InventoryBase inventory = refrigeration.InventoryOf(entity);

                    if (inventory != null)
                    {
                        holds.Add(new TrainHold(refrigeration.Persistence, entity, inventory, "ice"));
                    }
                }
                else if (wanted.EngineOnly)
                {
                    // Only when asked for by name, or a firebox swallows every delivery's
                    // first coal on a plain `load train`.
                    InventoryBase inventory = engine.InventoryOf(entity);

                    if (inventory != null)
                    {
                        holds.Add(new TrainHold(persistence, entity, inventory, "engine", engine.Save));
                    }
                }
                else
                {
                    int index = 0;

                    foreach (InventoryBase inventory in storage.InventoriesOf(entity))
                    {
                        holds.Add(new TrainHold(persistence, entity, inventory, "wagon" + index++));
                    }

                    // A cart carries its load in a chest hung on it, which is a vanilla held bag
                    // rather than anything of the other mod's - so it goes through neither the
                    // reflection nor the save check those wagons need.
                    holds.AddRange(HungContainers.HoldsOf(entity, "cart"));
                }

                if (holds.Count == before) continue;

                // Every vehicle in use has to be standing; half a train stopped is not stopped.
                if (!IsStanding(entity, now, automated)) ready = false;
            }

            return holds;
        }

        /// <summary>
        /// Every loaded vehicle of this one's convoy, itself included - from the whole world, not
        /// from what the device can see. A vehicle on its own is a convoy of one.
        /// </summary>
        private static List<Entity> ConvoyMembers(IWorldAccessor world, Entity vehicle)
        {
            List<Entity> members = new List<Entity> { vehicle };
            long head = TrainKeepTogether.HeadOf(vehicle);

            if (head == 0 || world is not Vintagestory.API.Server.IServerWorldAccessor server) return members;

            foreach (Entity other in server.LoadedEntities.Values)
            {
                if (other == vehicle || !IsVehicle(other)) continue;
                if (TrainKeepTogether.HeadOf(other) != head) continue;

                members.Add(other);
            }

            return members;
        }

        /// <summary>
        /// YTT's word first, position samples second - but its word only on a convoy that has a
        /// conductor, because the attribute outlives the conductor. See TrainSignals.
        /// </summary>
        private bool IsStanding(Entity entity, long now, bool automated)
        {
            int action = entity.WatchedAttributes?.GetInt(TrainSignals.ActionAttribute, 0) ?? 0;

            return TrainSignals.IsStanding(action, automated,
                () => standing.IsStanding(entity.EntityId, entity.Pos.X, entity.Pos.Y, entity.Pos.Z, now));
        }

        /// <summary>The convoy a vehicle belongs to: its head, or itself when it is on its own.</summary>
        private static long ConvoyOf(Entity entity)
        {
            long head = TrainKeepTogether.HeadOf(entity);

            return head != 0 ? head : entity.EntityId;
        }

        /// <summary>
        /// Every vehicle within reach of the device, from the last search or from a new one.
        ///
        /// What is remembered is ids, and only for half a second. They are exchanged for live
        /// entities on every call, so a position sample is always fresh and a vehicle that has
        /// gone comes back null instead of coming back writable.
        ///
        /// The search itself depends on nothing but the device's position - direction, wagon index
        /// and `engine` are applied to its result - so one sighting serves whatever the header says.
        /// </summary>
        private IReadOnlyList<Entity> VehiclesNear(IWorldAccessor world, BlockPos devicePos, Vec3d centre)
        {
            long now = world.ElapsedMilliseconds;
            long[] remembered = sightings.Recall(devicePos, now, id => world.GetEntityById(id) != null);

            if (remembered != null)
            {
                List<Entity> live = new List<Entity>(remembered.Length);

                foreach (long id in remembered) live.Add(world.GetEntityById(id));

                return live;
            }

            Entity[] found = world.GetEntitiesAround(centre, SearchRadius, SearchRadius, IsVehicle)
                ?? Array.Empty<Entity>();

            long[] ids = new long[found.Length];
            for (int i = 0; i < found.Length; i++) ids[i] = found[i].EntityId;

            sightings.Remember(devicePos, now, ids);

            return found;
        }

        /// <summary>
        /// By domain and behavior name, never by type - naming a type would mean referencing the
        /// other mod's assembly.
        ///
        /// A locomotive carries no SGStorage, only SteamPowered, so asking for cargo alone left it
        /// invisible and `load train engine` could never find one. Its holds still only appear when
        /// the header asks for them by name.
        /// </summary>
        public static bool IsVehicle(Entity entity)
        {
            if (entity?.Code?.Domain != Domain) return false;

            return entity.GetBehavior(YttSurface.StorageBehavior) != null
                || entity.GetBehavior(YttSurface.SteamBehavior) != null
                || HungContainers.IsCarrier(entity);
        }

        private static bool Matches(Entity entity, TrainSelector wanted, IReadOnlyList<Entity> convoy)
        {
            if (!TrainVehicleKind.Matches(wanted.Kind, entity.Code)) return false;
            if (wanted.WagonIndex == null) return true;

            // Without a kind the number is the place in the train.
            if (wanted.Kind == null) return PlaceOf(entity) == wanted.WagonIndex.Value;

            return TrainVehicleKind.RankAmong(PlaceOf(entity), SameKindIn(convoy, wanted.Kind))
                == wanted.WagonIndex.Value;
        }

        /// <summary>The place of every vehicle of this kind in the convoy.</summary>
        private static List<double> SameKindIn(IReadOnlyList<Entity> convoy, string kind)
        {
            List<double> places = new List<double>();

            foreach (Entity other in convoy)
            {
                if (TrainVehicleKind.Matches(kind, other.Code)) places.Add(PlaceOf(other));
            }

            return places;
        }

        /// <summary>
        /// Where this vehicle rides in its convoy, the head being 1 - which is not necessarily the
        /// locomotive, and follows how the train was coupled, not which way it parked. Read off
        /// plain attributes, because the other mod publishes nothing else.
        /// </summary>
        private static int PlaceOf(Entity entity)
        {
            const string key = "convoyIndex";

            int? index = entity.Attributes?.HasAttribute(key) == true ? entity.Attributes.GetInt(key, 0)
                : entity.WatchedAttributes?.HasAttribute(key) == true ? entity.WatchedAttributes.GetInt(key, 0)
                : null;

            return TrainVehicleKind.PlaceInConvoy(index, BehindHead(entity));
        }

        /// <summary>A mine cart keeps this in its plain attributes, a wagon in the watched ones.</summary>
        private static double BehindHead(Entity entity)
        {
            const string key = "convoyDistanceBehindHead";

            if (entity.Attributes?.HasAttribute(key) == true) return entity.Attributes.GetDouble(key, 0);

            return entity.WatchedAttributes?.GetDouble(key, 0) ?? 0;
        }

        /// <summary>
        /// Does the vehicle reach where the header says? Tested on its BODY, not its middle - a
        /// boxcar is seven blocks long. See <see cref="BodyReach"/>.
        /// </summary>
        private static bool Reaches(Entity entity, Vec3d centre, TrainSelector wanted)
        {
            if (wanted.Direction == null) return true;

            Cuboidf box = entity.SelectionBox ?? new Cuboidf(-0.5f, 0, -0.5f, 0.5f, 1, 0.5f);

            return BodyReach.Covers(
                entity.Pos.X + box.X1, entity.Pos.X + box.X2,
                entity.Pos.Z + box.Z1, entity.Pos.Z + box.Z2,
                centre, wanted.Direction, wanted.Distance);
        }

        private static double Distance(Entity entity, Vec3d centre)
        {
            return entity.Pos.XYZ.SquareDistanceTo(centre);
        }
    }
}
