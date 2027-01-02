using Atlas.XUnit;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Lis na ovoce")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class PressScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    [AtlasTheory(DisplayName = "Lis na ovoce · Lisování ovoce a odběr výlisků")]
    [InlineData("press-release")]
    [InlineData("auto-mash")]
    [InlineData("paper-output/5")]
    public async Task Juice(string release)
    {
        string fill = release == "auto-mash" ? Read("paper-output/4") : Read("press-fill") + "\n\n" + Read("press-squeeze");
        await Line(fill + "\n\n" + Read("paper-state/3"), to: null);
        Ground(End.DownCopy());
        Put(End.DownCopy(), "fruitpress-ns");
        Put(End, "fruitpresstop-ns");
        var press = FruitPressAccess.TopAt(Map, End);
        press.BucketSlot.Itemstack = Stack("woodbucket");
        var outlet = P(5);
        Chest(P(6));
        Put(outlet, "signalslink:managedchute-north-west");
        await Monitor(Pipe, 3);
        Apply(outlet, Read(release));
        await Drive(outlet);
        Seed(Start, 0, "fruit-blueberry", 16);
        await Drive(Pipe);
        await World.Until(() => !press.MashSlot.Empty, 110);
        await World.Until(() => FruitPressMash.IsPressing(press) && Signal(Terminal) == 1, 180);
        Assert.True(FruitPressMash.LitresLeft(press.MashSlot.Itemstack) > 0);
        Assert.Equal(0, Total(P(6)));
        for (int i = 0; i < 20 && Total(P(6)) == 0; i++)
        {
            await World.Ticks(25);
            World.Calendar.Add(.5f);
            Log.WriteLine($"left {FruitPressMash.LitresLeft(press.MashSlot.Itemstack)} mash {press.MashSlot.Itemstack?.Collectible.Code} take {FruitPressMash.CanTake(press)} active {press.CompressAnimActive} can release {press.CanUnscrew}");
        }
        Assert.True(Total(P(6)) > 0);
        Assert.False(FruitPressMash.IsPressing(press));
        Assert.True(press.MashSlot.Empty);
        Assert.StartsWith("pressedmash-", Inv(P(6))[0].Itemstack.Collectible.Code.Path);
        var bucket = press.BucketSlot.Itemstack;
        Assert.True(((BlockLiquidContainerBase)bucket.Block).GetContent(bucket).StackSize > 0);
        await World.Until(() => Signal(Terminal) == 0, 120);
    }

    [AtlasScenario(DisplayName = "Lis na ovoce · Čekání na plnou dávku")]
    public async Task WaitForFullPress()
    {
        await Line(Read("press-full"), to: null);
        Ground(End.DownCopy());
        Put(End.DownCopy(), "fruitpress-ns");
        Put(End, "fruitpresstop-ns");
        var press = FruitPressAccess.TopAt(Map, End);
        press.BucketSlot.Itemstack = Stack("woodbucket");
        Seed(Start, 0, "fruit-blueberry", 16);
        await Drive(Pipe);
        await World.Until(() => Total(Start) == 0, 150);
        await World.Ticks(60);
        Assert.Equal(5d, FruitPressMash.LitresLeft(press.MashSlot.Itemstack));
        Assert.False(FruitPressMash.IsPressing(press));
        Seed(Start, 0, "fruit-blueberry", 16);
        await World.Until(() => FruitPressMash.IsPressing(press), 180);
        Assert.Equal(0, Total(Start));
    }

    [AtlasScenario(DisplayName = "Lis na ovoce · Výměna vědra pod lisem")]
    public async Task Buckets()
    {
        await Line(Read("press-bucket"), to: "fruitpress-ns");
        Put(End.UpCopy(), "fruitpresstop-ns");
        var press = FruitPressAccess.At(Map, End);
        Seed(Start, 0, "woodbucket");
        await Drive(Pipe);
        await World.Until(() => !press.BucketSlot.Empty, 100);
        var bucket = press.BucketSlot.Itemstack;
        var container = (BlockLiquidContainerBase)bucket.Block;
        container.SetContent(bucket, Stack("waterportion", 999));
        Chest(P(6));
        Put(P(5), "signalslink:managedchute-north-west");
        await World.Ticks(4);
        Apply(P(5), Read("press-bucket/2"));
        await Drive(P(5));
        await World.Ticks(45);
        Assert.Equal(0, Total(P(6)));
        container.SetContent(bucket, Stack("waterportion", 1000));
        press.BucketSlot.MarkDirty();
        await World.Until(() => Total(P(6)) == 1, 120);
        Assert.Equal(1000, container.GetContent(Inv(P(6))[0].Itemstack).StackSize);
    }
}







