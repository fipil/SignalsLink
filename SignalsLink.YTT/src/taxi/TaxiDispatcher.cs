using System;
using System.Collections.Generic;
using System.Reflection;
using SignalsLink.src.signals.vehicle;
using SignalsLink.YTT.src.stoker;
using SignalsLink.YTT.src.train;
using SignalsLink.YTT.src.trainname;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.Server;

namespace SignalsLink.YTT.src.taxi
{
    /// <summary>
    /// Runs the taxi rides, server side: answers a ticket, gives the conductor his orders, and
    /// once a second looks at every loaded locomotive with a ride on it to see what comes next.
    /// Off a train the ticket summons one: the nearest fit train, loaded or off-screen, is
    /// brought to the nearest station and waits there for the caller.
    ///
    /// The conductor does the driving. This only writes his timetable - one stop: there, and
    /// stay - watches his action code, and puts the timetable back when the ride is over.
    /// </summary>
    public sealed class TaxiDispatcher
    {
        /// <summary>After the ticket holder got off, before the train leaves. Real time.</summary>
        public const long AlightGraceMs = 15000;

        /// <summary>How long to wait for the reach index before offering every station.</summary>
        public const long ReachPatienceMs = 3000;

        /// <summary>Stuck for this long: tell the holder.</summary>
        public const long StuckReportMs = 60000;

        /// <summary>Between tries to bring an off-screen train in for its ride's next step.</summary>
        public const long VirtualRetryMs = 60000;

        /// <summary>How long a train brought in for a step of its ride gets to come in; longer than a summon's, a server just started is slow to load.</summary>
        public const long VirtualJobPatienceMs = 20000;

        /// <summary>How long a cold engine may warm up before it gets its orders anyway.</summary>
        public const long WarmUpMs = 180000;

        /// <summary>Columns held for a train about to travel are let go after this at the latest: the warm-up, and a margin for the order to take.</summary>
        public const long HoldCapMs = WarmUpMs + 60000;

        /// <summary>
        /// How long after the orders are written an arrival counts. The conductor's action code
        /// lags the timetable by a tick or two; read sooner, "waiting at station" may still be
        /// about the stop before. Where the train stops is the other mod's business: its stop
        /// may be a long platform away from the station block.
        /// </summary>
        public const long OrderSettleMs = 10000;

        public const int ActionGoing = 1;
        public const int ActionWaitingAtStation = 2;
        public const int ActionStuck = 3;
        public const int ActionNoTimetable = 5;

        private readonly ICoreServerAPI api;
        private readonly YttFire fire;
        private readonly YttStations stations;
        private readonly VirtualTrains virtuals;
        private readonly TrainHandBack handBack;
        private readonly IServerNetworkChannel channel;
        private readonly StandingWatch standing = new StandingWatch();
        private readonly List<PendingReach> pending = new List<PendingReach>();
        private readonly Dictionary<string, Summon> summons = new Dictionary<string, Summon>();
        private readonly Dictionary<long, VirtualHold> virtualHolds = new Dictionary<long, VirtualHold>();

        /// <summary>Convoy heads an admin asked to be rid of their ride; done once the train is loaded.</summary>
        private readonly HashSet<long> clearWanted = new HashSet<long>();
        private long listener;

        /// <summary>Stamped on a waiting train; a wait begun under another stamp did not survive a restart.</summary>
        private readonly string session = Guid.NewGuid().ToString("N");

        private static int WaitMinutes => SignalsLink.src.SignalsLinkConfigLoader.Current?.TaxiWaitMinutes ?? 5;

        private sealed class PendingReach
        {
            public string PlayerUid;
            public long LocomotiveId;
            public long Deadline;
        }

        private sealed class Seat
        {
            public Entity Vehicle;
            public long Head;
            public Entity Locomotive;
        }

        /// <summary>One player's call for a train, from the first candidate to the train at the pickup.</summary>
        private sealed class Summon
        {
            public string PlayerUid;
            public StationInfo Station;
            public bool WaitForMe;
            public readonly Queue<TrainCandidate> Queue = new Queue<TrainCandidate>();
            public int VirtualAttempts;

            /// <summary>The off-screen train being materialised right now, or null.</summary>
            public TrainCandidate Materialising;
            public long MaterialiseDeadline;

            /// <summary>Columns this summon keeps loaded, and since when.</summary>
            public readonly HashSet<(int x, int z)> Held = new HashSet<(int, int)>();
            public long HeldSince;

            /// <summary>Once a train took the order.</summary>
            public long LocomotiveId;
            public long Head;
            public double OrderedX, OrderedZ;
        }

        /// <summary>An off-screen train whose ride needs its entity: columns held until it is in and the step is done. By convoy head.</summary>
        private sealed class VirtualHold
        {
            public long Head;
            public long LocomotiveId;
            public TaxiPhase Phase;
            public readonly HashSet<(int x, int z)> Held = new HashSet<(int, int)>();
            public long Since;
            public int Attempts;
            public long NextTry;
        }

        public TaxiDispatcher(ICoreServerAPI api, YttFire fire, YttStations stations, VirtualTrains virtuals, TrainHandBack handBack, IServerNetworkChannel channel)
        {
            this.api = api;
            this.fire = fire;
            this.stations = stations;
            this.virtuals = virtuals;
            this.handBack = handBack;
            this.channel = channel;
        }

        public void Start()
        {
            if (listener == 0) listener = api.Event.RegisterGameTickListener(Tick, 1000);
        }

        public void Stop()
        {
            if (listener != 0) api.Event.UnregisterGameTickListener(listener);
            listener = 0;

            foreach (Summon summon in summons.Values) ReleaseHeld(summon);
            summons.Clear();
            foreach (VirtualHold hold in virtualHolds.Values) ReleaseColumns(hold.Held);
            virtualHolds.Clear();
        }

        // ------------------------------------------------------------------ the ticket is used

        public void Open(IServerPlayer player, TaxiOpenRequest _)
        {
            if (player == null) return;

            if (!stations.Available)
            {
                Send(player, new TaxiStationsPacket { Error = "unavailable" });
                return;
            }

            if (!TrySeat(player, out Seat seat, out string error))
            {
                // Off a train the ticket calls one; "no engine" and "no conductor" are a train's faults.
                if (error == "notintrain") OfferSummon(player);
                else Send(player, new TaxiStationsPacket { Error = error });
                return;
            }

            Send(player, Describe(seat, allowPending: true, player));
        }

