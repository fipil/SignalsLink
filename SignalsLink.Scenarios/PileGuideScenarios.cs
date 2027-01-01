using Atlas.XUnit;
using SignalsLink.src.signals.link;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Kapacity hromádek")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class PileGuideScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    // One of each material in the eight prose guides, using both suggested routes.
    [AtlasTheory(DisplayName = "Kapacity hromádek · Kapacita na zemi a ve skladu")]
    [InlineData("plank-oak", 48)]
    [InlineData("stick", 42)]
    [InlineData("agedfirewood", 32)]
    [InlineData("bamboostakes", 50)]
    [InlineData("rawbrick-fire", 24)]
    [InlineData("burnedbrick-fire", 24)]
    [InlineData("refractorybrick-fired-tier1", 24)]
    [InlineData("stonebrick-granite", 24)]
    [InlineData("claytile-fired-plain-fire", 64)]
    [InlineData("shingle-burned-fire", 192)]
    [InlineData("thatch", 18)]
    [InlineData("bracket-heavy-iron", 15)]
    [InlineData("rod-copper", 32)]
    [InlineData("metalplate-copper", 16)]
    [InlineData("flaxfibers", 30)]
    [InlineData("flaxtwine", 17)]
    [InlineData("cloth-plain", 18)]
    [InlineData("leather-normal-plain", 16)]
    [InlineData("sail", 8)]
    [InlineData("sail-large-oak", 5)]
    [InlineData("stone-granite", 64)]
    [InlineData("coralchunk-blue", 64)]
    [InlineData("peatbrick", 32)]
    [InlineData("bone", 50)]
    [InlineData("fat", 24)]
    [InlineData("honeycomb", 8)]
    [InlineData("plantdebris-leafy", 2)]
    [InlineData("cattailtops", 30)]
    [InlineData("papyrustops", 30)]
    public async Task Store(string code, int capacity)
    {
        await Line("game:" + code + "\ntarget ground", to: null);
        Seed(Start, 0, code);
        var dock = P(4, 0, 4);
        Ground(dock);
        Put(dock, "signalslink:manageddock-oak");
        var tile = dock.NorthCopy();
        Put(tile.DownCopy(), "signalslink:yardtileplank-oak");
        Put(tile.NorthCopy().DownCopy(), "signalslink:yardtileplank-oak");
        await World.Ticks(4);
        Apply(dock, "load yard\n\n*");
        Seed(dock, 0, code);
        await Drive(Pipe);
        await Drive(dock);
        await World.Until(() => Total(Start) == 0 && Total(dock) == 0, 100);
        foreach (var pos in new[] { End, tile })
        {
            var pile = World.BlockEntityAt<BlockEntityGroundStorage>(pos);
            Assert.Equal(code, pile.Inventory[0].Itemstack.Collectible.Code.Path);
            Assert.Equal(capacity, pile.Capacity);
        }
    }
}
