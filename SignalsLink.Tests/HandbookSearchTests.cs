using SignalsLink.src.signals.paperConditions;
using System.Text.Json;
using SignalsLink.src.signals.handbook;
using Vintagestory.API.Common;
using static SignalsLink.src.signals.handbook.HandbookSearch;

namespace SignalsLink.Tests;

public class HandbookSearchTests
{
    static List<Section> Read(string source, bool enabled = false) =>
        Parse("barrel", "Sud", VtmlParser.Tokenize(null, source), _ => enabled);

    static Dictionary<string, string> Czech(string mod)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../..", mod, "assets",
            mod.ToLowerInvariant().Replace(".", ""), "lang", "cs.json");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(53.9, 0)]
    [InlineData(54, -1)]
    [InlineData(58, 1)]
    [InlineData(136, -1)]
    public void ClickUsesRenderedRowAndExcludesGaps(double y, int expected)
    {
        Assert.Equal(expected, ResultListElement.RowAt([(0, 54), (58, 136)], y));
    }

    [Fact]
    public void BarrelHeadingOpensBothLevelsWithoutMatchingTheIntroduction()
    {
        var sections = Read(Czech("SignalsLink")["signalslink:handbooktext-vanilla-barrel"]);
        var hit = Search(sections, ["sud", "zapecetit"]).MaxBy(h => h.Score);
        Assert.Equal(new[] { "barrel", "barrel-seal" }, hit.Section.Path);
        Assert.Equal(-1, hit.Position);
        Assert.Contains("Jak sud zapečetit", hit.Section.Title);
        var page = Search(sections, ["sud"]).MaxBy(h => h.Score);
        Assert.Empty(page.Section.Path);
        Assert.DoesNotContain(Search(sections, ["sud"]), h => h.Section.Path.Length == 1);
    }

    [Fact]
    public void CodeRemainsSearchableAcrossLineBreaks()
    {
        var sections = Read(Czech("SignalsLink")["signalslink:handbooktext-vanilla-barrel"]);
        var hit = Assert.Single(Search(sections, ["zapecetit", "50+"]));
        Assert.Equal("barrel-seal", hit.Section.Path.Last());
        Assert.Contains("50+", hit.Snippet());
        Assert.Equal(Compact("game:water-*").Length, Locate(hit, Compact("game:water-* 50+ do seal")));
    }

    [Fact]
    public void IgnoresHiddenTextAndDoesNotCombineSiblingSections()
    {
        const string text = """<sl-fold title="A">one<sl-if mod="x"> two</sl-if></sl-fold><sl-fold title="B">three</sl-fold>""";
        Assert.Empty(Search(Read(text), ["one", "two"]));
        Assert.Empty(Search(Read(text, true), ["one", "three"]));
        Assert.Single(Search(Read(text, true), ["one", "two"]));
    }

    [Fact]
    public void MatchesClosestWordsWithFormattingAndExtraVanillaText()
    {
        var hit = Assert.Single(Search(Read("voda v sudu, potom <strong>voda</strong> teče"), ["voda", "tece"]));
        Assert.Equal("voda teče", hit.Section.Text[hit.Position..]);
        string prefix = Compact("Voda. Voda v sudu, potom ");
        Assert.Equal(prefix.Length, Locate(hit, prefix + Compact("voda teče")));
    }

    [Fact]
    public void MainGuideOnlyOffersInstalledAddons()
    {
        var guide = Czech("SignalsLink")["signalslink:usageinfo-signalslink-text"];
        var standalone = Assert.Single(Read(guide));
        var full = Assert.Single(Read(guide, true));
        foreach (var name in new[] { "SignalsLink.YTT", "SignalsLink.EP", "Signals Machines", "Signals Tubes" })
        {
            Assert.DoesNotContain(name, standalone.Text);
            Assert.Contains(name, full.Text);
        }
    }

    [Theory]
    [InlineData("SignalsLink", "signalslink:usageinfo-paperconditions-text", "game:firewood", "paper-first")]
    [InlineData("SignalsLink", "signalslink:block-handbooktext-manageddock", "severní halda", "dock-partner")]
    [InlineData("SignalsLink", "signalslink:block-handbooktext-hosejunction", "keep 5", "hosejunction-example")]
    [InlineData("SignalsLink", "signalslink:block-handbooktext-chunkanchor", "zásobníku", "anchor-sleep")]
    [InlineData("SignalsLink", "signalslink:block-handbooktext-igniter", "firepitReady", "igniter-firepit")]
    [InlineData("SignalsLink.YTT", "signalslinkytt:usageinfo-signalslinkytt-text", "boxcar", "train-cargo")]
    public void ExamplesAreIndexedUnderTheirOwnSection(string mod, string key, string query, string id)
    {
        var hits = Search(Read(Czech(mod)[key]), HandbookIndexDialog.Norm(query).Split(' '));
        Assert.Contains(hits, hit => hit.Section.Path.LastOrDefault() == id);
    }

    static IEnumerable<VtmlTagToken> Tags(IEnumerable<VtmlToken> tokens, string name)
    {
        foreach (var tag in tokens.OfType<VtmlTagToken>())
        {
            if (tag.Name == name) yield return tag;
            foreach (var nested in Tags(tag.ChildElements, name)) yield return nested;
        }
    }

    [Fact]
    public void BoldIsVisualOnlyAndParagraphBreaksSurviveCopy()
    {
        var tokens = VtmlParser.Tokenize(null,
            "<sl-code> game:ingot-*<br> <strong>temperature&gt;1100</strong><br> <br> *<br> amount 4-</sl-code>");
        var lines = CodeBlockComponent.ExtractLines(Assert.Single(Tags(tokens, "sl-code")));
        Assert.Equal(new[] { false, true, false, false, false }, lines.Select(line => line.Bold));
        Assert.Equal("game:ingot-*\ntemperature>1100\n\n*\namount 4-", CodeBlockComponent.PlainText(lines));
    }

    static VtmlToken[] PaperTopic(string id)
    {
        var page = Czech("SignalsLink")["signalslink:usageinfo-paperconditions-text"];
        var topic = Tags(VtmlParser.Tokenize(null, page), "sl-fold").Single(t => t.Attributes["id"] == id);
        return VtmlParser.Tokenize(null, FoldComponent.ToVtml(topic)).ToArray();
    }

    [Fact]
    public void SortingGuideLinksBothJunctions()
    {
        var links = Tags(PaperTopic("paper-sort"), "a").Select(t => t.Attributes["href"]).ToArray();
        Assert.Contains("handbook://block-signalslink:sleevejunction-north-down", links);
        Assert.Contains("handbook://block-signalslink:hosejunction-north-down", links);
    }

    [Fact]
    public void DiagramLabelsMatchTheCopiedPaper()
    {
        var example = Assert.Single(Tags(PaperTopic("paper-structure"), "sl-code"));
        var lines = CodeBlockComponent.ExtractLines(example);
        var captions = CodeBlockComponent.DiagramCaptions(example, lines);
        var paper = PaperConditionsParser.Parse(CodeBlockComponent.PlainText(lines));
        Assert.Equal(new[] { 2, 1 }, paper.Sections.Select(section => section.Blocks.Count));
        Assert.Equal(new[] {
            "Sekce 1 · hlavička", "prázdný řádek", "Blok 1 · podmínka", "podmínka", "příkaz",
            "prázdný řádek", "Blok 2 · podmínka", "příkaz", "prázdný řádek",
            "Sekce 2 · hlavička", "prázdný řádek", "Blok 1 · podmínka", "příkaz"
        }, captions);
    }

    [Fact]
    public void SortingDiagramHasOnePaperPerChestInRouteOrder()
    {
        var page = Czech("SignalsLink")["signalslink:block-handbooktext-sleevejunction"];
        var example = Tags(VtmlParser.Tokenize(null, page), "sl-fold").Single(t => t.Attributes["id"] == "junction-example");
        var content = VtmlParser.Tokenize(null, FoldComponent.ToVtml(example));
        var diagram = Assert.Single(Tags(content, "sl-sort"));
        Assert.Equal(new[] { "Zdroj", "1. Měď", "2. Cín", "3. Zbytek" }, diagram.Attributes["labels"].Split('|'));
        var papers = Tags(content, "sl-code").Select(t => CodeBlockComponent.PlainText(CodeBlockComponent.ExtractLines(t)));
        Assert.Equal(new[] { "sort", "game:ingot-copper", "game:ingot-tin", "*" }, papers);
    }

    [Fact]
    public void LiquidSortingDiagramMatchesTheThreeBarrels()
    {
        var page = Czech("SignalsLink")["signalslink:block-handbooktext-hosejunction"];
        var example = Tags(VtmlParser.Tokenize(null, page), "sl-fold").Single(t => t.Attributes["id"] == "hosejunction-example");
        var content = VtmlParser.Tokenize(null, FoldComponent.ToVtml(example));
        var diagram = Assert.Single(Tags(content, "sl-sort"));
        Assert.Equal("true", diagram.Attributes["liquid"]);
        Assert.Equal(new[] { "Zdroj", "1. Rezerva", "2. Přebytek" }, diagram.Attributes["labels"].Split('|'));
        var papers = Tags(content, "sl-code").Select(t => CodeBlockComponent.PlainText(CodeBlockComponent.ExtractLines(t)));
        Assert.Equal(new[] { "game:water-*\nsort", "game:water-*\nkeep 5", "game:water-*" }, papers);
    }

    [Theory]
    [InlineData("managedchute")]
    [InlineData("sleevedamper")]
    [InlineData("sleevejunction")]
    [InlineData("refractorydamper")]
    [InlineData("hosevalve")]
    [InlineData("hosejunction")]
    [InlineData("yardtile")]
    [InlineData("yardsign")]
    [InlineData("manageddock")]
    [InlineData("chunkanchor")]
    [InlineData("igniter")]
    public void DeviceExamplesCanBeCopiedOntoPaper(string block)
    {
        var page = Czech("SignalsLink")["signalslink:block-handbooktext-" + block];
        var examples = Tags(VtmlParser.Tokenize(null, page), "sl-fold")
            .SelectMany(t => Tags(VtmlParser.Tokenize(null, FoldComponent.ToVtml(t)), "sl-code")).ToArray();
        Assert.NotEmpty(examples);
        foreach (var example in examples)
        {
            var lines = CodeBlockComponent.ExtractLines(example);
            Assert.Contains(lines, line => line.Bold);
            string text = CodeBlockComponent.PlainText(lines);
            var paper = PaperConditionsParser.Parse(text);
            // The page can describe a paper placed on another device (e.g. the chute feeding an anchor).
            IPaperConditionsHost host = block switch
            {
                "manageddock" or "yardtile" or "yardsign" => new src.signals.manageddock.BEManagedDock(),
                "hosejunction" or "sleevejunction" when !paper.Blocks.Any(b => b.Directives.Sort) => new src.signals.link.BELinkJunction(),
                "hosevalve" or "hosejunction" => new src.signals.hose.BlockEntityHoseValve(),
                "sleevedamper" or "refractorydamper" or "sleevejunction" => new src.signals.sleeve.BlockEntitySleeveDamper(),
                _ => new src.signals.managedchute.BEManagedChute()
            };
            var errors = BlockBehaviorPaperConditions.FindErrors(text, host);
            Assert.True(!errors.Any(), text + "\n" + string.Join(", ", errors.Select(e => e.Reason)));
            Assert.NotEmpty(paper.Blocks);
        }
    }

    [Fact]
    public void EveryPaperTopicHasHighlightedExamplesThatParseAfterCopy()
    {
        var page = Czech("SignalsLink")["signalslink:usageinfo-paperconditions-text"];
        var topics = Tags(VtmlParser.Tokenize(null, page), "sl-fold").ToArray();
        Assert.NotEmpty(topics);
        foreach (var topic in topics)
        {
            // The game reparses a fold when the player opens it.
            var content = VtmlParser.Tokenize(null, FoldComponent.ToVtml(topic));
            var examples = Tags(content, "sl-code").ToArray();
            Assert.NotEmpty(examples);
            foreach (var example in examples)
            {
                var lines = CodeBlockComponent.ExtractLines(example);
                Assert.Contains(lines, line => line.Bold);
                string paper = CodeBlockComponent.PlainText(lines);
                var errors = new List<PaperConditionError>();
                var compiled = PaperConditionsParser.Parse(paper, errors);
                Assert.True(errors.Count == 0, paper + "\n" + string.Join(", ", errors.Select(e => $"{e.Line}: {e.Reason}")));
                Assert.True(compiled.Blocks.Count > 0, paper);
            }
        }
    }

    [Fact]
    public void AllCzechSectionIdsAreUniqueAndParsedByTheGame()
    {
        var ids = new HashSet<string>();
        foreach (var mod in new[] { "SignalsLink", "SignalsLink.YTT", "SignalsMachines" })
        foreach (string text in Czech(mod).Values.Where(t => t.Contains("<sl-fold")))
        {
            var sections = Read(text, true);
            Assert.Equal(text.Split("<sl-fold").Length, sections.Count);
            foreach (var section in sections.Where(s => s.Path.Length > 0))
            {
                string id = section.Path.Last();
                Assert.Matches("^[a-z0-9-]+$", id);
                Assert.True(ids.Add(id), id);
            }
        }
        Assert.NotEmpty(ids);
    }
}
