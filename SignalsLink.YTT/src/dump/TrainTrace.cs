using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using SignalsLink.YTT.src.trainname;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;

namespace SignalsLink.YTT.src.dump
{
    /// <summary>
    /// `/slytt trace on|off`: a running account of every train in the server log, for hunting a
    /// bug that only shows in a replay. Every half second it reads what YTT believes - loaded
    /// convoys with the conductor's last action, virtual and pending convoys with their status,
    /// the occupancy table of the rail graph - and writes a line for each change; every ten
    /// seconds a heartbeat with positions. Rail vehicles appearing and vanishing are written the
    /// moment it happens, with the reason. Reflection only, read only, like the dump; off by
    /// default and never saved.
    /// </summary>
    public sealed class TrainTrace
    {
        private const int TickMs = 500;
        private const long HeartbeatMs = 10000;
        private const string Prefix = "[SLYTT trace] ";

        private const BindingFlags Anywhere =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly ICoreServerAPI api;
        private readonly ModSystem offscreen;
        private readonly ModSystem railGraph;
        private readonly ModSystem automation;

        private long listener;
        private long lastHeartbeat;
        private string lastOccupancy = "";
        private readonly Dictionary<string, string> last = new Dictionary<string, string>();
        private readonly Dictionary<long, string> snapshotNames = new Dictionary<long, string>();

        public bool Running { get; private set; }

        public TrainTrace(ICoreServerAPI api)
        {
            this.api = api;
            offscreen = api.ModLoader.GetModSystem("YangTransport.OffscreenConvoySimSystem");
            railGraph = api.ModLoader.GetModSystem("YangTransport.RailGraphServerSystem");
            automation = api.ModLoader.GetModSystem("YangTransport.RailAutomationPathingSystem");
        }

        public void Start()
        {
            if (Running) return;

            Running = true;
            last.Clear();
            lastOccupancy = "";
            lastHeartbeat = 0;
            api.Event.OnEntitySpawn += OnSpawn;
            api.Event.OnEntityLoaded += OnLoaded;
            api.Event.OnEntityDespawn += OnDespawn;
            listener = api.Event.RegisterGameTickListener(Tick, TickMs);
            Log("on");
        }

        public void Stop()
        {
            if (!Running) return;

            Running = false;
            api.Event.OnEntitySpawn -= OnSpawn;
            api.Event.OnEntityLoaded -= OnLoaded;
            api.Event.OnEntityDespawn -= OnDespawn;
            api.Event.UnregisterGameTickListener(listener);
            Log("off");
        }

        // ------------------------------------------------------------------ entity events

        private void OnSpawn(Entity entity)
        {
            if (IsRailVehicle(entity)) Log("spawn " + Describe(entity));
        }

        private void OnLoaded(Entity entity)
        {
            if (IsRailVehicle(entity)) Log("loaded " + Describe(entity));
        }

        private void OnDespawn(Entity entity, EntityDespawnData reason)
        {
            if (IsRailVehicle(entity)) Log("despawn " + Describe(entity) + " reason=" + (reason?.Reason.ToString() ?? "?"));
        }

        private static bool IsRailVehicle(Entity entity)
        {
            return entity != null && entity.GetType().GetInterface("IRailwayConvoyVehicle") != null;
        }

        private string Describe(Entity entity)
        {
            string name = TrainName.NameOf(entity);

            return entity.EntityId + " " + entity.Code?.Path
                + (name != null ? " \"" + name + "\"" : "")
                + " @" + Pos(entity.Pos.X, entity.Pos.Z)
                + " head=" + Get(entity, "ConvoyHeadEntityID")
                + " gen=" + entity.Attributes.GetLong("yangtransport:authorityGeneration", 0)
                + " derailed=" + Get(entity, "Derailed");
        }

        // ------------------------------------------------------------------ the tick

        private void Tick(float dt)
        {
            try
            {
                long now = api.World.ElapsedMilliseconds;
                bool heartbeat = now - lastHeartbeat >= HeartbeatMs;
                if (heartbeat) lastHeartbeat = now;

                Dictionary<string, (string state, string where)> seen = new Dictionary<string, (string, string)>();

                LoadedConvoys(seen);
                VirtualConvoys(seen, now);
                Occupancy();

                foreach (KeyValuePair<string, (string state, string where)> pair in seen)
                {
                    bool changed = !last.TryGetValue(pair.Key, out string before) || before != pair.Value.state;
                    if (changed) last[pair.Key] = pair.Value.state;
                    if (changed || heartbeat) Log(pair.Key + " " + pair.Value.state + " " + pair.Value.where);
                }

                List<string> gone = new List<string>();
                foreach (string key in last.Keys)
                {
                    if (!seen.ContainsKey(key)) gone.Add(key);
                }

                foreach (string key in gone)
                {
                    last.Remove(key);
                    Log(key + " gone");
                }
            }
            catch (Exception e)
            {
                api.Logger.Error("[SignalsLink.YTT] trace failed, switching off: " + e);
                Stop();
            }
        }

