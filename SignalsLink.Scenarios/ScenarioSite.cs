using System.Runtime.CompilerServices;
using Vintagestory.API.Config;
using signals.src;
using signals.src.hangingwires;
using signals.src.signalNetwork;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.paperConditions;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

// Each row gets its own 12 x 12 site and its own circuits. Atlas runs rows sequentially.
// Tests changing global time, player state or saves must request a fresh world.
public abstract class ScenarioSite(ITestOutputHelper log) : HandbookScenario(log)
{
    private sealed class Sites { public int Next; }
    private static readonly ConditionalWeakTable<ICoreServerAPI, Sites> Servers = new();
    private BlockPos origin;
    protected BlockPos P(int x, int y = 0, int z = 0)
    {
        if (origin == null)
        {
            int n = Servers.GetOrCreateValue(World.Api).Next++;
            var spawn = World.Spawn;
            // Keep the entire fixture in one column even after idle neighbouring chunks unload.
            int size = GlobalConstants.ChunkSize;
            World.Api.WorldManager.LoadChunkColumn(spawn.X / size, spawn.Z / size, true);
            origin = spawn.AddCopy(3 + n % 2 * 12 - spawn.X % size, 3 + n / 4 * 8,
                3 + n / 2 % 2 * 12 - spawn.Z % size);
        }
        return origin.AddCopy(x, y, z);
    }

    protected IWorldAccessor Game => World.Api.World;
    protected IBlockAccessor Map => Game.BlockAccessor;
    protected BlockPos Input => P(0, 0, 3);
    protected BlockPos Start => P(2);
    protected BlockPos Pipe => P(3);
    protected BlockPos End => P(4);
    protected BlockPos Terminal => P(6, 0, 3);

    protected string Read(string id, bool partial = false)
    {
        var e = Example.All[id.Contains('/') ? id : id + "/1"];
        e.Record(Log, partial ? "PROBE" : "HANDBOOK");
        return e.Text;
    }

    protected ItemStack Stack(string code, int count = 1)
    {
        var loc = new AssetLocation(code.Contains(':') ? code : "game:" + code);
        if (Game.GetItem(loc) is Item item) return new ItemStack(item, count);
        var block = Game.GetBlock(loc);
        Assert.True(block != null && block.Id != 0, $"Unknown asset {loc}");
        return new ItemStack(block, count);
    }

    protected void Put(BlockPos pos, string code, string type = null)
    {
        var stack = Stack(code);
        if (type != null) stack.Attributes.SetString("type", type);
        Map.SetBlock(stack.Block.Id, pos, stack);
    }

    protected void Ground(BlockPos pos) => Put(pos.DownCopy(), "rock-granite");
    protected void Chest(BlockPos pos) => Put(pos, "chest-east", "normal-generic");
    protected IInventory Inv(BlockPos pos) => Assert.IsAssignableFrom<IBlockEntityContainer>(Map.GetBlockEntity(pos)).Inventory;
    protected void Seed(BlockPos pos, int slot, string code, int count = 1) => Seed(pos, slot, Stack(code, count));
    protected void Seed(BlockPos pos, int slot, ItemStack stack)
    {
        var target = Inv(pos)[slot];
        target.Itemstack = stack;
        target.MarkDirty();
    }

    protected int Total(BlockPos pos, string code = null) =>
        Inv(pos).Where(s => !s.Empty && (code == null || s.Itemstack.Collectible.Code.Path == code)).Sum(s => s.StackSize);

    protected void Apply(BlockPos pos, string text)
    {
        var host = Assert.IsAssignableFrom<IPaperConditionsHost>(Map.GetBlockEntity(pos));
        var errors = BlockBehaviorPaperConditions.FindErrors(text, host);
        Assert.True(errors.Count == 0, text + " " + string.Join(", ", errors.Select(e => e.Reason)));
        host.ConditionsText = text;
    }

    protected void Wire(BlockPos a, int pin, BlockPos b, int input = 0) =>
        Assert.True(World.Api.ModLoader.GetModSystem<HangingWiresMod>().TryToAddConnection(
            new WireConnection(new NodePos(a, pin), new NodePos(b, input))), $"Wire {a}/{pin} to {b}/{input}");
    protected void Link(BlockPos a, int pin, BlockPos b, int other, byte kind) =>
        Assert.Equal(LinkNetworkMod.AddResult.Added, World.Api.ModLoader.GetModSystem<LinkNetworkMod>()
            .TryToAddConnection(new LinkConnection(new NodePos(a, pin), new NodePos(b, other), kind)));
    protected int Signal(BlockPos pos, int pin = 0) => World.Api.ModLoader.GetModSystem<SignalNetworkMod>()
        .GetDeviceAt(pos)?.GetNodeAt(new NodePos(pos, pin))?.value ?? -1;

    protected void PowerSource()
    {
        Ground(Input);
        Put(Input, "signals:blocksource-north-down");
    }

    protected async Task Drive(BlockPos pos, int value = 15, int pin = 0)
    {
        var r = P(1, 0, 2);
        if (value != 15)
        {
            Ground(r);
            Put(r, $"signals:blockresistor-{15 - value}-north-down");
        }
        await World.Ticks(4);
        if (value == 15) Wire(Input, 0, pos, pin);
        else { Wire(Input, 0, r); Wire(r, 1, pos, pin); }
        await World.Until(() => Signal(pos, pin) == value, 90);
    }

    protected async Task Monitor(BlockPos pos, int pin)
    {
        Ground(Terminal);
        Put(Terminal, "signals:connection-down");
        await World.Ticks(4);
        Wire(pos, pin, Terminal);
    }

    protected async Task Line(string text, string from = "chest", string to = "chest", bool monitor = false)
    {
        PowerSource();
        foreach (var (pos, code) in new[] { (Start, from), (End, to) })
        {
            Ground(pos);
            if (code == "chest") Chest(pos);
            else if (code != null) Put(pos, code, code == "crate" ? "normal-generic" : null);
        }
        Put(Pipe, "signalslink:managedchute-north-west");
        await World.Ticks(5);
        Apply(Pipe, text);
        if (monitor) await Monitor(Pipe, 3);
    }
}
