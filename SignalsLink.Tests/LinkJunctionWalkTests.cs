using System.Collections.Generic;
using System.Linq;
using signals.src.signalNetwork;
using SignalsLink.src.signals.link;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SignalsLink.Tests;

/// <summary>
/// How the head of a sorting bus finds its junctions: along the line, in the order the line
/// passes them, through couplings and junctions alike, whether or not the line ends in an
/// endpoint. And how an endpoint beyond a junction is still found by a plain damper.
/// </summary>
public class LinkJunctionWalkTests
{
    [Fact]
    public void Junctions_come_in_line_order_and_the_endpoint_is_still_seen_past_them()
    {
        var world = new World();
        world.Endpoint(0); world.Coupling(3); world.Junction(5); world.Junction(10); world.Endpoint(15);
        var mod = Line(world, (0, 0, 3, 0), (3, 1, 5, 0), (5, 1, 10, 0), (10, 1, 15, 0));

        List<LinkStop> stops = mod.GetJunctions(world.Accessor, Port(0));

        Assert.Equal(new[] { 5, 10 }, stops.Select(s => s.Pos.X));
        Assert.All(stops, s => Assert.Equal(Port(3), s.FirstHop));
        Assert.Equal(Port(15), Assert.Single(mod.GetOtherEndpoints(world.Accessor, Port(0))).Endpoint);
    }

    [Fact]
    public void A_bus_needs_no_endpoint_a_dangling_last_segment_keeps_its_junctions()
    {
        var world = new World();
        world.Endpoint(0); world.Junction(5); world.Junction(10);
        var mod = Line(world, (0, 0, 5, 0), (5, 1, 10, 0));

        Assert.Equal(new[] { 5, 10 }, mod.GetJunctions(world.Accessor, Port(0)).Select(s => s.Pos.X));
        Assert.Empty(mod.GetOtherEndpoints(world.Accessor, Port(0)));
    }

    [Fact]
    public void Two_branches_from_the_head_are_walked_one_after_the_other_in_stable_order()
    {
        var world = new World();
        world.Endpoint(0); world.Junction(5); world.Junction(-5); world.Junction(-10);
        var mod = Line(world, (0, 0, 5, 0), (0, 0, -5, 0), (-5, 1, -10, 0));

        Assert.Equal(new[] { -5, -10, 5 }, mod.GetJunctions(world.Accessor, Port(0)).Select(s => s.Pos.X));
    }

    [Fact]
    public void A_line_without_junctions_has_no_stops()
    {
        var world = new World();
        world.Endpoint(0); world.Coupling(5); world.Endpoint(10);
        var mod = Line(world, (0, 0, 5, 0), (5, 1, 10, 0));

        Assert.Empty(mod.GetJunctions(world.Accessor, Port(0)));
    }

    [Fact]
    public void Cached_route_tracks_connections_and_missing_or_replaced_blocks()
    {
        var world = new World();
        world.Endpoint(0);
        world.Junction(2);
        var mod = Line(world, (0, 0, 1, 0), (1, 1, 2, 0));
        var route = new SortRoute();
        IReadOnlyList<LinkStop> Read() => route.Resolve(mod, world.Accessor, Port(0));
        Assert.Empty(Read());
        world.Junction(1);
        var both = Read();
        Assert.Equal(2, both.Count);
        Assert.Same(both, Read());
        world.Coupling(1);
        Assert.Equal(2, Assert.Single(Read()).Pos.X);
        Assert.True(mod.TryToRemoveConnection(Port(1, 1), Port(2)));
        Assert.Empty(Read());
    }

