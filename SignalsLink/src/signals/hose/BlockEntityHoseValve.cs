using signals.src;
using signals.src.signalNetwork;
using SignalsLink.src.signals;
using SignalsLink.src.signals.managedchute.transporting;
using SignalsLink.src.signals.paperConditions;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using SignalsLink.src.signals.link;

namespace SignalsLink.src.signals.hose
{
    /// <summary>
    /// Valve block entity. Signals anchors: index 0 = Input (like ManagedChute), index 1 =
    /// Output (isSource — its value is decided by paper conditions and pushed on the signal
    /// tick, like the BlockSensor). Index 2 = hose anchor (handled by the block, not the BE).
    /// Liquid transfer, host detection and shape swap are added in step 5+.
    /// </summary>
    public class BlockEntityHoseValve : BlockEntity, IBESignalReceptor, IPaperConditionsHost, ISignalBuffer, ILinkMountHost
    {
        public const int INPUT = 0;
        public const int OUTPUT = 1;
        public const int HOSE = 2;

        private const byte UNLIMITED_TRANSFER = 15;

        private int checkRateMs = 200;
        // Flow-rate cap: how many litres this valve may move per tick. Keeps the transfer
        // gradual (a whole barrel takes a while) instead of emptying in one tick.
        private decimal maxLitresPerTick = 1.0m;

        public byte signalState;
        private decimal remaining;
        private bool unlimited;

        /// <summary>Does this valve currently have Input credit (a batch, or continuous)?</summary>
        public bool HasInput => conditionsEvaluator.IsGated ? conditionsEvaluator.GateOpen : unlimited || remaining > 0;

        // The far end of the hose IS the source, so there is no slot to pick and a block needs no
        // source-scoped condition to be a valid transfer.
        public bool RequiresTransferSelector => false;

        public bool SupportsGates => true;

        // `sort` on the paper: the valve pushes its host's liquid down the line to the junctions.
        public bool SupportsSorting => true;

        // Output anchor (index 1) — holds its last value until paper conditions override it.
        public byte outputState;
        private byte? lastPushedOutput;

        private SignalNetworkMod signalMod;

        private static readonly AssetLocation waterSound = new AssetLocation("sounds/block/water");

        private string conditionsText = null;
        private PaperConditionsEvaluator conditionsEvaluator = new PaperConditionsEvaluator();

        // Drain (výlevka) visuals: the server bumps drainPulse + stores the poured liquid on every
        // successful drain tick (synced to clients); the client renders spout particles for a short
        // window after each pulse, tinted with the liquid's colour.
        private int drainPulse;
        private ItemStack drainLiquid;
        private int lastClientPulse = -1;
        private long lastDrainMs;

        // Flow pulse: bumped server-side whenever the random flow sound plays (synced to clients),
        // so the client can wobble the hose in time with the audible surge of liquid. flowFar is the
        // anchor at the far end of the segment that is actually flowing, so that a valve with
        // several hoses wobbles only that one; stored relative to Pos (see To/FromTreeAttributes).
        private int flowPulse;
        private int lastClientFlowPulse = -1;
        private NodePos flowFar;

        // Idle backoff: after repeated unproductive pull attempts (source empty, target full, no
        // host, dangling hose …) the valve runs the heavier pull less often, then snaps back to
        // full rate as soon as something moves. Waiting for an arbitration turn does NOT back off,
        // so two facing valves keep alternating snappily.
        private int noWorkStreak;
        private int tickSkip;

        // Round-robin cursor over the valve's hose lines: the far anchor currently being served.
        // Stored as an anchor rather than an index, because the source list is rebuilt every tick.
        // Not persisted (like the arbitration token) — after a load the rotation simply restarts.
        private NodePos currentSource;

        public int SignalInputsCount => 3; // 2 Signals anchors + 1 hose anchor (selection boxes 0..2)

        public string ConditionsText
        {
            get => conditionsText;
            set
            {
                conditionsText = value;
                conditionsEvaluator?.SetConditionsText(conditionsText);
                remaining = 0; // reconfiguring clears the pending batch (it may no longer be valid)
                MarkDirty();
            }
        }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);

            conditionsEvaluator?.SetConditionsText(conditionsText);

            signalMod = api.ModLoader.GetModSystem<SignalNetworkMod>();
            signalMod.RegisterSignalTickListener(OnSignalNetworkTick);

