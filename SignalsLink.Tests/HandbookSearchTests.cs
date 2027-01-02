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
        var standalone = Read(guide);
        var full = Read(guide, true);
        foreach (var name in new[] { "SignalsLink.YTT", "SignalsLink.EP", "Signals Machines", "Signals Tubes" })
        {
            Assert.DoesNotContain(standalone, section => section.Text.Contains(name));
            Assert.Contains(full, section => section.Text.Contains(name));
        }
    }

    [Theory]
    [InlineData("SignalsLink", "signalslink:usageinfo-paperconditions-text", "game:firewood", "paper-first")]
    [InlineData("SignalsLink", "signalslink:block-handbooktext-manageddock", "severní halda", "dock-partner")]
    [InlineData("SignalsLink", "signalslink:block-handbooktext-hosejunction", "keep 5", "hosejunction-example")]
    [InlineData("SignalsLink", "signalslink:block-handbooktext-chunkanchor", "zásobníku", "anchor-sleep")]
    [InlineData("SignalsLink", "signalslink:block-handbooktext-igniter", "firepitReady", "igniter-firepit")]
    [InlineData("SignalsTubes", "signalstubes:usageinfo-signalstubes-text", "mřížku", "tubes-first")]
    [InlineData("SignalsTubes", "signalstubes:block-handbooktext-tubecopier", "source 2", "copier-auto")]
    [InlineData("SignalsMachines", "signalsmachines:block-handbooktext-craftingmachine", "source 10", "machine-transfer")]
    [InlineData("SignalsMachines", "signalsmachines:block-handbooktext-craftingmachine", "označené A", "machine-controller")]
    [InlineData("SignalsLink.YTT", "signalslinkytt:usageinfo-signalslinkytt-text", "boxcar", "train-cargo")]
    [InlineData("SignalsLink.YTT", "signalslinkytt:block-handbooktext-signalman", "when 2", "signalman-unload")]
    [InlineData("SignalsLink.YTT", "signalslinkytt:item-handbooktext-traintaxiticket", "přivolání", "ticket-summon")]
    [InlineData("SignalsLink.EP", "signalslinkep:block-handbooktext-epmeter", "přebytku", "ep-balance")]
    [InlineData("SignalsLink.EP", "signalslinkep:usageinfo-signalslinkep-text", "útlumem 11", "ep-charge")]
    [InlineData("SignalsLink.EP", "signalslinkep:usageinfo-signalslinkep-text", "hamr kovadliny", "ep-first")]
    [InlineData("SignalsTubes", "signalstubes:block-handbooktext-imprinter", "zamknout kopírování", "imprint-locks")]
    [InlineData("SignalsTubes", "signalstubes:block-handbooktext-imprinter", "skrýt schéma", "imprint-locks")]
    [InlineData("SignalsTubes", "signalstubes:block-handbooktext-imprinter", "dvojklikem", "imprint-view")]
    [InlineData("SignalsMachines", "signalsmachines:block-handbooktext-craftingmachine", "pinu 7 na vstup A", "machine-controller")]
    [InlineData("SignalsLink", "signalslink:handbooktext-vanilla-bucket", "liquidLitres 10", "bucket-take")]
    [InlineData("SignalsLink", "signalslink:handbooktext-vanilla-boiler", "target firepit", "boiler-fuel")]
    [InlineData("SignalsLink", "signalslink:handbooktext-vanilla-condenser", "source 2", "condenser-drain")]
    [InlineData("SignalsLink", "signalslink:block-handbooktext-yardtile", "uhlí koks", "yard-goods")]
    [InlineData("SignalsLink", "signalslink:block-handbooktext-managedchute", "hromadu uhlí", "chute-piles")]
    public void ExamplesAreIndexedUnderTheirOwnSection(string mod, string key, string query, string id)
    {
        var hits = Search(Read(Czech(mod)[key], true), HandbookIndexDialog.Norm(query).Split(' '));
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
        var diagram = Assert.Single(Tags(content, "sl-wiring"));
        Assert.Equal(new[] { "Zdroj", "1. Měď", "2. Cín", "3. Zbytek", "Truhla", "Truhla", "Truhla", "Truhla" }, diagram.Attributes["labels"].Split('|'));
        var papers = Tags(content, "sl-code").Select(t => CodeBlockComponent.PlainText(CodeBlockComponent.ExtractLines(t)));
        Assert.Equal(new[] { "sort", "game:ingot-copper", "game:ingot-tin", "*" }, papers);
    }

    [Fact]
    public void LiquidSortingDiagramMatchesTheThreeBarrels()
    {
        var page = Czech("SignalsLink")["signalslink:block-handbooktext-hosejunction"];
        var example = Tags(VtmlParser.Tokenize(null, page), "sl-fold").Single(t => t.Attributes["id"] == "hosejunction-example");
        var content = VtmlParser.Tokenize(null, FoldComponent.ToVtml(example));
        var diagram = Assert.Single(Tags(content, "sl-wiring"));
        Assert.Equal(3, diagram.Attributes["blocks"].Split('|').Count(b => b == "game:barrel"));
        Assert.Equal(new[] { "Zdroj", "1. Rezerva", "2. Přebytek", "Sud", "Sud", "Sud" }, diagram.Attributes["labels"].Split('|'));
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
    public void BarrelInstructionsProvideSeparatePapersForChuteAndValve()
    {
        var page = Czech("SignalsLink")["signalslink:handbooktext-vanilla-barrel"];
        var items = Tags(VtmlParser.Tokenize(null, page), "sl-fold")
            .Single(t => FoldComponent.GetSectionId(t) == "barrel-items");
        var papers = Tags(VtmlParser.Tokenize(null, FoldComponent.ToVtml(items)), "sl-code")
            .Select(t => CodeBlockComponent.PlainText(CodeBlockComponent.ExtractLines(t))).ToArray();
        Assert.Equal(2, papers.Length);
        Assert.Contains("target 1", papers[0]);
        Assert.DoesNotContain("water", papers[0]);
        Assert.Contains("inventoryAny game:log-placed-*", papers[1]);
        Assert.Empty(BlockBehaviorPaperConditions.FindErrors(papers[0], new src.signals.managedchute.BEManagedChute()));
        Assert.Empty(BlockBehaviorPaperConditions.FindErrors(papers[1], new src.signals.hose.BlockEntityHoseValve()));
    }

    [Fact]
    public void VanillaPatchesAndCzechPagesMatch()
    {
        const string prefix = "signalslink:handbooktext-vanilla-";
        var path = Path.Combine(AppContext.BaseDirectory, "../../../..", "SignalsLink", "assets",
            "signalslink", "patches", "vanilla_handbook.json");
        using var patches = JsonDocument.Parse(File.ReadAllText(path));
        var keys = new HashSet<string>();
        var targets = new HashSet<(string, string)>();
        foreach (var patch in patches.RootElement.EnumerateArray())
        {
            Assert.True(targets.Add((patch.GetProperty("file").GetString(), patch.GetProperty("path").GetString())));
            var value = patch.GetProperty("value");
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("handbook", out var book)) value = book;
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("extraSections", out var sections)) value = sections;
            if (value.ValueKind == JsonValueKind.Array) value = value[0];
            keys.Add(value.GetProperty("text").GetString());
        }
        Assert.Equal(Czech("SignalsLink").Keys.Where(k => k.StartsWith(prefix)).Order(), keys.Order());
    }

    [Fact]
    public void BucketFiltersWorkOnSeparatePapers()
    {
        var page = Czech("SignalsLink")["signalslink:handbooktext-vanilla-bucket"];
        var take = Tags(VtmlParser.Tokenize(null, page), "sl-fold")
            .Single(t => FoldComponent.GetSectionId(t) == "bucket-take");
        var papers = Tags(VtmlParser.Tokenize(null, FoldComponent.ToVtml(take)), "sl-code")
            .Select(t => CodeBlockComponent.PlainText(CodeBlockComponent.ExtractLines(t))).ToArray();
        Assert.Equal(4, papers.Length);
        Assert.Contains("liquidContainerEmpty", papers[0]);
        Assert.Contains("liquidContainerFilled", papers[1]);
        Assert.Contains("liquidLitres>=10", papers[2]);
        Assert.Contains("liquidCode=game:waterportion", papers[3]);
        foreach (var paper in papers)
        {
            Assert.Empty(BlockBehaviorPaperConditions.FindErrors(paper, new src.signals.managedchute.BEManagedChute()));
            Assert.Empty(BlockBehaviorPaperConditions.FindErrors(paper, new src.signals.sleeve.BlockEntitySleeveDamper()));
        }
    }

    [Fact]
    public void VanillaBlockExamplesKeepTheirEmphasisAndCopyAsPaper()
    {
        const string prefix = "signalslink:handbooktext-vanilla-";
        int count = 0;
        foreach (var (key, page) in Czech("SignalsLink").Where(p => p.Key.StartsWith(prefix)))
        {
            var folds = VtmlParser.Tokenize(null, page).OfType<VtmlTagToken>().Where(t => t.Name == "sl-fold");
            var examples = folds.SelectMany(t => Tags(VtmlParser.Tokenize(null, FoldComponent.ToVtml(t)), "sl-code"));
            foreach (var example in examples)
            {
                var lines = CodeBlockComponent.ExtractLines(example);
                Assert.Contains(lines, line => line.Bold);
                var text = CodeBlockComponent.PlainText(lines);
                Assert.DoesNotContain("<strong>", text);
                Assert.NotEmpty(PaperConditionsParser.Parse(text).Blocks);
                IPaperConditionsHost host = key[prefix.Length..] switch
                {
                    "firewood" or "boat" => new src.signals.manageddock.BEManagedDock(),
                    var pile when pile.StartsWith("piles-") && text.StartsWith("load yard") => new src.signals.manageddock.BEManagedDock(),
                    "coke" or "cokeoven" => new src.signals.sleeve.BlockEntitySleeveDamper(),
                    "condenser" => new src.signals.hose.BlockEntityHoseValve(),
                    "barrel" or "bucket" when text.Contains("game:water-*") => new src.signals.hose.BlockEntityHoseValve(),
                    _ => new src.signals.managedchute.BEManagedChute()
                };
                var errors = BlockBehaviorPaperConditions.FindErrors(text, host);
                Assert.True(errors.Count == 0, key + "\n" + text + "\n" + string.Join(", ", errors.Select(e => e.Reason)));
                count++;
            }
        }
        Assert.Equal(76, count);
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
    public void StandaloneTubesHidesLinkOnlyExamples()
    {
        var page = Czech("SignalsTubes")["signalstubes:block-handbooktext-tubecopier"];
        var standalone = Read(page).Single(t => t.Path.LastOrDefault() == "copier-auto");
        Assert.Contains("Start", standalone.Text);
        Assert.DoesNotContain("target 2", standalone.Text);
    }

    [Theory]
    [InlineData("SignalsLink.YTT", 2, 9, "ytt-wiring")]
    [InlineData("SignalsLink.EP", 2, 0, "ep-wiring")]
    [InlineData("SignalsTubes", 1, 2, "st-wiring")]
    [InlineData("SignalsMachines", 3, 6, "st-wiring")]
    public void CircuitDiagramsAndTransferPapersSurviveFoldRendering(string mod, int diagrams, int papers, string wiringTag)
    {
        var contents = Czech(mod).Values.Where(t => t.Contains("<sl-fold"))
            .SelectMany(t => Tags(VtmlParser.Tokenize(null, t), "sl-fold"))
            .SelectMany(t => VtmlParser.Tokenize(null, FoldComponent.ToVtml(t))).ToArray();
        var wiring = Tags(contents, wiringTag).ToArray();
        Assert.Equal(diagrams, wiring.Length);
        foreach (var tag in wiring)
        {
            var labels = tag.Attributes["labels"].Split('|');
            Assert.All(labels, label => Assert.NotEmpty(label));
            Assert.Equal(labels.Length, tag.Attributes["tips"].Split('|').Length);
            var positions = tag.Attributes["points"].Split('|');
            Assert.Equal(labels.Length, positions.Distinct().Count());
            var wires = tag.Attributes["wires"].Split('|');
            Assert.Equal(wires.Length, tag.Attributes["values"].Split('|').Length);
            var connected = new HashSet<int>();
            foreach (var route in wires)
            {
                var ends = route.Split(',');
                Assert.NotEqual(ends[0], ends[1]);
                foreach (var endpoint in ends.Take(2))
                {
                    var i = int.Parse(endpoint);
                    Assert.InRange(i, 0, labels.Length - 1);
                    connected.Add(i);
                }
            }
            Assert.Equal(labels.Length, connected.Count);
            var blocks = tag.Attributes["blocks"].Split('|');
            Assert.Equal(labels.Length, blocks.Length);
            Assert.All(blocks, code => Assert.Contains(":", code));
            Assert.DoesNotContain("signals:blocksource", blocks);
            if (blocks.Contains("game:anvil-iron"))
            {
                Assert.Contains("signals:blocksource-north-down", blocks);
                Assert.Contains("electricalprogressivebasics:emotor-tier1-stator", blocks);
            }
        }
        var examples = Tags(contents, "sl-code").ToArray();
        Assert.Equal(papers, examples.Length);
        foreach (var example in examples)
        {
            var lines = CodeBlockComponent.ExtractLines(example);
            Assert.Contains(lines, line => line.Bold);
            var text = CodeBlockComponent.PlainText(lines);
            if (mod == "SignalsLink.YTT")
            {
                Assert.Empty(BlockBehaviorPaperConditions.FindErrors(text, new src.signals.manageddock.BEManagedDock()));
                var finder = new YTT.src.train.TrainCargoHolderFinder();
                var sections = PaperConditionsParser.Parse(text).Sections;
                Assert.NotEmpty(sections);
                foreach (var section in sections)
                {
                    var train = Assert.Single(new[] { section.SourceTokens, section.TargetTokens },
                        tokens => tokens.FirstOrDefault() == finder.Keyword);
                    Assert.True(finder.TryParseHeader(train.Skip(1).ToArray(), null, out _), text);
                }
            }
            else
                Assert.Empty(BlockBehaviorPaperConditions.FindErrors(text, new src.signals.managedchute.BEManagedChute()));
            Assert.NotEmpty(PaperConditionsParser.Parse(text).Blocks);
        }
    }

    [Theory]
    [InlineData("SignalsLink")]
    [InlineData("SignalsLink.YTT")]
    [InlineData("SignalsLink.EP")]
    [InlineData("SignalsMachines")]
    [InlineData("SignalsTubes")]
    public void CzechExamplesHaveVisibleLabels(string mod)
    {
        foreach (var (key, page) in Czech(mod))
        {
            if (!page.Contains("<sl-example") && !page.Contains("<sl-code")) continue;
            Check(VtmlParser.Tokenize(null, page), key);
            Assert.Contains(Read(page, true), section => section.Text.Contains("Příklad"));
        }

        static void Check(IEnumerable<VtmlToken> tokens, string key)
        {
            bool labelled = false;
            foreach (var tag in tokens.OfType<VtmlTagToken>())
            {
                if (tag.Name == "sl-example")
                {
                    Assert.Equal("Příklad", Assert.IsType<VtmlTextToken>(Assert.Single(tag.ChildElements)).Text);
                    labelled = true;
                }
                else if (tag.Name == "sl-code")
                {
                    Assert.True(labelled, key);
                    labelled = false;
                }
                else if (tag.Name is "sl-fold" or "sl-if")
                {
                    Check(tag.ChildElements, key);
                    labelled = false;
                }
            }
        }
    }

    [Fact]
    public void AllCzechSectionIdsAreUniqueAndParsedByTheGame()
    {
        var ids = new HashSet<string>();
        foreach (var mod in new[] { "SignalsLink", "SignalsLink.YTT", "SignalsLink.EP", "SignalsMachines", "SignalsTubes" })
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