        private TaxiStationsPacket Describe(Seat seat, bool allowPending, IServerPlayer player)
        {
            Entity locomotive = seat.Locomotive;
            List<StationInfo> offered = StationsFor(locomotive, allowPending, player, out int reach);

            TaxiStationsPacket packet = new TaxiStationsPacket
            {
                LocomotiveId = locomotive.EntityId,
                Names = new string[offered.Count],
                Hashes = new long[offered.Count],
                Dimensions = new int[offered.Count],
                Reach = reach,
            };

            List<(int x, int z)> places = new List<(int, int)>(offered.Count + 1);

            for (int i = 0; i < offered.Count; i++)
            {
                packet.Names[i] = offered[i].Name;
                packet.Hashes[i] = unchecked((long)offered[i].NameHash);
                packet.Dimensions[i] = offered[i].Dimension;
                places.Add((offered[i].X, offered[i].Z));
            }

            // The regions, when some mod on this server knows any: the stations', then the player's.
            if (player?.Entity != null)
            {
                places.Add(((int)Math.Floor(player.Entity.Pos.X), (int)Math.Floor(player.Entity.Pos.Z)));
                string[] regions = RegionLookup.NamesAt(api, places);
                packet.Regions = new string[offered.Count];
                Array.Copy(regions, packet.Regions, offered.Count);
                packet.PlayerRegion = regions[offered.Count];
            }

            TaxiJob job = TaxiJob.Load(locomotive);
            if (job != null && !job.Releasable)
            {
                packet.HasRide = true;
                packet.ActiveHash = unchecked((long)job.DestinationHash);
                packet.ActiveWait = job.Wait;
                packet.ActiveName = job.DestinationName;
            }

            packet.CanRelease = job != null && job.Releasable && job.HolderUid == player?.PlayerUID;
            return packet;
        }

        /// <summary>
        /// The stations this train can go to, by name. Reachability when the other mod has its
        /// index ready; while it is still building it, every station of the gauge and a promise
        /// to send the real list once it is known.
        /// </summary>
        private List<StationInfo> StationsFor(Entity locomotive, bool allowPending, IServerPlayer player, out int reach)
        {
            int dimension = locomotive.Pos.Dimension;
            List<StationInfo> all = new List<StationInfo>();

            foreach (StationInfo station in stations.All(GaugeOf(locomotive)))
            {
                if (station.Dimension == dimension) all.Add(station);
            }

            ReachStatus status = stations.Reachable(locomotive, out HashSet<(ulong, int)> reachable);
            List<StationInfo> offered = all;

            if (status == ReachStatus.Ready)
            {
                offered = all.FindAll(s => reachable.Contains((s.NameHash, s.Dimension)));
                reach = 0;
            }
            else if (status == ReachStatus.Pending && allowPending && player != null)
            {
                pending.Add(new PendingReach { PlayerUid = player.PlayerUID, LocomotiveId = locomotive.EntityId, Deadline = api.World.ElapsedMilliseconds + ReachPatienceMs });
                reach = 1;
            }
            else
            {
                reach = 2;
            }

            offered.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return offered;
        }

        public void Order(IServerPlayer player, TaxiOrderPacket order)
        {
            if (player == null || order == null) return;
            if (!TrySeat(player, out Seat seat, out string error)) { Message(player, "error-" + error); return; }
            if (seat.Locomotive.EntityId != order.LocomotiveId) { Message(player, "error-notintrain"); return; }

            Entity locomotive = seat.Locomotive;
            StationInfo destination = Find(locomotive, unchecked((ulong)order.Hash), order.Dimension);
            if (destination == null) { Message(player, "error-nostation"); return; }

            TaxiJob job = TaxiJob.Load(locomotive) ?? NewJob(locomotive, seat.Head);

            // A cold boiler is lit at the passenger's expense, and only if it can be.
            if (fire.IsBurning(locomotive) != true)
            {
                if (!fire.Available) { Message(player, "error-unavailable"); return; }

                string lit = FireKeeping.TryIgnite(fire, locomotive, () => LighterOf(player), api.World, locomotive.Pos.XYZ);
                if (lit != "lit") { Message(player, "ignite-" + lit); return; }
            }

            job.DestinationName = destination.Name;
            job.DestinationHash = destination.NameHash;
            job.DestinationDimension = destination.Dimension;
            job.DestinationX = destination.X;
            job.DestinationZ = destination.Z;
            job.Wait = order.Wait;
            job.HolderUid = player.PlayerUID;
            job.Phase = TaxiPhase.Going;
            job.Stopping = false;
            job.HolderLeftAtMs = -1;
            job.StuckSinceMs = 0;
            job.StuckReported = false;
            job.WaitingSinceMs = 0;

            Timetable.WriteSingle(locomotive, destination);
            job.OrderedAtMs = api.World.ElapsedMilliseconds;
            job.Save(locomotive);

            Message(player, "going", destination.Name);
        }

        /// <summary>What a train was doing before a ride: set aside, to be put back after it.</summary>
        private TaxiJob NewJob(Entity locomotive, long head)
        {
            TaxiJob job = new TaxiJob
            {
                ConvoyHead = head,
                SavedTimetable = Timetable.Snapshot(locomotive),
                SavedBurning = fire.IsBurning(locomotive) == true,
                OriginX = locomotive.Pos.X,
                OriginY = locomotive.Pos.Y,
                OriginZ = locomotive.Pos.Z,
            };

            StationInfo back = Nearest(locomotive);
            if (back != null)
            {
                job.ReturnName = back.Name;
                job.ReturnHash = back.NameHash;
                job.ReturnDimension = back.Dimension;
                job.ReturnX = back.X;
                job.ReturnY = back.Y;
                job.ReturnZ = back.Z;
                job.ReturnGauge = back.Gauge;
            }

            return job;
        }

        public void StopHere(IServerPlayer player, TaxiStopPacket stop)
        {
            if (player == null || stop == null) return;
            if (!TrySeat(player, out Seat seat, out string error)) { Message(player, "error-" + error); return; }

            Entity locomotive = seat.Locomotive;
            TaxiJob job = TaxiJob.Load(locomotive);
            if (job == null || locomotive.EntityId != stop.LocomotiveId) { Message(player, "error-noride"); return; }

            job.Wait = stop.Wait;
            job.Stopping = true;
            job.HolderUid = player.PlayerUID;
            job.Phase = TaxiPhase.Going;
            job.HolderLeftAtMs = -1;

            // A conductor without a timetable brakes and holds. That is the whole trick.
            Timetable.Clear(locomotive);
            job.Save(locomotive);

            Message(player, "stopping");
        }

        // ------------------------------------------------------------------ summoning

        /// <summary>Off a train: the nearest station within reach, offered as the place to call a train to.</summary>
        private void OfferSummon(IServerPlayer player)
        {
            TaxiSummonOfferPacket offer = new TaxiSummonOfferPacket { HasSummon = summons.ContainsKey(player.PlayerUID) };
            StationInfo station = NearestStation(player.Entity.Pos.X, player.Entity.Pos.Z, player.Entity.Pos.Dimension, SummonRules.StationReach, null);

            Entity held = HeldBy(player.PlayerUID);
            if (held != null)
            {
                offer.HeldLocomotiveId = held.EntityId;
                offer.HeldName = TaxiJob.Load(held)?.DestinationName ?? "";
            }

            // No station near: nothing to call a train to, but a held train can still be let go.
            if (station == null && held == null) offer.Error = "nostationnear";
            else if (station != null)
            {
                offer.StationName = station.Name;
                offer.Hash = unchecked((long)station.NameHash);
                offer.Dimension = station.Dimension;
                offer.Gauge = station.Gauge;
            }

            channel?.SendPacket(offer, player);
        }

