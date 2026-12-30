using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using SignalsLink.YTT.src.probe;
using SignalsLink.YTT.src.stoker;
using SignalsLink.YTT.src.train;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;

namespace SignalsLink.YTT.src.taxi
{
    /// <summary>
    /// Hands a loaded convoy back to the other mod's simulation whole, the way the mod itself
    /// does at the edge of loaded ground: every vehicle at once, so the simulation collects the
    /// complete train. Letting chunks unload under a train instead takes them one column at a
    /// time, slower than the five seconds the simulation gives a train to come together, and
    /// leaves it in pieces. Reflection only, behind the probe; one failure stands it down.
    /// </summary>
    public sealed class TrainHandBack
    {
        private readonly ICoreServerAPI api;
        private readonly YttSurface surface;
        private readonly ILogger logger;
        private bool failed;

        public TrainHandBack(ICoreServerAPI api, YttSurface surface, ILogger logger)
        {
            this.api = api;
            this.surface = surface;
            this.logger = logger;
            engine = new YttEngine(surface);
        }

        /// <summary>Warm: the boiler at this share of its thermostat's target. The thermostat holds it around the target, so exactly there is not asked.</summary>
        public const double WarmShare = 0.95;

        /// <summary>Fallback without a readable thermostat: power still rising this much over PlateauMs is a boiler still warming.</summary>
        public const double PlateauGrowth = 0.02;
        public const long PlateauMs = 15000;

        private readonly YttEngine engine;
        private PropertyInfo temperature;
        private readonly Dictionary<long, (double potential, long since)> warming = new Dictionary<long, (double, long)>();

        public bool Available => !failed && surface?.VirtualizeConvoyMethod != null;

        /// <summary>
        /// The simulation drives a train at the speed its engine could do when it was handed over,
        /// for the whole way: engine power times the boiler's heat at that moment, nothing warms
        /// it up out there. So a train about to travel waits until its boiler is warm: at its
        /// thermostat's target, read straight off the controller, which answers at once for a
        /// boiler already hot. Without a readable thermostat, until the power it reports has
        /// stopped growing. Unknown counts as warm.
        /// </summary>
        public bool IsWarm(long head, long now)
        {
            Entity locomotive = LocomotiveFinder.LocomotiveOfConvoy(api.World, head);
            if (locomotive == null) return true;

            try
            {
                bool? byThermostat = WarmByThermostat(locomotive);
                if (byThermostat.HasValue) return byThermostat.Value;

                return WarmByPlateau(head, locomotive, now);
            }
            catch (Exception e)
            {
                logger?.Warning("[SignalsLink.YTT] could not read an engine's boiler; trains count as warm: " + e.Message);
                return true;
            }
        }

        /// <summary>Temperature against the thermostat's target (the configured maximum when none is set); null when either cannot be read.</summary>
        private bool? WarmByThermostat(Entity locomotive)
        {
            if (surface?.CanSetThrottle != true) return null;

            object controller = engine.ControllerOf(locomotive);
            if (controller == null) return null;

            temperature ??= controller.GetType().GetProperty("TemperatureC", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (temperature?.GetValue(controller) is not double current) return null;

            object configuration = surface.Throttle.Configuration.GetValue(controller);
            if (ThrottleMembers.Read(surface.Throttle.MaxTemperature, configuration) is not double maximum) return null;

            double target = surface.Throttle.Limit.GetValue(controller) is double limit && limit >= 0 ? Math.Min(limit, maximum) : maximum;
            if (target <= 100) return true;

            return current >= WarmShare * target;
        }

        private bool WarmByPlateau(long head, Entity locomotive, long now)
        {
            if (surface?.DrivePotentialMethod == null) return true;

            object steam = locomotive.GetBehavior(YttSurface.SteamBehavior);
            if (steam == null) return true;

            object[] args = { 0.0, 0.0 };
            if (surface.DrivePotentialMethod.Invoke(steam, args) is not true) return false;

            double potential = (double)args[0], limit = (double)args[1];
            if (limit > 0 && potential >= limit) return true;

            if (!warming.TryGetValue(head, out (double potential, long since) seen) || potential > seen.potential * (1 + PlateauGrowth))
            {
                warming[head] = (potential, now);
                return false;
            }

            return now - seen.since >= PlateauMs;
        }

        /// <summary>True when the simulation took the convoy; false when it is not whole, somebody sits in it, or the mod refused.</summary>
        public bool TryHandBack(long head)
        {
            if (!Available || head == 0) return false;

            try
            {
                List<Entity> vehicles = new List<Entity>();

                foreach (Entity entity in api.World.LoadedEntities.Values)
                {
                    if (entity?.Code?.Domain != TrainCargoHolderFinder.Domain || !surface.ConvoyVehicleType.IsInstanceOfType(entity)) continue;
                    if (LocomotiveFinder.ConvoyOf(entity) == head) vehicles.Add(entity);
                }

                if (vehicles.Count == 0) return false;

                vehicles.Sort((a, b) => Order(a).CompareTo(Order(b)));

                int expected = Expected(vehicles[0]);
                if (expected > 0 && vehicles.Count != expected)
                {
                    logger?.Debug("[SignalsLink.YTT] train {0} is not whole ({1} of {2} loaded); not handed back", head, vehicles.Count, expected);
                    return false;
                }

                // The simulation builds the virtual train from the head's route; a head that cannot give one
                // (not a locomotive, or none to be had) would come back frozen, so leave that train be.
                Entity headVehicle = vehicles.Find(v => v.EntityId == head);
                if (headVehicle == null || !surface.ExportPathTapeMethod.DeclaringType.IsInstanceOfType(headVehicle)
                    || surface.ExportPathTapeMethod.Invoke(headVehicle, new object[] { null, 0.0 }) is not true)
                {
                    logger?.Debug("[SignalsLink.YTT] train {0}: its head has no route to give the simulation; not handed back", head);
                    return false;
                }

                IList ordered = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(surface.ConvoyVehicleType));
                foreach (Entity vehicle in vehicles) ordered.Add(vehicle);

                bool taken = surface.VirtualizeConvoyMethod.Invoke(surface.OffscreenSystem, new object[] { ordered }) is true;
                if (taken) warming.Remove(head);
                logger?.Debug("[SignalsLink.YTT] train {0} ({1} vehicle(s)) handed back to the simulation: {2}", head, vehicles.Count, taken);
                return taken;
            }
            catch (Exception e)
            {
                failed = true;
                logger?.Error("[SignalsLink.YTT] could not hand a train back to the simulation: " + e
                    + " Trains are left to the chunk unloader for the rest of this session.");
                return false;
            }
        }

        private int Order(Entity vehicle) => surface.ConvoyVehicleType.GetProperty("ConvoyOrderIndex")?.GetValue(vehicle) is int order ? order : 0;

        private int Expected(Entity vehicle) => surface.ConvoyVehicleType.GetProperty("ExpectedConvoyMemberCount")?.GetValue(vehicle) is int count ? count : 0;
    }
}