    [Fact]
    public void Hundred_stops_check_each_stack_once_and_only_open_the_matching_target()
    {
        var world = new World();
        world.Endpoint(0);
        for (int i = 1; i <= 100; i++)
        {
            world.Junction(i);
            world.Papers[i] = new BELinkJunction();
            world.Papers[i].Conditions.SetConditionsText(i == 100 ? "game:log-*" : "game:stick");
        }
        var mod = Line(world, Enumerable.Range(1, 100).Select(i => (i - 1, i == 1 ? 0 : 1, i, 0)).ToArray());
        var route = new SortRoute();
        var stops = route.Resolve(mod, world.Accessor, Port(0));
        Assert.False(SortRoute.NeedsEmptyPass(world.Accessor.BlockAccessor, stops));
        var head = new SortBusTests.QuietInventory(32);
        var item = new Item { Code = new AssetLocation("game:log-oak") };
        for (int i = 0; i < head.Count; i++) head[i].Itemstack = new ItemStack(item, 10);
        int checks = 0, transfers = 0;
        var offer = new SortOffer(head, stack => { checks++; return true; });
        int taken = SortBus.Dispatch(world.Accessor, stops, offer, (stop, target, paper) =>
        {
            transfers++;
            Assert.Equal(100, target.X);
            Assert.True(offer.Accepts(head[0].Itemstack));
            return SignalsLink.src.signals.managedchute.transporting.TransferOperationResult.ActionOnly;
        }, out _);
        Assert.Equal(99, taken);
        Assert.Equal(32, checks);
        Assert.Equal(1, transfers);
        world.Papers[1].Conditions.SetConditionsText("do seal");
        Assert.True(SortRoute.NeedsEmptyPass(world.Accessor.BlockAccessor, stops));
    }

    // ---------------------------------------------------------------- plumbing

    static NodePos Port(int x, int index = 0) => new(new BlockPos(x, 0, 0), index);

    static LinkNetworkMod Line(World world, params (int fromX, int fromIndex, int toX, int toIndex)[] segments)
    {
        var mod = new LinkNetworkMod();
        foreach (var s in segments)
        {
            mod.data.connections.Add(new LinkConnection(Port(s.fromX, s.fromIndex), Port(s.toX, s.toIndex), LinkKind.Sleeve));
        }
        return mod;
    }

    sealed class World
    {
        public readonly Dictionary<int, BELinkJunction> Papers = new();
        readonly Dictionary<int, Block> blocks = new();
        public readonly IWorldAccessor Accessor;

        public World()
        {
            Accessor = AnchorLifecycleTests.Proxy.Make<IWorldAccessor>((m, a) =>
            {
                if (m.Name == "GetBlockEntity" && a[0] is BlockPos pos)
                    return Papers.GetValueOrDefault(pos.X);
                if (m.Name == "GetBlock" && a.Length == 1 && a[0] is BlockPos p)
                {
                    return blocks.TryGetValue(p.X, out Block b) ? b : new Block();
                }
                return AnchorLifecycleTests.Proxy.Unhandled;
            });
        }

        public void Endpoint(int x) => blocks[x] = new FakeAnchor(1);
        public void Coupling(int x) => blocks[x] = new FakeAnchor(2);
        public void Junction(int x) => blocks[x] = new FakeJunction();
    }

    class FakeAnchor : Block, ILinkAnchor
    {
        readonly int anchors;
        public FakeAnchor(int anchors) { this.anchors = anchors; Code = new AssetLocation("test:anchor"); }
        public byte AcceptedLinkKind => LinkKind.Sleeve;
        public bool AllowsMultipleLinks(NodePos p) => anchors == 1;
        public bool CanAttachLink(IWorldAccessor w, NodePos p, NodePos initial = null) => true;
        public Vec3f GetLinkAnchorPosInBlock(NodePos p) => new(.5f, .5f, .5f);
        public NodePos[] GetLinkAnchors(IWorldAccessor w, BlockPos p) => Enumerable.Range(0, anchors).Select(i => new NodePos(p, i)).ToArray();
        public NodePos GetNodePosForLink(IWorldAccessor w, BlockSelection s, NodePos initial = null) => new(s.Position, 0);
    }

    sealed class FakeJunction : FakeAnchor, ILinkJunction
    {
        public FakeJunction() : base(2) { }
        public BlockPos GetCargoPos(IWorldAccessor world, BlockPos pos) => pos.DownCopy();
    }
}