        /// <summary>The holder lets the train go, from aboard or from anywhere.</summary>
        public void ReleaseTrain(IServerPlayer player, TaxiReleasePacket packet)
        {
            if (player == null || packet == null) return;

            Entity locomotive = api.World.GetEntityById(packet.LocomotiveId);
            TaxiJob job = locomotive == null ? null : TaxiJob.Load(locomotive);
            if (job == null || !job.Releasable || job.HolderUid != player.PlayerUID) { Message(player, "error-noride"); return; }

            Release(locomotive, job, "released");
        }

        /// <summary>The loaded locomotive waiting for this player, or null.</summary>
        private Entity HeldBy(string playerUid)
        {
            foreach (Entity entity in api.World.LoadedEntities.Values)
            {
                if (entity?.Code?.Domain != TrainCargoHolderFinder.Domain || !LocomotiveFinder.HasEngine(entity)) continue;

                TaxiJob job = TaxiJob.Load(entity);
                if (job != null && job.Releasable && job.HolderUid == playerUid) return entity;
            }

            return null;
        }

        public void SummonTrain(IServerPlayer player, TaxiSummonPacket packet)
        {
            if (player == null || packet == null) return;

            if (summons.TryGetValue(player.PlayerUID, out Summon running))
            {
                CancelSummon(running);
                Message(player, "summon-cancelled");
            }

            if (packet.Cancel) return;

            StationInfo station = null;
            foreach (StationInfo candidate in stations.All((byte)packet.Gauge))
            {
                if (candidate.NameHash == unchecked((ulong)packet.Hash) && candidate.Dimension == packet.Dimension) { station = candidate; break; }
            }

            if (station == null) { Message(player, "error-nostation"); return; }

            List<TrainCandidate> candidates = LoadedCandidates(station.Dimension);
            candidates.AddRange(virtuals.Candidates(station.Dimension));

            int limit = SignalsLink.src.SignalsLinkConfigLoader.Current?.TaxiSummonMaxBlocks ?? 2000;
            List<TrainCandidate> picked = SummonRules.Pick(candidates, player.PlayerUID, station.X + 0.5, station.Z + 0.5, station.Dimension, station.Gauge, limit);
            LogCandidates(station, candidates, picked);

            if (picked.Count == 0) { Message(player, "summon-none"); return; }

            Summon summon = new Summon { PlayerUid = player.PlayerUID, Station = station, WaitForMe = packet.WaitForMe };
            foreach (TrainCandidate train in picked) summon.Queue.Enqueue(train);
            summons[player.PlayerUID] = summon;

            TryNext(summon);
        }

        /// <summary>One debug line per train seen, so a "no suitable train" can be explained from the log.</summary>
        private void LogCandidates(StationInfo station, List<TrainCandidate> candidates, List<TrainCandidate> picked)
        {
            api.Logger.Debug("[SignalsLink.YTT] taxi summon to {0} at {1},{2} (dim {3}, gauge {4}): {5} trains seen, {6} fit",
                station.Name, station.X, station.Z, station.Dimension, station.Gauge, candidates.Count, picked.Count);

            foreach (TrainCandidate train in candidates)
            {
                api.Logger.Debug("[SignalsLink.YTT]   head {0} {1} at {2:F0},{3:F0} dim {4} gauge {5} dist {6:F0}: car {7} conductor {8} engine {9} players {10} ride {11} stocked {12} -> {13}",
                    train.Head, train.Virtual ? "virtual" : "loaded", train.X, train.Z, train.Dimension, train.Gauge,
                    SummonRules.Distance(train.X, train.Z, station.X + 0.5, station.Z + 0.5),
                    train.HasPassengerCar, train.HasConductor, train.HasEngine, train.HasPlayers, train.OnTaxiRide, train.HasFuelAndWater,
                    picked.Contains(train) ? "fit" : "out");
            }
        }

        /// <summary>Every loaded convoy as a candidate, in the given dimension.</summary>
        private List<TrainCandidate> LoadedCandidates(int dimension)
        {
            Dictionary<long, List<Entity>> convoys = new Dictionary<long, List<Entity>>();

            foreach (Entity entity in api.World.LoadedEntities.Values)
            {
                if (entity?.Code?.Domain != TrainCargoHolderFinder.Domain || entity.Pos.Dimension != dimension) continue;

                long head = LocomotiveFinder.ConvoyOf(entity);
                if (!convoys.TryGetValue(head, out List<Entity> members)) convoys[head] = members = new List<Entity>();
                members.Add(entity);
            }

            HashSet<long> withPlayers = new HashSet<long>();
            foreach (IPlayer player in api.World.AllOnlinePlayers)
            {
                IMountableSeat mount = player?.Entity?.MountedOn;
                Entity vehicle = mount?.Entity ?? mount?.MountSupplier?.OnEntity;
                if (vehicle?.Code?.Domain == TrainCargoHolderFinder.Domain) withPlayers.Add(LocomotiveFinder.ConvoyOf(vehicle));
            }

            List<TrainCandidate> candidates = new List<TrainCandidate>();

            foreach (KeyValuePair<long, List<Entity>> convoy in convoys)
            {
                Entity engine = null;
                bool passenger = false, conductor = false;

                foreach (Entity member in convoy.Value)
                {
                    if (LocomotiveFinder.HasEngine(member)) engine ??= member;
                    if (SummonRules.IsPassengerCar(member.Code.Path)) passenger = true;
                    if (TrainSignals.HasConductorLocust(member)) conductor = true;
                }

                if (engine == null) continue;

                bool stocked = !fire.Available
                    || (fire.FuelSlotOf(engine)?.Empty == false && fire.WaterSlotOf(engine)?.Empty == false);

                candidates.Add(new TrainCandidate
                {
                    Head = convoy.Key,
                    Virtual = false,
                    Owner = TrainName.OwnerOf(engine) ?? "",
                    X = engine.Pos.X,
                    Z = engine.Pos.Z,
                    Dimension = dimension,
                    Gauge = GaugeOf(engine),
                    HasPassengerCar = passenger,
                    HasConductor = conductor,
                    HasEngine = true,
                    HasPlayers = withPlayers.Contains(convoy.Key),
                    HasFuelAndWater = stocked,
                    OnTaxiRide = TaxiJob.Exists(engine) && TaxiJob.LoadFree(engine) == null,
                });
            }

            return candidates;
        }