            if (api is ICoreServerAPI)
            {
                checkRateMs = Block?.Attributes?["liquid-checkrateMs"].AsInt(200) ?? 200;
                maxLitresPerTick = (decimal)(Block?.Attributes?["hose-litres-per-tick"].AsFloat(1.0f) ?? 1.0f);
                RegisterDelayedCallback(dt =>
                {
                    UpdateMountState();
                    RegisterGameTickListener(MoveLiquid, checkRateMs);
                }, 10 + api.World.Rand.Next(200));
            }
            else if (api is ICoreClientAPI)
            {
                RegisterGameTickListener(ClientDrainTick, 50);
            }
        }

        /// <summary>Called by the block when a neighbour changes — the host may have appeared/disappeared.</summary>
        public void OnNeighbourChanged(BlockPos neibpos)
        {
            if (Api is ICoreServerAPI) UpdateMountState();
        }

        #region Mount state (shape) — hung on host / stand (no host) / drain (floor)

        /// <summary>
        /// Swaps the block to the correct `mount` variant based on placement + host presence:
        /// side=down → drain (výlevka); wall/ceiling + host → hung (no legs); wall/ceiling + no
        /// host → stand (legs). Mirrors <c>BEBlockSensor.UpdateBlockState</c>.
        /// </summary>
        private void UpdateMountState()
        {
            if (Api is not ICoreServerAPI) return;

            Block cur = Api.World.BlockAccessor.GetBlock(Pos);
            string orientation = cur.Variant["orientation"];
            string side = cur.Variant["side"];
            if (orientation == null || side == null) return;

            // The three mount states are three separate block codes (each with only
            // orientation+side variants, so rotation works exactly like ManagedChute).
            string desired = DesiredBlockCode(side);
            if (cur.FirstCodePart() == desired) return;

            Block newBlock = Api.World.GetBlock(new AssetLocation("signalslink", desired + "-" + orientation + "-" + side));
            if (newBlock != null)
            {
                Api.World.BlockAccessor.ExchangeBlock(newBlock.Id, Pos);
                Api.World.BlockAccessor.MarkBlockDirty(Pos);
            }
        }

        private string DesiredBlockCode(string side)
        {
            if (side == "down") return "hosevalvedrain";                // floor → drain (výlevka)
            if (side == "up") return "hosevalveroof";                    // ceiling → roof shape, host or air
            return HasContainerHost() ? "hosevalve" : "hosevalvestand";  // wall → hung (host) / stand (air)
        }

        private bool HasContainerHost()
        {
            BlockPos p = Pos.AddCopy(GetSideFace());
            if (vat.BlockVat.HostAt(Api.World.BlockAccessor, p, Pos) != null) return true;
            return Api.World.BlockAccessor.GetBlockEntity(p) is IBlockEntityContainer c && c.Inventory != null;
        }

        #endregion

        /// <summary>
        /// Server tick wrapper: gates the (heavier) pull behind an idle backoff so a valve that
        /// can't currently do anything stops re-resolving its source/conditions every tick.
        /// </summary>
        private void MoveLiquid(float dt)
        {
            using var regexDiagnostics = RegexDiagnostics.Begin(Api, Pos, "HoseValve");
            if (Api is not ICoreServerAPI) return;

            // Blocks with an `output` action are evaluated on EVERY tick, whatever the Input pin
            // says. That is what makes the pin a reading of the current state rather than a memory
            // of the last thing that moved it.
            EvaluateOutputs();

            if (!HasInput) { noWorkStreak = 0; tickSkip = 0; return; } // truly idle → cheap no-op

            // A valve whose conditions produce an `output` acts like a sensor — it must stay
            // responsive so the pin reacts (e.g. drops to 0) the moment the source state changes.
            // Such valves skip the idle backoff and evaluate every tick.
            if (conditionsEvaluator != null && conditionsEvaluator.HasAnyOutput)
            {
                TryPull();
                return;
            }

            // Idle backoff (transfer-only valves): after repeated unproductive attempts, run the
            // heavier pull less often (stride grows 1→8); snap back to full rate on any move.
            int stride = 1 + System.Math.Min(noWorkStreak, 7);
            if (++tickSkip < stride) return;
            tickSkip = 0;

            int status = TryPull();
            if (status == 0) noWorkStreak = 0;                                   // moved → full rate
            else if (status == 1) noWorkStreak = System.Math.Min(noWorkStreak + 1, 64); // blocked → back off
            // status == 2 (waiting for our arbitration turn): keep the current rate so two facing
            // valves keep alternating without lag.
        }

        /// <summary>
        /// One evaluation pass with the action rail closed, run every tick so the Output pin keeps
        /// reporting the current state. A valve that cannot see anything to report on says 0
        /// rather than being left alone: a pin that is merely not written is how it used to freeze
        /// on a stale value.
        /// </summary>
        private void EvaluateOutputs()
        {
            using var regexDiagnostics = RegexDiagnostics.Begin(Api, Pos, "HoseValve");
            if (conditionsEvaluator == null || !conditionsEvaluator.HasAnyOutput) { SetOutput(0); return; }

            LinkNetworkMod linkMod = Api.ModLoader.GetModSystem<LinkNetworkMod>();
            if (linkMod == null) { SetOutput(0); return; }

            List<LinkSource> sources = linkMod.GetOtherEndpoints(Api.World, new NodePos(Pos, HOSE));
            if (sources.Count == 0) { SetOutput(0); return; }

            bool discard = GetSideFace() == BlockFacing.DOWN;
            IInventory hostInv = null;
            BlockPos hostPos;

            if (discard)
            {
                hostPos = Pos.AddCopy(GetOrientationFace());
            }
            else
            {
                hostInv = GetHostInventory(out hostPos);
                if (hostInv == null) { SetOutput(0); return; }
            }

            // Whichever source the rotation is on, so `in source` means the same thing here as it
            // would during a real pull.
            int index = sources.FindIndex(s => s.Endpoint == currentSource);
            NodePos far = sources[index < 0 ? 0 : index].Endpoint;

            var transfer = new HoseLiquidTransfer(Api, hostInv, hostPos, far, conditionsEvaluator, discard);
            HoseLiquidTransfer.Result result = transfer.TryMove(0m, actionsBlocked: true);
            if (result.OutputComputed) SetOutput(result.Output);
        }

        /// <summary>
        /// One pull attempt. The valve may have several hoses on its anchor; it round-robins over
        /// the connected sources, staying on one for as long as that source keeps delivering and
        /// moving on to the next as soon as it does not.
        /// </summary>
        /// <returns>0 = moved, 1 = blocked (nothing to do), 2 = waiting for our arbitration turn.</returns>
        private int TryPull()
        {
            LinkNetworkMod linkMod = Api.ModLoader.GetModSystem<LinkNetworkMod>();
            if (linkMod == null) return 1;

            NodePos myAnchor = new NodePos(Pos, HOSE);

            // A sorting paper turns the valve round: its host is the source and the junctions on
            // its line are the targets. Decided before the endpoints are looked for, because a bus
            // need not end in one.
            if (conditionsEvaluator.IsSorting) return TrySort(linkMod, myAnchor);

            List<LinkSource> sources = linkMod.GetOtherEndpoints(Api.World, myAnchor);
            if (sources.Count == 0) return 1;

            // Placement decides the mode; this is a property of the valve, not of the line, so it
            // is resolved once for the whole rotation:
            //  - floor (side=down)      → drain (výlevka): pull + pour out, no host inventory;
            //  - wall/ceiling + host    → transfer into the host;
            //  - wall/ceiling + no host → idle.
            bool discard = GetSideFace() == BlockFacing.DOWN;
            IInventory hostInv = null;
            BlockPos hostPos;
            if (discard)
            {
                hostPos = Pos.AddCopy(GetOrientationFace()); // drain pours into the block it faces
            }
            else
            {
                hostInv = GetHostInventory(out hostPos);
                if (hostInv == null) return 1; // no host → idle
            }

            // Resume where the cursor left off. It is stored as the far anchor rather than an
            // index, because the source list is rebuilt every tick and its length may change.
            int start = sources.FindIndex(s => s.Endpoint == currentSource);
            if (start < 0) start = 0;

            bool waiting = false;

            // At most one full rotation per tick: with four dry sources and one full one, the full
            // one must still be found within the same tick, or throughput would collapse.
            for (int i = 0; i < sources.Count; i++)
            {
                LinkSource candidate = sources[(start + i) % sources.Count];
                int status = TryPullFrom(linkMod, myAnchor, candidate, hostInv, hostPos, discard);

                if (status == 0)
                {
                    currentSource = candidate.Endpoint; // keep draining this source while it delivers
                    return 0;
                }

                if (status == 2) waiting = true; // the far valve holds the turn; try another source
            }

            // Nothing anywhere. Park the cursor on the next source so the next tick starts there
            // and one stuck line cannot pin the rotation.
            currentSource = sources[(start + 1) % sources.Count].Endpoint;
            return waiting ? 2 : 1;
        }

        /// <summary>
        /// One pull attempt from a single source (the far endpoint of one hose line).
        /// </summary>
        /// <returns>0 = moved, 1 = nothing to pull here, 2 = waiting for our arbitration turn.</returns>
        private int TryPullFrom(LinkNetworkMod linkMod, NodePos myAnchor, LinkSource source, IInventory hostInv, BlockPos hostPos, bool discard)
        {
            NodePos far = source.Endpoint;

            // Contention only exists when the far end is ALSO an active valve; then the two
            // valves must take turns (arbitration), otherwise they fight and stall.
            bool contested = IsFarActiveValve(far);
            if (contested && !linkMod.IsOnTurn(myAnchor, far)) return 2;

            // On a gated paper (`when`) the open section flows like 15: no credit to count down.
            bool free = unlimited || conditionsEvaluator.IsGated;
            decimal litres = free ? maxLitresPerTick : System.Math.Min((decimal)remaining, maxLitresPerTick);
            // Buffer model B: the remaining Input buffer is a hard cap on litres this move (an
            // `amount M` block never moves more than what's left). Unlimited → no cap.
            decimal bufferCap = free ? decimal.MaxValue : remaining;

            var transfer = new HoseLiquidTransfer(Api, hostInv, hostPos, far, conditionsEvaluator, discard, bufferCap);
            HoseLiquidTransfer.Result result = transfer.TryMove(litres);

            if (result.OutputComputed) SetOutput(result.Output);

            bool moved = result.Transfer.Success;

            // Drain mode: publish the poured liquid + a pulse so clients render spout particles.
            if (moved && discard && result.DrainedLiquid != null)
            {
                drainLiquid = result.DrainedLiquid;
                drainPulse++;
                MarkDirty();
            }

            if (moved && !free)
            {
                remaining -= result.Transfer.CreditCost;
                if (remaining < 0) remaining = 0;
                MarkDirty();
            }

            // Occasional water splash while transporting (mirrors the chute's random sound). The
            // hose wobbles in sync with this audible pulse (see flowPulse → client TriggerWobble).
            if (result.Transfer.MovedAmount > 0 && Api.World.Rand.NextDouble() < 0.2)
            {
                Api.World.PlaySoundAt(waterSound, Pos, 0.0, range: 8f, volume: 0.5f);
                flowFar = source.FirstHop; // only this segment should wobble
                flowPulse++;
                MarkDirty();
            }

            // Alternation: pass the turn to the other valve when we can't move (source empty /
            // target full) or we finished our batch. Two facing valves then drain each other
            // in turns instead of both pulling at once.
            if (contested)
            {
                bool finishedBatch = !free && remaining <= 0;
                if (!moved || finishedBatch) linkMod.PassToken(myAnchor, far);
            }

            return moved ? 0 : 1;
        }

        /// <summary>Is the far endpoint another valve that currently has Input (i.e. contends for the line)?</summary>
        private bool IsFarActiveValve(NodePos far)
        {
            return Api.World.BlockAccessor.GetBlockEntity(far.blockPos) is BlockEntityHoseValve v && v.HasInput;
        }

        #region Sorting bus (head)

        /// <summary>
        /// The head of a sorting bus. The liquid in its host is offered to the junctions on its
        /// line, in line order, and the first that takes some ends the tick. Every junction's paper
        /// runs as if that junction were a valve pulling from this host; the head's own sort blocks
        /// only gate which liquid is offered. A drain has no host and sorts nothing.
        /// </summary>
        /// <returns>0 = moved, 1 = nothing moved anywhere.</returns>
        private int TrySort(LinkNetworkMod linkMod, NodePos myAnchor)
        {
            if (GetSideFace() == BlockFacing.DOWN) return 1;

            IInventory own = GetHostInventory(out BlockPos ownPos);
            if (own == null) return 1;

            List<LinkStop> stops = linkMod.GetJunctions(Api.World, myAnchor);
            if (stops.Count == 0) return 1;

            bool free = unlimited || conditionsEvaluator.IsGated;
            decimal litres = free ? maxLitresPerTick : System.Math.Min(remaining, maxLitresPerTick);
            if (litres <= 0) return 1;
            decimal bufferCap = free ? decimal.MaxValue : remaining;

            System.Func<ItemStack, bool> offered = stack =>
                conditionsEvaluator.SortAccepts(stack, ConditionContext.Build(Api, stack, own, ownPos));

            List<ISortStop> attempts = new List<ISortStop>(stops.Count);
            foreach (LinkStop stop in stops) attempts.Add(new JunctionStop(this, stop, own, ownPos, offered, litres, bufferCap));

            int taken = SortBus.Dispatch(attempts, out TransferOperationResult result);
            if (taken < 0) return 1;

            if (!free)
            {
                remaining -= result.CreditCost;
                if (remaining < 0) remaining = 0;
                MarkDirty();
            }

            if (result.MovedAmount > 0 && Api.World.Rand.NextDouble() < 0.2)
            {
                Api.World.PlaySoundAt(waterSound, Pos, 0.0, range: 8f, volume: 0.5f);
                flowFar = stops[taken].FirstHop;
                flowPulse++;
                MarkDirty();
            }

            return 0;
        }

        /// <summary>One junction as the head tries it: resolved once per tick, moved at most once.</summary>
        private sealed class JunctionStop : ISortStop
        {
            private readonly BlockEntityHoseValve head;
            private readonly IInventory ownInv;
            private readonly BlockPos ownPos;
            private readonly System.Func<ItemStack, bool> offered;
            private readonly decimal litres;
            private readonly decimal bufferCap;
            private readonly ILinkJunctionHost junction;
            private readonly IInventory hostInv;
            private readonly BlockPos hostPos;

            public JunctionStop(BlockEntityHoseValve head, LinkStop stop, IInventory ownInv, BlockPos ownPos, System.Func<ItemStack, bool> offered, decimal litres, decimal bufferCap)
            {
                this.head = head;
                this.ownInv = ownInv;
                this.ownPos = ownPos;
                this.offered = offered;
                this.litres = litres;
                this.bufferCap = bufferCap;

                IBlockAccessor ba = head.Api.World.BlockAccessor;
                junction = ba.GetBlockEntity(stop.Pos) as ILinkJunctionHost;

                BlockPos mountPos = (ba.GetBlock(stop.Pos) as ILinkJunction)?.GetCargoPos(head.Api.World, stop.Pos);
                hostInv = mountPos == null ? null : HoseLiquidTransfer.HostInventoryAt(head.Api, mountPos, stop.Pos, out hostPos);
            }

            public bool Ready => junction != null && junction.HasPaper && hostInv != null;

            public TransferOperationResult TryMove()
            {
                var transfer = new HoseLiquidTransfer(head.Api, hostInv, hostPos, ownInv, ownPos, junction.Conditions, bufferCap)
                {
                    SourceFilter = offered,
                };
                return transfer.TryMove(litres).Transfer;
            }
        }

        #endregion

        /// <summary>Face the valve is mounted on (its `side` variant); the host block sits there.</summary>
        private BlockFacing GetSideFace()
        {
            string side = Block?.Variant?["side"];
            BlockFacing f = side != null ? BlockFacing.FromCode(side) : null;
            return f ?? BlockFacing.DOWN;
        }

        /// <summary>Face the valve points to (its `orientation` variant); the drain pours there.</summary>
        private BlockFacing GetOrientationFace()
        {
            string o = Block?.Variant?["orientation"];
            BlockFacing f = o != null ? BlockFacing.FromCode(o) : null;
            return f ?? BlockFacing.NORTH;
        }

        /// <summary>
        /// This valve's host block = the block it is mounted on, i.e. the neighbour in the
        /// `side` direction. That block's inventory is where the valve deposits liquid.
        /// </summary>
        private IInventory GetHostInventory(out BlockPos hostPos)
        {
            return HoseLiquidTransfer.HostInventoryAt(Api, Pos.AddCopy(GetSideFace()), Pos, out hostPos);
        }

        #region Drain (výlevka) particles — client-side

        /// <summary>
        /// World position of the spout mouth. The mouth is authored in shape (0..16) coords in the
        /// local frame (orientation=north, spout on the north face); here it is rotated onto the
        /// valve's current facing so the droplets leave the visible spout. Configurable per model
        /// via the block attribute <c>drainSpout</c> {x,y,z}.
        /// </summary>
        private Vec3d GetDrainMouthWorldPos()
        {
            float mx = 8f, my = 5f, mz = 0f;
            var cfg = Block?.Attributes?["drainSpout"];
            if (cfg != null && cfg.Exists)
            {
                mx = cfg["x"].AsFloat(mx);
                my = cfg["y"].AsFloat(my);
                mz = cfg["z"].AsFloat(mz);
            }

            double lx = mx / 16.0, ly = my / 16.0, lz = mz / 16.0;
            double dx = lx - 0.5, dz = lz - 0.5; // horizontal offset from block centre

            // Rotate the local offset so that local north (−Z) maps onto the current facing.
            BlockFacing f = GetOrientationFace();
            double ox, oz;
            if (f == BlockFacing.EAST) { ox = -dz; oz = dx; }
            else if (f == BlockFacing.SOUTH) { ox = -dx; oz = -dz; }
            else if (f == BlockFacing.WEST) { ox = dz; oz = -dx; }
            else { ox = dx; oz = dz; } // NORTH (and any non-horizontal fallback)

            return new Vec3d(Pos.X + 0.5 + ox, Pos.Y + ly, Pos.Z + 0.5 + oz);
        }

        private void ClientDrainTick(float dt)
        {
            if (Api is not ICoreClientAPI) return;

            // Wobble the hose in sync with the flow sound.
            if (flowPulse != lastClientFlowPulse)
            {
                lastClientFlowPulse = flowPulse;
                Api.ModLoader.GetModSystem<LinkNetworkMod>()?.Renderer?.TriggerWobble(new NodePos(Pos, HOSE), flowFar);
            }

            if (drainPulse != lastClientPulse)
            {
                lastClientPulse = drainPulse;
                lastDrainMs = Api.World.ElapsedMilliseconds;
            }

            // Keep a smooth stream for a short window after each drain pulse (~one server tick).
            if (drainLiquid != null && Api.World.ElapsedMilliseconds - lastDrainMs < 300)
            {
                SpawnDrainMouthParticles(drainLiquid);
            }
        }

        private void SpawnDrainMouthParticles(ItemStack liquid)
        {
            if (Api is not ICoreClientAPI capi || liquid?.Collectible == null) return;

            int color = liquid.Collectible.GetRandomColor(capi, liquid);
            Vec3d mouth = GetDrainMouthWorldPos();

            SimpleParticleProperties p = new SimpleParticleProperties(
                1, 2,
                color,
                new Vec3d(mouth.X - 0.02, mouth.Y - 0.02, mouth.Z - 0.02),
                new Vec3d(mouth.X + 0.02, mouth.Y + 0.02, mouth.Z + 0.02),
                new Vec3f(-0.12f, -0.35f, -0.12f),  // min velocity: mostly downward, some spread
                new Vec3f(0.12f, -0.15f, 0.12f),    // max velocity
                1.4f,   // life length — long enough to reach the ground
                0.25f,  // gravity — accelerates the fall
                0.20f, 0.44f, // min/max size (2× larger — the droplets were too tiny)
                EnumParticleModel.Cube);
            p.WithTerrainCollision = true;

            capi.World.SpawnParticles(p);
        }

        #endregion

        #region Signals

        public void OnValueChanged(NodePos pos, byte value)
        {
            if (pos.index == INPUT) ProcessInput(value);
            // Output (index 1) is a source — its value is not driven by an incoming signal but by paper conditions.
        }

        private void ProcessInput(byte value)
        {
            if (signalState == value) return;

            // A gated paper (`when`): the pin picks sections; no batch, no continuous mode.
            conditionsEvaluator.GateInput = value;
            if (conditionsEvaluator.IsGated)
            {
                signalState = value;
                MarkDirty();
                return;
            }

            if (value >= 1 && value <= 7)
            {
                remaining += 1 << (value - 1);
            }

            if (value == UNLIMITED_TRANSFER)
            {
                unlimited = true;
            }
            else if (signalState == UNLIMITED_TRANSFER && value != UNLIMITED_TRANSFER)
            {
                unlimited = false;
            }

            signalState = value;
            MarkDirty();
        }

        /// <summary>Sets the valve's Output anchor (a side effect of paper conditions, see spec §6/§7).</summary>
        public void SetOutput(byte value)
        {
            if (outputState == value) return;
            outputState = value;
            MarkDirty();
        }

        private void OnSignalNetworkTick()
        {
            BEBehaviorSignalConnector beb = GetBehavior<BEBehaviorSignalConnector>();
            if (beb == null) return;
            if (lastPushedOutput == outputState) return;

            ISignalNode node = beb.GetNodeAt(new NodePos(this.Pos, OUTPUT));
            if (node == null) return;

            signalMod.netManager.UpdateSource(node, outputState);
            lastPushedOutput = outputState;
            MarkDirty();
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();
            signalMod?.DisposeSignalTickListener(OnSignalNetworkTick);
        }

        public override void OnBlockUnloaded()
        {
            base.OnBlockUnloaded();
            signalMod?.DisposeSignalTickListener(OnSignalNetworkTick);
        }

        #endregion

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            ConditionsText = tree.GetString("conditionsText", null);
            unlimited = tree.GetBool("unlimited", false);
            remaining = LiquidCredit.Read(tree);
            signalState = (byte)tree.GetInt("signalState", 0);
            conditionsEvaluator.GateInput = signalState;
            outputState = (byte)tree.GetInt("outputState", 0);
            drainPulse = tree.GetInt("drainPulse", 0);
            flowPulse = tree.GetInt("flowPulse", 0);

            // Far anchor of the flowing segment, stored as an offset from Pos so no BlockPos has to
            // be rebuilt from absolute coordinates. Index < 0 means "none".
            int flowFarIndex = tree.GetInt("flowFarIndex", -1);
            flowFar = flowFarIndex < 0 || Pos == null
                ? null
                : new NodePos(Pos.AddCopy(tree.GetInt("flowFarDX", 0), tree.GetInt("flowFarDY", 0), tree.GetInt("flowFarDZ", 0)), flowFarIndex);
            drainLiquid = tree.GetItemstack("drainLiquid");
            drainLiquid?.ResolveBlockOrItem(worldForResolving);
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetString("conditionsText", ConditionsText);
            tree.SetBool("unlimited", unlimited);
            LiquidCredit.Write(tree, remaining);
            tree.SetInt("signalState", signalState);
            tree.SetInt("outputState", outputState);
            tree.SetInt("drainPulse", drainPulse);
            tree.SetInt("flowPulse", flowPulse);

            tree.SetInt("flowFarIndex", flowFar == null ? -1 : flowFar.index);
            if (flowFar != null && Pos != null)
            {
                tree.SetInt("flowFarDX", flowFar.blockPos.X - Pos.X);
                tree.SetInt("flowFarDY", flowFar.blockPos.Y - Pos.Y);
                tree.SetInt("flowFarDZ", flowFar.blockPos.Z - Pos.Z);
            }
            if (drainLiquid != null) tree.SetItemstack("drainLiquid", drainLiquid);
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            var selection = forPlayer?.CurrentBlockSelection;
            if (selection?.SelectionBoxIndex < SignalInputsCount)
            {
                base.GetBlockInfo(forPlayer, dsc);
                return;
            }

            base.GetBlockInfo(forPlayer, dsc);

            // Show the Input buffer only when targeting the valve body.
            if (conditionsEvaluator.IsGated) dsc.AppendLine(Lang.Get(conditionsEvaluator.GateOpen ? "signalslink:managedchute-info-gate-open" : "signalslink:managedchute-info-gate-closed", signalState));
            else if (unlimited) dsc.AppendLine(Lang.Get("signalslink:managedchute-info-unlimited"));
            else if (remaining > 0) dsc.AppendLine(Lang.Get("signalslink:managedchute-info-remaining", remaining));
        }

        /// <summary>Wrench (sneak) clears the pending buffer and stops continuous mode.</summary>
        public void ClearBuffer()
        {
            if (remaining == 0 && !unlimited) return;
            remaining = 0;
            unlimited = false;
            MarkDirty();
        }
    }
}