        /// <summary>Loaded rail vehicles grouped by convoy head; the conductor's last action from the pathing system.</summary>
        private void LoadedConvoys(Dictionary<string, (string, string)> seen)
        {
            IDictionary states = Get(automation, "AutomationStates") as IDictionary;
            Dictionary<long, List<Entity>> byHead = new Dictionary<long, List<Entity>>();

            foreach (Entity entity in api.World.LoadedEntities.Values)
            {
                if (!IsRailVehicle(entity)) continue;

                long head = Get(entity, "ConvoyHeadEntityID") is long h && h != 0 ? h : entity.EntityId;
                if (!byHead.TryGetValue(head, out List<Entity> members)) byHead[head] = members = new List<Entity>();
                members.Add(entity);
            }

            foreach (KeyValuePair<long, List<Entity>> pair in byHead)
            {
                List<string> names = new List<string>();
                Entity engine = null;
                bool derailed = false;
                double speed = 0;

                foreach (Entity entity in pair.Value)
                {
                    string name = TrainName.NameOf(entity);
                    if (name != null) names.Add(name);
                    if (Get(entity, "Derailed") is true) derailed = true;
                    if (TrainName.IsLocomotive(entity))
                    {
                        engine ??= entity;
                        speed = Math.Max(speed, Math.Abs(entity.Attributes.GetDouble("speed", 0)));
                    }
                }

                Entity lead = engine ?? pair.Value[0];
                bool? burning = engine == null ? null : api.ModLoader.GetModSystem<SignalsLinkYttMod>()?.Fire?.IsBurning(engine);

                string action = "";
                if (states != null && states.Contains(pair.Key))
                {
                    object state = states[pair.Key];
                    action = " action=" + Get(state, "LastActionCode") + " \"" + Get(state, "LastActionText") + "\"";
                }

                string stateText = "n=" + pair.Value.Count
                    + (names.Count > 0 ? " \"" + string.Join(",", names) + "\"" : "")
                    + " moving=" + (speed > 0.05)
                    + " fire=" + (burning?.ToString() ?? "?")
                    + " derailed=" + derailed
                    + action;

                seen["L " + pair.Key] = (stateText, "@" + Pos(lead.Pos.X, lead.Pos.Z) + " speed=" + Num(speed));
            }
        }

        /// <summary>Virtual and pending convoys of the offscreen simulation.</summary>
        private void VirtualConvoys(Dictionary<string, (string, string)> seen, long now)
        {
            if (Get(offscreen, "VirtualConvoys") is IDictionary virtuals)
            {
                foreach (DictionaryEntry entry in virtuals)
                {
                    object convoy = entry.Value;
                    object auto = Get(convoy, "Automation");
                    IList vehicles = Get(convoy, "Vehicles") as IList;
                    IList poses = Get(convoy, "FrozenPoses") as IList;
                    ICollection columns = Get(convoy, "DesiredMaterializationColumns") as ICollection;
                    ICollection edges = Get(convoy, "PublishedOccupancyEdges") as ICollection;

                    List<string> names = new List<string>();
                    for (int i = 0; vehicles != null && i < vehicles.Count; i++)
                    {
                        string name = SnapshotNameOf(vehicles[i]);
                        if (name != null) names.Add(name);
                    }

                    int lead = Get(convoy, "LeadIndex") is int l ? l : 0;
                    object pose = poses != null && poses.Count > 0 ? poses[Math.Min(Math.Max(0, lead), poses.Count - 1)] : null;

                    string stateText = "n=" + (vehicles?.Count.ToString() ?? "?")
                        + (names.Count > 0 ? " \"" + string.Join(",", names) + "\"" : "")
                        + " orphaned=" + Get(convoy, "Orphaned")
                        + " stopped=" + Get(convoy, "TerminalStopped")
                        + " status=" + (auto == null ? "none" : Get(auto, "Status")?.ToString())
                        + " waitingSignal=" + Get(convoy, "HasIndexedWaitingSignal")
                        + " needColumns=" + (columns?.Count.ToString() ?? "?")
                        + " occupiedEdges=" + (edges?.Count.ToString() ?? "?");

                    string where = pose == null ? "@?" : "@" + Pos(Convert.ToDouble(Get(pose, "X")), Convert.ToDouble(Get(pose, "Z")))
                        + " speed=" + Num(auto == null ? Get(convoy, "InitialSpeed") : Get(auto, "CurrentSpeedBPS"));

                    seen["V " + Get(convoy, "HeadKey")] = (stateText, where);
                }
            }

            if (Get(offscreen, "PendingConvoys") is IDictionary pending)
            {
                foreach (DictionaryEntry entry in pending)
                {
                    object convoy = entry.Value;
                    long created = Get(convoy, "CreatedMS") is long c ? c : now;

                    string stateText = "collected=" + Get(convoy, "CollectedCount") + "/" + Get(convoy, "ExpectedCount")
                        + " headSeen=" + Get(convoy, "HeadSeen")
                        + " invalid=" + Get(convoy, "Invalid")
                        + " tape=" + (Get(convoy, "StartPathTape") != null);

                    seen["P " + entry.Key] = (stateText, "age=" + (now - created) + "ms");
                }
            }
        }