        /// <summary>The next candidate: a loaded one is ordered at once, an off-screen one is first materialised.</summary>
        private void TryNext(Summon summon)
        {
            long now = api.World.ElapsedMilliseconds;

            while (summon.Queue.Count > 0)
            {
                TrainCandidate train = summon.Queue.Dequeue();

                if (!train.Virtual)
                {
                    Entity locomotive = LocomotiveFinder.LocomotiveOfConvoy(api.World, train.Head);
                    bool free = Free(locomotive);
                    if (free && StartRide(summon, locomotive, train)) return;

                    api.Logger.Debug("[SignalsLink.YTT]   head {0}: engine loaded {1}, free {2}; the ride did not start", train.Head, locomotive != null, free);
                    continue;
                }

                if (summon.VirtualAttempts >= SummonRules.MaxAttempts) continue;

                // Hold its columns; the other mod materialises the train on its own once they are loaded.
                summon.VirtualAttempts++;
                summon.Materialising = train;
                summon.MaterialiseDeadline = now + SummonRules.MaterialisePatienceMs;
                Hold(summon, train.Columns, now);

                if (summon.VirtualAttempts == 1) Message(summon.PlayerUid, "summon-searching");
                return;
            }

            ReleaseHeld(summon);
            summons.Remove(summon.PlayerUid);
            Message(summon.PlayerUid, "summon-none");
        }

        /// <summary>No ride, or one on its way back: the train may take a call.</summary>
        private static bool Free(Entity locomotive)
        {
            return locomotive != null && (!TaxiJob.Exists(locomotive) || TaxiJob.LoadFree(locomotive) != null);
        }

        /// <summary>The train is loaded: give the conductor the pickup station and tell the caller.</summary>
        private bool StartRide(Summon summon, Entity locomotive, TrainCandidate train)
        {
            IServerPlayer player = api.World.PlayerByUid(summon.PlayerUid) as IServerPlayer;
            if (player == null) return false;

            // A train on its way back keeps what it had set aside; its boiler is burning already.
            TaxiJob job = TaxiJob.LoadFree(locomotive);
            if (job != null) job.Reuse();
            else job = NewJob(locomotive, LocomotiveFinder.ConvoyOf(locomotive));

            if (fire.IsBurning(locomotive) != true)
            {
                if (!fire.Available) { Message(player, "error-unavailable"); return false; }

                string lit = FireKeeping.TryIgnite(fire, locomotive, () => LighterOf(player), api.World, locomotive.Pos.XYZ);
                if (lit != "lit") { Message(player, "ignite-" + lit); return false; }
            }

            job.DestinationName = summon.Station.Name;
            job.DestinationHash = summon.Station.NameHash;
            job.DestinationDimension = summon.Station.Dimension;
            job.DestinationX = summon.Station.X;
            job.DestinationZ = summon.Station.Z;
            job.HolderUid = summon.PlayerUid;
            job.WaitForMe = summon.WaitForMe;
            job.Phase = TaxiPhase.Summoned;

            // The orders wait for a warm engine (GiveOrder); until then the conductor holds.
            Timetable.Clear(locomotive);
            job.OrderPending = true;
            job.WarmingSinceMs = api.World.ElapsedMilliseconds;
            job.Save(locomotive);

            summon.Materialising = null;
            summon.LocomotiveId = locomotive.EntityId;
            summon.Head = LocomotiveFinder.ConvoyOf(locomotive);
            summon.OrderedX = locomotive.Pos.X;
            summon.OrderedZ = locomotive.Pos.Z;

            if (!handBack.IsWarm(summon.Head, job.WarmingSinceMs)) Message(player, "warming");
            return true;
        }

        private void CancelSummon(Summon summon)
        {
            ReleaseHeld(summon);
            summons.Remove(summon.PlayerUid);

            Entity locomotive = summon.LocomotiveId != 0 ? api.World.GetEntityById(summon.LocomotiveId) : null;
            TaxiJob job = locomotive == null ? null : TaxiJob.Load(locomotive);
            if (job == null || job.HolderUid != summon.PlayerUid) return;
            if (job.Phase != TaxiPhase.Summoned && job.Phase != TaxiPhase.AtPickup && job.Phase != TaxiPhase.AwaitingDestination) return;

            Timetable.Restore(locomotive, job.SavedTimetable);
            TaxiJob.Remove(locomotive);
            RestoreBoiler(locomotive, job);
        }

        private void Hold(Summon summon, IReadOnlyList<(int x, int z)> columns, long now)
        {
            HoldColumns(summon.Held, columns);
            summon.HeldSince = now;
        }

        private void ReleaseHeld(Summon summon) => ReleaseColumns(summon.Held);

