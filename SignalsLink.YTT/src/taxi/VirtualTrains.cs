using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SignalsLink.YTT.src.probe;
using SignalsLink.YTT.src.trainname;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace SignalsLink.YTT.src.taxi
{
    /// <summary>
    /// The trains the other mod drives off-screen, read as candidates for summoning. Reads only,
    /// through the members the surface probe checked; one failure stands it down for the session
    /// and the ticket summons loaded trains only.
    /// </summary>
    public class VirtualTrains
    {
        private readonly YttSurface surface;
        private readonly ILogger logger;
        private bool failed;

        /// <summary>A ride carried by an off-screen locomotive, with what the dispatcher needs to bring the train in.</summary>
        public sealed class VirtualJob
        {
            public long Head;
            public long LocomotiveId;
            public TaxiJob Job;

            /// <summary>The simulation's automation status by name (Going, WaitingAtStation, ...); empty without automation.</summary>
            public string Status = "";

            public bool Orphaned;
            public IReadOnlyList<(int x, int z)> Columns = Array.Empty<(int, int)>();
        }

        /// <summary>Jobs read once per snapshot: its bytes do not change while the train is virtual.</summary>
        private readonly ConditionalWeakTable<object, TaxiJob> jobs = new ConditionalWeakTable<object, TaxiJob>();
        private readonly ConditionalWeakTable<object, string> owners = new ConditionalWeakTable<object, string>();
        private static readonly TaxiJob NoJob = new TaxiJob();

        public VirtualTrains(YttSurface surface, ILogger logger)
        {
            this.surface = surface;
            this.logger = logger;
        }

        public bool Available => !failed && surface?.CanWatchApproach == true && surface.CanReadVirtualTrains;

        /// <summary>Every virtual convoy as a candidate, in the given dimension. Never cached.</summary>
        public List<TrainCandidate> Candidates(int dimension)
        {
            List<TrainCandidate> trains = new List<TrainCandidate>();
            if (!Available) return trains;

            try
            {
                if (surface.VirtualConvoysField.GetValue(surface.OffscreenSystem) is not IDictionary convoys) return trains;

                foreach (object convoy in convoys.Values)
                {
                    TrainCandidate train = Read(convoy, dimension);
                    if (train != null) trains.Add(train);
                }
            }
            catch (Exception e)
            {
                failed = true;
                trains.Clear();
                logger?.Error("[SignalsLink.YTT] could not read the off-screen trains: " + e
                    + " The ticket summons loaded trains only for the rest of this session.");
            }

            return trains;
        }

        private TrainCandidate Read(object convoy, int dimension)
        {
            if (surface.ConvoyOrphanedField.GetValue(convoy) is true) return null;
            if (surface.ConvoyVehiclesField.GetValue(convoy) is not IList vehicles || vehicles.Count == 0) return null;
            if (surface.ConvoyPosesField.GetValue(convoy) is not IList poses || poses.Count == 0) return null;

            bool passenger = false, conductor = false, engine = false;
            double fuel = double.MaxValue, water = double.MaxValue, speed = 0;
            byte gauge = 0;
            TaxiJob job = null;
            string owner = "";

            foreach (object vehicle in vehicles)
            {
                string code = surface.SnapshotCodeField.GetValue(vehicle) as string ?? "";
                if (SummonRules.IsPassengerCar(code)) passenger = true;
                if (surface.SnapshotConductorField.GetValue(vehicle) is true) conductor = true;
                gauge = (byte)surface.SnapshotGaugeField.GetValue(vehicle);

                if (surface.SnapshotEngineField.GetValue(vehicle) is true)
                {
                    engine = true;
                    if (surface.SnapshotBytesField != null)
                    {
                        job ??= JobOf(vehicle);
                        if (owner.Length == 0) owner = OwnerOf(vehicle);
                    }
                    fuel = Math.Min(fuel, (double)surface.SnapshotFuelSecondsField.GetValue(vehicle));
                    water = Math.Min(water, (double)surface.SnapshotWaterSecondsField.GetValue(vehicle));
                    speed = Math.Max(speed, (double)surface.SnapshotSpeedField.GetValue(vehicle));
                }
            }

            List<(double, double)> positions = Positions(poses);

            int lead = (int)surface.ConvoyLeadIndexField.GetValue(convoy);
            if (lead < 0 || lead >= positions.Count) lead = 0;

            return new TrainCandidate
            {
                Head = (long)surface.ConvoyHeadKeyField.GetValue(convoy),
                Virtual = true,
                Owner = owner,
                X = positions[lead].Item1,
                Z = positions[lead].Item2,
                // The simulation keeps no dimension of its own; its trains are where the station is.
                Dimension = dimension,
                Gauge = gauge,
                HasPassengerCar = passenger,
                HasConductor = conductor,
                HasEngine = engine,
                HasPlayers = false,
                HasFuelAndWater = engine && fuel > 0 && water > 0,
                // The ride itself when it can be read, as for a loaded train; the timetable's shape otherwise.
                OnTaxiRide = job != null ? !job.Free : OnTaxiRide(convoy),
                SpeedBps = speed,
                Columns = new List<(int, int)>(SummonRules.ColumnsAround(positions)),
            };
        }

        private List<(double, double)> Positions(IList poses)
        {
            List<(double, double)> positions = new List<(double, double)>(poses.Count);
            foreach (object pose in poses)
            {
                positions.Add(((double)surface.PoseXField.GetValue(pose), (double)surface.PoseZField.GetValue(pose)));
            }

            return positions;
        }

        /// <summary>Every off-screen train whose locomotive carries a ride. Never cached beyond the snapshot.</summary>
        public List<VirtualJob> Jobs()
        {
            List<VirtualJob> found = new List<VirtualJob>();
            if (!Available || surface.SnapshotBytesField == null) return found;

            try
            {
                if (surface.VirtualConvoysField.GetValue(surface.OffscreenSystem) is not IDictionary convoys) return found;

                foreach (object convoy in convoys.Values)
                {
                    if (surface.ConvoyVehiclesField.GetValue(convoy) is not IList vehicles || vehicles.Count == 0) continue;

                    foreach (object vehicle in vehicles)
                    {
                        TaxiJob job = JobOf(vehicle);
                        if (job == null) continue;

                        object automation = surface.ConvoyAutomationField.GetValue(convoy);
                        IList poses = surface.ConvoyPosesField.GetValue(convoy) as IList;

                        found.Add(new VirtualJob
                        {
                            Head = (long)surface.ConvoyHeadKeyField.GetValue(convoy),
                            LocomotiveId = (long)surface.SnapshotEntityIdField.GetValue(vehicle),
                            Job = job,
                            Status = automation == null ? "" : surface.AutomationStatusField.GetValue(automation)?.ToString() ?? "",
                            Orphaned = surface.ConvoyOrphanedField.GetValue(convoy) is true,
                            Columns = poses == null ? Array.Empty<(int, int)>() : new List<(int, int)>(SummonRules.ColumnsAround(Positions(poses))),
                        });

                        // One ride per train.
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                failed = true;
                found.Clear();
                logger?.Error("[SignalsLink.YTT] could not read the off-screen trains' rides: " + e
                    + " Off-screen rides finish only when somebody loads the train, for the rest of this session.");
            }

            return found;
        }

        /// <summary>The uid of the player who named the locomotive in this snapshot; empty when nameless. Read once per snapshot.</summary>
        private string OwnerOf(object vehicle)
        {
            if (owners.TryGetValue(vehicle, out string known)) return known;

            SnapshotAttributes.ReadName(surface.SnapshotBytesField.GetValue(vehicle) as byte[], out _, out string owner);
            owner ??= "";
            owners.Add(vehicle, owner);
            return owner;
        }

        /// <summary>The ride in a locomotive snapshot's server attributes, or null.</summary>
        private TaxiJob JobOf(object vehicle)
        {
            if (jobs.TryGetValue(vehicle, out TaxiJob known)) return ReferenceEquals(known, NoJob) ? null : known;

            TaxiJob job = null;
            string code = surface.SnapshotCodeField.GetValue(vehicle) as string ?? "";

            if (code.Contains("sglocomotive", StringComparison.Ordinal))
            {
                ITreeAttribute tree = SnapshotAttributes.Server(surface.SnapshotBytesField.GetValue(vehicle) as byte[])?.GetTreeAttribute(TaxiJob.Key);
                if (tree != null) job = TaxiJob.FromTree(tree);
            }

            jobs.Add(vehicle, job ?? NoJob);
            return job;
        }

        /// <summary>A taxi timetable is one stop held for a day; nobody writes that by hand. The way back holds a second less and counts as free.</summary>
        private bool OnTaxiRide(object convoy)
        {
            object automation = surface.ConvoyAutomationField.GetValue(convoy);
            if (automation == null) return false;
            if (surface.AutomationRouteField.GetValue(automation) is not Array route || route.Length != 1) return false;

            object stop = route.GetValue(0);
            return stop != null && (int)surface.RouteHoldSecondsField.GetValue(stop) == Timetable.HoldSeconds;
        }
    }
}
