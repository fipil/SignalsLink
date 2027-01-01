using Atlas.XUnit;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

[Trait("Oblast", "Kuchyně a potraviny")]
[Trait("Typ", "Atlas")]
[Trait("Profil", "Základ")]
public class KitchenScenarios(ITestOutputHelper log) : ScenarioSite(log)
{
    private ItemStack Bucket(int portions, string code = "waterportion")
    {
        var bucket = Stack("woodbucket");
        if (portions > 0) ((BlockLiquidContainerBase)bucket.Block).SetContent(bucket, Stack(code, portions));
        return bucket;
    }

    [AtlasTheory(DisplayName = "Kuchyně a potraviny · Výběr vědra podle objemu kapaliny")]
    [InlineData("bucket-take/1", 1, 0)]
    [InlineData("bucket-take/2", 0, 1)]
    [InlineData("bucket-take/3", 999, 1000)]
    [InlineData("bucket-take/4", 499, 500)]
    [InlineData("paper-food/3", 50, 0)]
    [InlineData("paper-food/4", 499, 500)]
    public async Task WholeBuckets(string id, int reject, int accept)
    {
        await Line(Read(id));
        Seed(Start, 0, Bucket(reject));
        Seed(Start, 1, Bucket(accept));
        if (accept == 500) Seed(Start, 2, Bucket(500, "saltwaterportion"));
        await Drive(Pipe);
        await World.Ticks(60);
        Assert.Equal(1, Total(End, "woodbucket"));
        Assert.True(Inv(Start)[1].Empty);
        Assert.False(Inv(Start)[0].Empty);
        if (accept == 500) Assert.False(Inv(Start)[2].Empty);
        var moved = Inv(End)[0].Itemstack;
        Assert.Equal(accept, ((BlockLiquidContainerBase)moved.Block).GetContent(moved)?.StackSize ?? 0);
    }

    [AtlasTheory(DisplayName = "Kuchyně a potraviny · Výběr potravin podle čerstvosti")]
    [InlineData("paper-food/1", 12)]
    [InlineData("paper-food/2", -1)]
    [InlineData("auto-vessel", 12)]
    public async Task Perishable(string id, int hours)
    {
        await Line(Read(id), from: id == "auto-vessel" ? "storagevessel-blue-fired" : "chest");
        var carrot = Stack("vegetable-carrot");
        var state = carrot.Collectible.UpdateAndGetTransitionStates(Game, new DummySlot(carrot))
            .First(s => s.Props.Type == EnumTransitionType.Perish);
        carrot.Collectible.SetTransitionState(carrot, EnumTransitionType.Perish, state.FreshHoursLeft - hours);
        Seed(Start, 0, "vegetable-carrot", 3);
        Seed(Start, 1, carrot);
        await Drive(Pipe);
        await World.Ticks(50);
        Assert.Equal(1, Total(End, "vegetable-carrot"));
        Assert.Equal(3, Inv(Start)[0].StackSize);
    }

    private ItemStack Food(string code, string recipe, int servings)
    {
        var vessel = Stack(code);
        var meal = Assert.IsAssignableFrom<IBlockMealContainer>(vessel.Block);
        meal.SetContents(recipe, vessel, new[] { Stack("vegetable-carrot"), Stack("vegetable-turnip") }, servings);
        return vessel;
    }

    [AtlasTheory(DisplayName = "Kuchyně a potraviny · Dávkování polévky")]
    [InlineData("auto-bowl")]
    [InlineData("pot-filter")]
    [InlineData("paper-special/1")]
    [InlineData("pot-serve")]
    public async Task Soup(string id)
    {
        await Line(Read(id));
        int servings = id == "pot-serve" ? 4 : 1;
        bool filtered = id == "pot-filter" || id == "paper-special/1";
        if (filtered) Seed(Start, 0, Food("claypot-blue-cooked", "stew", 2));
        Seed(Start, 1, Food("claypot-blue-cooked", "soup", servings));
        Seed(End, 0, servings == 4 ? "crock-blue-fired" : "bowl-blue-fired");
        await Drive(Pipe);
        await World.Ticks(60);
        var filled = Inv(End)[0].Itemstack;
        var meal = Assert.IsAssignableFrom<IBlockMealContainer>(filled.Block);
        Assert.Equal("soup", meal.GetRecipeCode(Game, filled));
        Assert.Equal(servings, meal.GetQuantityServings(Game, filled));
        Assert.Equal("claypot-blue-fired", Inv(Start)[1].Itemstack.Collectible.Code.Path);
        if (filtered) Assert.Equal(2, Inv(Start)[0].Itemstack.Attributes.GetDecimal("quantityServings"));
    }

    [AtlasTheory(DisplayName = "Kuchyně a potraviny · Uzavírání nádob")]
    [InlineData("paper-special/2", "beeswax")]
    [InlineData("auto-sealant", "fat-rendered")]
    [InlineData("crock-seal", "beeswax")]
    [InlineData("pot-seal", "fat-rendered")]
    public async Task Seal(string id, string material)
    {
        await Line(Read(id));
        Seed(End, 0, Food("crock-blue-fired", "soup", 3));
        Seed(End, 1, material, 2);
        Seed(End, 2, Food("crock-blue-fired", "soup", 4));
        await Drive(Pipe);
        await World.Ticks(50);
        Assert.True(Inv(End)[2].Itemstack.Attributes.GetBool("sealed"));
        Assert.False(Inv(End)[0].Itemstack.Attributes.GetBool("sealed"));
        Assert.Equal(1, Total(End, material));
    }
}