        /// <summary>
        /// The server's set of force-loaded columns: one entry per column, no count of holders. A
        /// column somebody else (a chunk anchor) already keeps is therefore never ours to let go:
        /// it is asked for but not pinned, and not released. Internal to the server, hence read by
        /// name; without it every column is treated as ours, as before.
        /// </summary>
        private static readonly FieldInfo ForceLoadedField =
            typeof(ServerMain).GetField("forceLoadedChunkColumns", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private bool PinnedByOthers(int x, int z)
        {
            return api.World is ServerMain server
                && ForceLoadedField?.GetValue(server) is HashSet<long> pinned
                && pinned.Contains(api.WorldManager.MapChunkIndex2D(x, z));
        }

        private void HoldColumns(HashSet<(int x, int z)> held, IReadOnlyList<(int x, int z)> columns)
        {
            foreach ((int x, int z) in columns)
            {
                if (held.Contains((x, z))) continue;

                if (PinnedByOthers(x, z))
                {
                    api.WorldManager.LoadChunkColumn(x, z, false);
                    continue;
                }

                held.Add((x, z));
                api.WorldManager.LoadChunkColumn(x, z, true);
            }
        }

        /// <summary>
        /// Unpin only, as the anchor does: UnloadChunkColumn would discard dirty chunks. The
        /// ordinary unload system saves them and respects players and chunk lifetime.
        /// </summary>
        private void ReleaseColumns(HashSet<(int x, int z)> held)
        {
            if (held.Count == 0) return;

            if (api.World is ServerMain server)
            {
                foreach ((int x, int z) in held) server.RemoveChunkColumnFromForceLoadedList(api.WorldManager.MapChunkIndex2D(x, z));
            }

            held.Clear();
        }

        private void TickSummons(long now)
        {
            List<Summon> all = new List<Summon>(summons.Values);

            foreach (Summon summon in all)
            {
                if (summon.Materialising != null)
                {
                    Entity locomotive = LocomotiveFinder.LocomotiveOfConvoy(api.World, summon.Materialising.Head);

                    if (Free(locomotive))
                    {
                        TrainCandidate train = summon.Materialising;
                        if (!StartRide(summon, locomotive, train)) { ReleaseHeld(summon); summon.Materialising = null; TryNext(summon); }
                    }
                    else if (now >= summon.MaterialiseDeadline)
                    {
                        ReleaseHeld(summon);
                        summon.Materialising = null;
                        TryNext(summon);
                    }

                    continue;
                }

                if (summon.LocomotiveId == 0) continue;

                // Brought in to take the order: kept loaded while its boiler warms, then handed back to
                // the simulation whole and the columns let go. Gone on its own (it drove out, and the
                // other mod took it whole at the edge): let go too. Never for merely moving: columns
                // unloading under a train break it.
                if (summon.Held.Count > 0)
                {
                    Entity locomotive = api.World.GetEntityById(summon.LocomotiveId);
                    bool pending = locomotive != null && TaxiJob.Load(locomotive)?.OrderPending == true;
                    bool overdue = now - summon.HeldSince > HoldCapMs;

                    if (locomotive == null) ReleaseHeld(summon);
                    else if (overdue || (!pending && handBack.IsWarm(summon.Head, now) && handBack.TryHandBack(summon.Head)))
                    {
                        if (overdue) handBack.TryHandBack(summon.Head);
                        ReleaseHeld(summon);
                    }
                }
            }
        }

        /// <summary>A summon is over once its ride is: forget it, and let its columns go.</summary>
        private void ForgetSummonOf(string playerUid)
        {
            if (string.IsNullOrEmpty(playerUid) || !summons.TryGetValue(playerUid, out Summon summon)) return;

            ReleaseHeld(summon);
            summons.Remove(playerUid);
        }

        // ------------------------------------------------------------------ for the admin (/slytt taxi)

        /// <summary>Every ride there is, loaded and off-screen, one line each.</summary>
        public List<string> DescribeJobs()
        {
            List<string> lines = new List<string>();

            foreach (Entity entity in api.World.LoadedEntities.Values)
            {
                if (entity?.Code?.Domain != TrainCargoHolderFinder.Domain || !LocomotiveFinder.HasEngine(entity)) continue;

                TaxiJob job = TaxiJob.Load(entity);
                if (job == null) continue;

                int action = entity.WatchedAttributes?.GetInt(TrainSignals.ActionAttribute, 0) ?? 0;
                lines.Add(string.Format("loaded  head {0} loco {1} at {2:F0},{3:F0}: {4}, action {5}, {6}",
                    LocomotiveFinder.ConvoyOf(entity), entity.EntityId, entity.Pos.X, entity.Pos.Z, Describe(job), action, OrdersOf(job)));
            }

            foreach (VirtualTrains.VirtualJob train in virtuals.Jobs())
            {
                lines.Add(string.Format("virtual head {0} loco {1}: {2}, status {3}{4}, {5}",
                    train.Head, train.LocomotiveId, Describe(train.Job), train.Status, train.Orphaned ? " ORPHANED" : "", OrdersOf(train.Job)));
            }

            foreach (long head in clearWanted) lines.Add("to clear once loaded: head " + head);

            if (lines.Count == 0) lines.Add("no train taxi rides");
            return lines;
        }

        /// <summary>
        /// Rid a train of its ride: its timetable as it was, the ticket's hold on it gone. Loaded,
        /// at once; off-screen, as soon as its columns are held and it comes in. Either a convoy
        /// head or a locomotive id.
        /// </summary>
        public string ClearJob(long id)
        {
            Entity locomotive = api.World.GetEntityById(id);
            if (locomotive == null || !TaxiJob.Exists(locomotive)) locomotive = LocomotiveFinder.LocomotiveOfConvoy(api.World, id);

            TaxiJob job = locomotive == null ? null : TaxiJob.Load(locomotive);

            if (job != null)
            {
                ClearJob(locomotive, job);
                return "train " + id + ": ride cleared, timetable restored";
            }

            foreach (VirtualTrains.VirtualJob train in virtuals.Jobs())
            {
                if (train.Head != id && train.LocomotiveId != id) continue;

                clearWanted.Add(train.Head);
                return "train " + id + " is off-screen (" + train.Status + "); its ride is cleared as soon as it comes in";
            }

            return "train " + id + " has no train taxi ride";
        }

        private void ClearJob(Entity locomotive, TaxiJob job)
        {
            long head = LocomotiveFinder.ConvoyOf(locomotive);

            Timetable.Restore(locomotive, job.SavedTimetable);
            TaxiJob.Remove(locomotive);
            ForgetSummonOf(job.HolderUid);

            if (virtualHolds.TryGetValue(head, out VirtualHold hold)) { ReleaseColumns(hold.Held); virtualHolds.Remove(head); }
            if (virtualHolds.TryGetValue(job.ConvoyHead, out hold)) { ReleaseColumns(hold.Held); virtualHolds.Remove(job.ConvoyHead); }

            api.Logger.Notification("[SignalsLink.YTT] train taxi ride of train {0} cleared by an admin ({1})", head, Describe(job));
        }

        private string Describe(TaxiJob job)
        {
            string holder = api.World.PlayerByUid(job.HolderUid)?.PlayerName ?? job.HolderUid;
            string to = job.Phase == TaxiPhase.Returning ? job.ReturnName : job.DestinationName;

            return job.Phase + (job.OrderPending ? " (orders pending)" : "") + " for " + holder + (string.IsNullOrEmpty(to) ? "" : " to " + to);
        }

        private static string OrdersOf(TaxiJob job)
        {
            return job.OrderedAtMs > 0 ? "ordered at " + job.OrderedAtMs / 1000 + " s" : "ordered before 1.1.5";
        }

        // ------------------------------------------------------------------ every second

        private void Tick(float dt)
        {
            long now = api.World.ElapsedMilliseconds;

            try
            {
                standing.Forget(now);

                foreach (Entity entity in api.World.LoadedEntities.Values)
                {
                    if (entity?.Code?.Domain != TrainCargoHolderFinder.Domain || !LocomotiveFinder.HasEngine(entity)) continue;
                    if (!TaxiJob.Exists(entity)) continue;

                    Advance(entity, now);
                }

                TickSummons(now);
                TickVirtualJobs(now);
                AnswerPending(now);
            }
            catch (Exception e)
            {
                // Whatever broke, the server tick goes on; the next second tries again.
                api.Logger.Error("[SignalsLink.YTT] the train taxi tick failed: " + e);
            }
        }

        /// <summary>
        /// A ride moves on only while its locomotive is loaded, and a train with nobody aboard is
        /// soon off-screen: back at its station, waiting for its passenger to be gone, or waiting
        /// out its time, with nobody there to see. For those the train's columns are held, as for
        /// a summon, until the other mod brings it in and Advance takes the step; then let go.
        /// </summary>
        private void TickVirtualJobs(long now)
        {
            HashSet<long> wanting = new HashSet<long>();

            foreach (VirtualTrains.VirtualJob train in virtuals.Jobs())
            {
                if (!NeedsEntity(train, now)) continue;

                wanting.Add(train.Head);

                if (!virtualHolds.TryGetValue(train.Head, out VirtualHold hold)) virtualHolds[train.Head] = hold = new VirtualHold { Head = train.Head };
                if (hold.Held.Count > 0 || now < hold.NextTry) continue;

                hold.LocomotiveId = train.LocomotiveId;
                hold.Phase = train.Job.Phase;
                hold.Since = now;
                hold.Attempts++;
                HoldColumns(hold.Held, train.Columns);

                api.Logger.Debug("[SignalsLink.YTT] taxi train {0} is off-screen in phase {1} ({2}); holding {3} column(s) so it comes in (try {4})",
                    train.Head, train.Job.Phase, train.Status, hold.Held.Count, hold.Attempts);
            }

            foreach (VirtualHold hold in new List<VirtualHold>(virtualHolds.Values))
            {
                Entity locomotive = api.World.GetEntityById(hold.LocomotiveId);

                if (locomotive != null)
                {
                    // In. Columns stay until Advance has moved the ride on and the new phase is not one
                    // that wants the entity right away too (at the pickup, letting somebody off); then
                    // the train goes back to the simulation whole and the columns can go. After a
                    // minute they go regardless, with one more try at handing the train back first.
                    TaxiJob job = TaxiJob.Load(locomotive);
                    bool moved = job == null || job.Phase != hold.Phase;
                    bool settling = job != null && (job.Phase == TaxiPhase.AtPickup || job.Phase == TaxiPhase.Alighting || job.Phase == TaxiPhase.AwaitingDestination);
                    bool travelling = job != null && (job.Phase == TaxiPhase.Returning || job.Phase == TaxiPhase.Summoned || job.Phase == TaxiPhase.Going);
                    bool pending = job != null && job.OrderPending;
                    bool overdue = now - hold.Since > (travelling ? HoldCapMs : SummonRules.HoldColumnsMs);

                    if (overdue) handBack.TryHandBack(hold.Head);

                    if (overdue || (moved && !settling && !pending && (!travelling || handBack.IsWarm(hold.Head, now)) && handBack.TryHandBack(hold.Head)))
                    {
                        ReleaseColumns(hold.Held);
                        virtualHolds.Remove(hold.Head);
                    }

                    continue;
                }

                if (hold.Held.Count > 0)
                {
                    if (now - hold.Since < VirtualJobPatienceMs) continue;

                    // Not in: let go and try again in a minute; the simulation may be holding it at a signal.
                    ReleaseColumns(hold.Held);
                    hold.NextTry = now + VirtualRetryMs;

                    if (hold.Attempts == SummonRules.MaxAttempts)
                    {
                        api.Logger.Warning("[SignalsLink.YTT] taxi train {0} (phase {1}) did not come in after {2} tries; trying again every minute.",
                            hold.Head, hold.Phase, hold.Attempts);
                    }

                    continue;
                }

                if (!wanting.Contains(hold.Head)) virtualHolds.Remove(hold.Head);
            }
        }

        /// <summary>Does this off-screen ride have a step that only the loaded locomotive can take?</summary>
        private bool NeedsEntity(VirtualTrains.VirtualJob train, long now)
        {
            if (train.Orphaned) return false;
            if (clearWanted.Contains(train.Head)) return true;

            TaxiJob job = train.Job;
            if (job.OrderPending) return true;

            switch (job.Phase)
            {
                case TaxiPhase.Returning:
                    // Back at its station; or stuck, which the loaded conductor gets over and the holder should hear of.
                    return train.Status == "WaitingAtStation" || train.Status == "Stuck";

                case TaxiPhase.Summoned:
                    // At the pickup with nobody there to load it.
                    return train.Status == "WaitingAtStation" || train.Status == "Stuck";

                case TaxiPhase.Going:
                    // The passenger got off on the way; the train finished the ride alone, or halted ("stop here").
                    return train.Status == "WaitingAtStation" || train.Status == "NoTimetable" || train.Status == "Stuck";

                case TaxiPhase.Alighting:
                case TaxiPhase.AwaitingDestination:
                    // Off-screen means nobody aboard; the grace runs once it is in.
                    return true;

                case TaxiPhase.AtPickup:
                    if (job.WaitForMe) return HolderGone(job) || TaxiJob.WaitedOut(job.PickupAtMs, now, WaitMinutes);
                    return job.PickupAtMs > now || now - job.PickupAtMs >= SummonRules.PickupGraceMs;

                case TaxiPhase.Waiting:
                    return HolderGone(job) || job.WaitingSession != session || TaxiJob.WaitedOut(job.WaitingSinceMs, now, WaitMinutes);

                default:
                    return false;
            }
        }

        private void Advance(Entity locomotive, long now)
        {
            TaxiJob job = TaxiJob.Load(locomotive);
            if (job == null) return;

            if (clearWanted.Count > 0 && (clearWanted.Remove(job.ConvoyHead) | clearWanted.Remove(LocomotiveFinder.ConvoyOf(locomotive))))
            {
                ClearJob(locomotive, job);
                return;
            }

            if (!ConvoyHasConductor(job.ConvoyHead))
            {
                Timetable.Restore(locomotive, job.SavedTimetable);
                TaxiJob.Remove(locomotive);
                ForgetSummonOf(job.HolderUid);
                Message(job.HolderUid, "aborted-nolocust");
                return;
            }

            if (job.OrderPending) { GiveOrder(locomotive, job, now); return; }

            bool still = standing.IsStanding(locomotive.EntityId, locomotive.Pos.X, locomotive.Pos.Y, locomotive.Pos.Z, now);
            int action = locomotive.WatchedAttributes?.GetInt(TrainSignals.ActionAttribute, 0) ?? 0;
            bool settled = Settled(job, now);
            bool atDestination = action == ActionWaitingAtStation && still && settled && Timetable.CurrentDestinationHash(locomotive) == job.DestinationHash;

            switch (job.Phase)
            {
                case TaxiPhase.Going:
                    WatchStuck(job, action, now);

                    bool arrived = job.Stopping ? action == ActionNoTimetable && still : atDestination;

                    if (!arrived) { job.Save(locomotive); return; }

                    if (job.Wait) { EnterWaiting(locomotive, job, now); return; }

                    job.Phase = TaxiPhase.Alighting;
                    job.HolderLeftAtMs = -1;
                    job.Save(locomotive);
                    Message(job.HolderUid, "arrived");
                    return;

                case TaxiPhase.Alighting:
                    if (HolderAboard(job)) job.HolderLeftAtMs = -1;
                    else if (job.HolderLeftAtMs < 0 || job.HolderLeftAtMs > now) job.HolderLeftAtMs = now;

                    if (job.HolderLeftAtMs >= 0 && now - job.HolderLeftAtMs >= AlightGraceMs) { Depart(locomotive, job); return; }

                    job.Save(locomotive);
                    return;

                case TaxiPhase.Returning:
                    WatchStuck(job, action, now);

                    if (action == ActionWaitingAtStation && still && settled && Timetable.CurrentDestinationHash(locomotive) == job.ReturnHash)
                    {
                        FinishReturn(locomotive, job);
                        return;
                    }

                    job.Save(locomotive);
                    return;

                case TaxiPhase.Summoned:
                    WatchStuck(job, action, now);

                    if (!atDestination) { job.Save(locomotive); return; }

                    job.Phase = TaxiPhase.AtPickup;
                    job.PickupAtMs = now;
                    job.Save(locomotive);
                    ForgetSummonOf(job.HolderUid);
                    if (job.WaitForMe) Message(job.HolderUid, "summon-arrived-wait", job.DestinationName, WaitMinutes);
                    else Message(job.HolderUid, "summon-arrived", job.DestinationName);
                    return;

                case TaxiPhase.AtPickup:
                    if (HolderAboard(job))
                    {
                        job.Phase = TaxiPhase.AwaitingDestination;
                        job.HolderLeftAtMs = -1;
                        job.Save(locomotive);
                        Message(job.HolderUid, "summon-boarded");
                        return;
                    }

                    if (job.PickupAtMs > now) job.PickupAtMs = now;

                    if (job.WaitForMe)
                    {
                        if (HolderGone(job)) { Depart(locomotive, job); return; }
                        if (TaxiJob.WaitedOut(job.PickupAtMs, now, WaitMinutes)) { Message(job.HolderUid, "wait-over", WaitMinutes); Depart(locomotive, job); return; }
                    }
                    else if (now - job.PickupAtMs >= SummonRules.PickupGraceMs) { Depart(locomotive, job); return; }

                    job.Save(locomotive);
                    return;

                case TaxiPhase.AwaitingDestination:
                    // Aboard: the ticket's own dialog takes it from here. Off again: as after a ride.
                    if (HolderAboard(job)) job.HolderLeftAtMs = -1;
                    else if (job.HolderLeftAtMs < 0 || job.HolderLeftAtMs > now) job.HolderLeftAtMs = now;

                    if (job.HolderLeftAtMs >= 0 && now - job.HolderLeftAtMs >= AlightGraceMs) { Depart(locomotive, job); return; }

                    job.Save(locomotive);
                    return;

                case TaxiPhase.Waiting:
                    // Held for the holder: aboard again, gone from the game, left waiting across a restart, or out of time.
                    if (HolderAboard(job))
                    {
                        job.Phase = TaxiPhase.AwaitingDestination;
                        job.HolderLeftAtMs = -1;
                        job.Save(locomotive);
                        Message(job.HolderUid, "summon-boarded");
                        return;
                    }

                    if (HolderGone(job) || job.WaitingSession != session) { Release(locomotive, job, null); return; }

                    if (job.WaitingSinceMs > now) job.WaitingSinceMs = now;
                    if (TaxiJob.WaitedOut(job.WaitingSinceMs, now, WaitMinutes)) { Release(locomotive, job, "wait-over"); return; }

                    job.Save(locomotive);
                    return;
            }
        }

        /// <summary>
        /// The conductor has had OrderSettleMs to take the latest orders, so its action code is
        /// about them. A job from before the stamp was kept has been under way for long.
        /// </summary>
        private static bool Settled(TaxiJob job, long now)
        {
            if (job.OrderedAtMs > now) job.OrderedAtMs = now;

            return job.OrderedAtMs <= 0 || now - job.OrderedAtMs >= OrderSettleMs;
        }

        private void WatchStuck(TaxiJob job, int action, long now)
        {
            if (action != ActionStuck) { job.StuckSinceMs = 0; job.StuckReported = false; return; }

            if (job.StuckSinceMs == 0 || job.StuckSinceMs > now) job.StuckSinceMs = now;
            if (job.StuckReported || now - job.StuckSinceMs < StuckReportMs) return;

            job.StuckReported = true;
            Message(job.HolderUid, "stuck");
        }

        /// <summary>
        /// Stay, held by the ticket: no timetable, so the conductor holds; the boiler out, so no
        /// fuel burns. What was set aside stays set aside for the release.
        /// </summary>
        private void EnterWaiting(Entity locomotive, TaxiJob job, long now)
        {
            Timetable.Clear(locomotive);

            job.Phase = TaxiPhase.Waiting;
            job.Stopping = false;
            job.HolderLeftAtMs = -1;
            job.StuckSinceMs = 0;
            job.StuckReported = false;
            job.WaitingSinceMs = now;
            job.WaitingSession = session;
            job.Save(locomotive);

            string put = fire.Available ? FireKeeping.TryExtinguish(fire, locomotive) : "unavailable";
            Message(job.HolderUid, put == "quenched" ? "waiting-done" : "nowater", WaitMinutes);
        }

        /// <summary>
        /// The wait is over: the boiler is lit again at nobody's expense (the bridge put it out),
        /// then the train leaves as after a ride. Without fuel it says so once and tries again
        /// every second.
        /// </summary>
        private void Release(Entity locomotive, TaxiJob job, string why)
        {
            if (fire.Available && fire.IsBurning(locomotive) != true)
            {
                string lit = FireKeeping.TryIgniteFree(fire, locomotive);

                if (lit != "lit")
                {
                    if (!job.StuckReported) { job.StuckReported = true; Message(job.HolderUid, "release-" + lit); }
                    job.Save(locomotive);
                    return;
                }
            }

            if (why != null) Message(job.HolderUid, why, WaitMinutes);
            Depart(locomotive, job);
        }

        /// <summary>
        /// The holder is off and the grace is over. The boiler at the time of the taking decides:
        /// a train that was burning was on its way, and goes back to its timetable at once; a
        /// train that stood cold stood there for a reason, and first goes back to where it stood,
        /// to get its timetable back and its boiler put out THERE.
        /// </summary>
        private void Depart(Entity locomotive, TaxiJob job)
        {
            ForgetSummonOf(job.HolderUid);

            if (job.SavedBurning && job.SavedTimetable != null && job.SavedTimetable.GetInt("count", 0) > 0)
            {
                Timetable.Restore(locomotive, job.SavedTimetable);
                TaxiJob.Remove(locomotive);
                Message(job.HolderUid, "resumed");
                return;
            }

            StationInfo back = job.ReturnStation();

            if (back == null)
            {
                FinishReturn(locomotive, job);
                return;
            }

            job.Phase = TaxiPhase.Returning;
            job.StuckSinceMs = 0;
            job.StuckReported = false;

            // The orders wait for a warm engine (GiveOrder); until then the conductor holds.
            Timetable.Clear(locomotive);
            job.OrderPending = true;
            job.WarmingSinceMs = api.World.ElapsedMilliseconds;
            job.Save(locomotive);

            if (!handBack.IsWarm(job.ConvoyHead, job.WarmingSinceMs)) Message(job.HolderUid, "warming");
        }

        /// <summary>
        /// Writes the orders once the engine is warm, or after WarmUpMs. The simulation drives a
        /// train the whole way at the speed it could do when it left loaded ground; a train sent
        /// off cold drives out before it has warmed, and crawls until somebody loads it again.
        /// </summary>
        private void GiveOrder(Entity locomotive, TaxiJob job, long now)
        {
            if (job.WarmingSinceMs <= 0 || job.WarmingSinceMs > now) job.WarmingSinceMs = now;

            if (!handBack.IsWarm(job.ConvoyHead, now) && now - job.WarmingSinceMs < WarmUpMs) { job.Save(locomotive); return; }

            job.OrderPending = false;
            job.WarmingSinceMs = 0;

            if (job.Phase == TaxiPhase.Returning)
            {
                StationInfo back = job.ReturnStation();
                if (back == null) { FinishReturn(locomotive, job); return; }

                Timetable.WriteSingle(locomotive, back, Timetable.ReturnHoldSeconds);
                job.OrderedAtMs = now;
                job.Save(locomotive);
                Message(job.HolderUid, "returning", back.Name);
                return;
            }

            StationInfo station = Find(locomotive, job.DestinationHash, job.DestinationDimension);

            if (station == null)
            {
                Timetable.Restore(locomotive, job.SavedTimetable);
                TaxiJob.Remove(locomotive);
                ForgetSummonOf(job.HolderUid);
                RestoreBoiler(locomotive, job);
                Message(job.HolderUid, "error-nostation");
                return;
            }

            Timetable.WriteSingle(locomotive, station);
            job.OrderedAtMs = now;
            job.Save(locomotive);

            double distance = SummonRules.Distance(locomotive.Pos.X, locomotive.Pos.Z, station.X + 0.5, station.Z + 0.5);
            Message(job.HolderUid, "summon-going", station.Name, SummonRules.EtaSeconds(distance, 0));
        }

        /// <summary>Back where it began: its timetable (or none) and its boiler as they were.</summary>
        private void FinishReturn(Entity locomotive, TaxiJob job)
        {
            bool hadTimetable = job.SavedTimetable != null && job.SavedTimetable.GetInt("count", 0) > 0;

            Timetable.Restore(locomotive, job.SavedTimetable);
            TaxiJob.Remove(locomotive);

            if (RestoreBoiler(locomotive, job) && hadTimetable) Message(job.HolderUid, "resumed-cold");
        }

        /// <summary>The boiler as it was before the ride. True when it had to be put out.</summary>
        private bool RestoreBoiler(Entity locomotive, TaxiJob job)
        {
            if (job.SavedBurning || !fire.Available || fire.IsBurning(locomotive) != true) return false;

            FireKeeping.TryExtinguish(fire, locomotive);
            return true;
        }

        private void AnswerPending(long now)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                PendingReach wait = pending[i];
                IServerPlayer player = api.World.PlayerByUid(wait.PlayerUid) as IServerPlayer;
                Entity locomotive = api.World.GetEntityById(wait.LocomotiveId);

                if (player == null || locomotive == null) { pending.RemoveAt(i); continue; }

                ReachStatus status = stations.Reachable(locomotive, out _);
                if (status == ReachStatus.Pending && now < wait.Deadline) continue;

                pending.RemoveAt(i);

                if (TrySeat(player, out Seat seat, out _) && seat.Locomotive.EntityId == wait.LocomotiveId)
                {
                    Send(player, Describe(seat, allowPending: false, player));
                }
            }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Where the player sits: a vehicle of the other mod, its convoy, and the convoy's engine.</summary>
        private bool TrySeat(IServerPlayer player, out Seat seat, out string error)
        {
            seat = null;
            error = "notintrain";

            IMountableSeat mount = player?.Entity?.MountedOn;
            Entity vehicle = mount?.Entity ?? mount?.MountSupplier?.OnEntity;
            if (vehicle?.Code?.Domain != TrainCargoHolderFinder.Domain) return false;

            long head = LocomotiveFinder.ConvoyOf(vehicle);
            Entity locomotive = LocomotiveFinder.HasEngine(vehicle) ? vehicle : LocomotiveFinder.LocomotiveOfConvoy(api.World, head);

            if (locomotive == null) { error = "noengine"; return false; }
            if (!ConvoyHasConductor(head)) { error = "nolocust"; return false; }

            seat = new Seat { Vehicle = vehicle, Head = head, Locomotive = locomotive };
            return true;
        }