        /// <summary>The rail graph's occupancy table, zone by zone, whenever it changes.</summary>
        private void Occupancy()
        {
            if (Get(railGraph, "OwnersByZone") is not IDictionary byZone) return;

            SortedDictionary<string, string> rows = new SortedDictionary<string, string>(StringComparer.Ordinal);

            foreach (DictionaryEntry entry in byZone)
            {
                List<string> owners = new List<string>();
                if (entry.Value is IEnumerable set) foreach (object owner in set) owners.Add(owner.ToString());
                owners.Sort(StringComparer.Ordinal);
                rows[Zone(entry.Key)] = "[" + string.Join(",", owners) + "]";
            }

            StringBuilder text = new StringBuilder();
            foreach (KeyValuePair<string, string> row in rows) text.Append(row.Key).Append(':').Append(row.Value).Append(' ');

            string occupancy = text.ToString();
            if (occupancy == lastOccupancy) return;

            lastOccupancy = occupancy;
            Log("occupancy serial=" + Get(railGraph, "OccupancyChangeSerialNumber") + " " + (occupancy.Length == 0 ? "(empty)" : occupancy));
        }

        // ------------------------------------------------------------------ helpers

        private string SnapshotNameOf(object snapshot)
        {
            long id = Get(snapshot, "EntityID") is long l ? l : 0;
            if (snapshotNames.TryGetValue(id, out string known)) return known;

            string name = null;
            try { SnapshotAttributes.ReadName(Get(snapshot, "Bytes") as byte[], out name, out _); }
            catch (Exception) { }

            snapshotNames[id] = name;
            return name;
        }

        /// <summary>Zone ids are hashes; the last six hex digits tell them apart well enough.</summary>
        private static string Zone(object key)
        {
            string hex = Convert.ToUInt64(key).ToString("x", CultureInfo.InvariantCulture);
            return "z" + (hex.Length > 6 ? hex.Substring(hex.Length - 6) : hex);
        }

        private static string Pos(double x, double z)
        {
            return ((int)Math.Floor(x)).ToString(CultureInfo.InvariantCulture) + "," + ((int)Math.Floor(z)).ToString(CultureInfo.InvariantCulture)
                + " col " + ((int)Math.Floor(x / 32)).ToString(CultureInfo.InvariantCulture) + "/" + ((int)Math.Floor(z / 32)).ToString(CultureInfo.InvariantCulture);
        }

        private static string Num(object value)
        {
            return value == null ? "?" : Convert.ToDouble(value).ToString("F1", CultureInfo.InvariantCulture);
        }

        private void Log(string line) => api.Logger.Notification(Prefix + line);

        /// <summary>A field or property by name, wherever declared and whatever its visibility; interfaces last.</summary>
        private static object Get(object target, string name)
        {
            if (target == null) return null;

            for (Type type = target.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, Anywhere | BindingFlags.DeclaredOnly);
                if (field != null) return field.GetValue(target);

                PropertyInfo property = type.GetProperty(name, Anywhere | BindingFlags.DeclaredOnly);
                if (property != null && property.GetIndexParameters().Length == 0) return property.GetValue(target);
            }

            foreach (Type contract in target.GetType().GetInterfaces())
            {
                PropertyInfo property = contract.GetProperty(name);
                if (property != null) return property.GetValue(target);
            }

            return null;
        }
    }
}