        /// <summary>A conductor locust on any loaded vehicle of the convoy; it sits where the player put it.</summary>
        private bool ConvoyHasConductor(long head)
        {
            foreach (Entity entity in api.World.LoadedEntities.Values)
            {
                if (entity?.Code?.Domain != TrainCargoHolderFinder.Domain || LocomotiveFinder.ConvoyOf(entity) != head) continue;
                if (TrainSignals.HasConductorLocust(entity)) return true;
            }

            return false;
        }

        /// <summary>The holder is not in the game.</summary>
        private bool HolderGone(TaxiJob job) => api.World.PlayerByUid(job.HolderUid) == null;

        private bool HolderAboard(TaxiJob job)
        {
            IMountableSeat mount = (api.World.PlayerByUid(job.HolderUid) as IServerPlayer)?.Entity?.MountedOn;
            Entity vehicle = mount?.Entity ?? mount?.MountSupplier?.OnEntity;

            return vehicle != null && LocomotiveFinder.ConvoyOf(vehicle) == job.ConvoyHead;
        }

        /// <summary>The first thing in the player's inventory the other mod counts as a light.</summary>
        private ItemSlot LighterOf(IServerPlayer player)
        {
            ItemSlot found = null;

            player?.Entity?.WalkInventory(slot =>
            {
                if (slot?.Empty == false && fire.IsIgnitionSource(slot.Itemstack))
                {
                    found = slot;
                    return false;
                }

                return true;
            });

            return found;
        }

        private StationInfo Find(Entity locomotive, ulong hash, int dimension)
        {
            foreach (StationInfo station in stations.All(GaugeOf(locomotive)))
            {
                if (station.NameHash == hash && station.Dimension == dimension) return station;
            }

            return null;
        }

        /// <summary>The nearest station to the train, among those it can reach when that is known.</summary>
        private StationInfo Nearest(Entity locomotive)
        {
            ReachStatus status = stations.Reachable(locomotive, out HashSet<(ulong, int)> reachable);

            return NearestStation(locomotive.Pos.X, locomotive.Pos.Z, locomotive.Pos.Dimension, double.MaxValue, GaugeOf(locomotive),
                status == ReachStatus.Ready ? reachable : null);
        }

        /// <summary>The nearest station to a point, within a reach; any gauge when none is given.</summary>
        private StationInfo NearestStation(double x, double z, int dimension, double reach, byte? gauge, HashSet<(ulong, int)> among = null)
        {
            StationInfo best = null;
            double bestDistance = reach * reach;

            foreach (StationInfo station in stations.All(gauge))
            {
                if (station.Dimension != dimension) continue;
                if (among != null && !among.Contains((station.NameHash, station.Dimension))) continue;

                double dx = station.X + 0.5 - x;
                double dz = station.Z + 0.5 - z;
                double distance = dx * dx + dz * dz;

                if (distance > bestDistance) continue;

                bestDistance = distance;
                best = station;
            }

            return best;
        }

        /// <summary>Mine carts run on the narrow gauge (0), everything else on the standard one (1).</summary>
        public static byte GaugeOf(Entity locomotive)
        {
            string path = locomotive?.Code?.Path ?? "";
            return path.StartsWith("minecart", StringComparison.Ordinal) ? (byte)0 : (byte)1;
        }

        private void Send(IServerPlayer player, TaxiStationsPacket packet) => channel?.SendPacket(packet, player);

        private void Message(IServerPlayer player, string key, params object[] args)
        {
            // Server side: in the player's own language, not the server's.
            player?.SendMessage(GlobalConstants.GeneralChatGroup, Lang.GetL(player.LanguageCode, "signalslinkytt:ticket-" + key, args), EnumChatType.Notification);
        }

        private void Message(string playerUid, string key, params object[] args)
        {
            if (string.IsNullOrEmpty(playerUid)) return;
            Message(api.World.PlayerByUid(playerUid) as IServerPlayer, key, args);
        }
    }
}
