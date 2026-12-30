using System.Collections.Generic;
using System.Linq;
using SignalsLink.src.signals.paperConditions;
using Vintagestory.API.Common;

namespace SignalsLink.Tests;

/// <summary>
/// `sort` on paper: what it may stand beside, where it may stand at all, and how the head reads
/// it as a prefilter on what it offers.
/// </summary>
public class SortPaperTests
{
    [Fact]
    public void A_bare_sort_is_a_block_of_its_own_and_marks_the_paper_as_sorting()
    {
        var paper = Eval("sort");

        Assert.True(paper.IsSorting);
        Assert.Single(paper.GetBlocks());
        Assert.Empty(ErrorsIn("sort", new Head()));
    }

    [Fact]
    public void A_bare_sort_offers_everything_and_a_sort_with_conditions_only_what_matches()
    {
        Assert.True(Eval("sort").SortAccepts(TestStacks.Item("game:firewood"), Ctx()));

        var filtered = Eval("sort\ngame:stick");
        Assert.True(filtered.SortAccepts(TestStacks.Item("game:stick"), Ctx()));
        Assert.False(filtered.SortAccepts(TestStacks.Item("game:firewood"), Ctx()));
    }

    [Fact]
    public void A_paper_without_sort_is_not_sorting_and_offers_nothing()
    {
        var plain = Eval("game:firewood");

        Assert.False(plain.IsSorting);
        Assert.False(plain.SortAccepts(TestStacks.Item("game:firewood"), Ctx()));
    }

    [Fact]
    public void Nothing_but_source_conditions_may_stand_beside_sort()
    {
        Assert.Equal("sortalone", Assert.Single(ErrorsIn("sort\namount 8", new Head())).Reason);
        Assert.Equal("sortalone", Assert.Single(ErrorsIn("sort\nkeep 5", new Head())).Reason);
        Assert.Equal("sortalone", Assert.Single(ErrorsIn("sort\ntarget 2", new Head())).Reason);
        Assert.Equal("sortalone", Assert.Single(ErrorsIn("sort\noutput 3", new Head())).Reason);
        Assert.Equal("sortalone", Assert.Single(ErrorsIn("sort\nin target\ngame:firewood", new Head())).Reason);
    }

    [Fact]
    public void Sort_with_something_after_it_is_a_mistake_on_that_line()
    {
        PaperConditionError error = Assert.Single(ErrorsIn("sort everything", new Head()));
        Assert.Equal("sort", error.Reason);
        Assert.Equal(1, error.Line);
    }

    [Fact]
    public void A_plain_block_beside_a_sort_block_is_reported_where_it_stands()
    {
        PaperConditionError error = Assert.Single(ErrorsIn("sort\n\ngame:firewood\namount 4", new Head()));
        Assert.Equal("sortmixed", error.Reason);
        Assert.Equal(3, error.Line);
    }

    [Fact]
    public void Sort_sections_may_be_gated_and_the_gate_picks_the_prefilter()
    {
        var paper = Eval("when 1\n\nsort\ngame:stick\n\nwhen 2\n\nsort\ngame:firewood");
        Assert.Empty(ErrorsIn("when 1\n\nsort\ngame:stick\n\nwhen 2\n\nsort\ngame:firewood", new Head()));
        Assert.True(paper.IsSorting);

        paper.GateInput = 1;
        Assert.True(paper.SortAccepts(TestStacks.Item("game:stick"), Ctx()));
        Assert.False(paper.SortAccepts(TestStacks.Item("game:firewood"), Ctx()));

        paper.GateInput = 2;
        Assert.True(paper.SortAccepts(TestStacks.Item("game:firewood"), Ctx()));

        paper.GateInput = 0;
        Assert.True(paper.IsSorting);
        Assert.False(paper.SortAccepts(TestStacks.Item("game:firewood"), Ctx()));
    }

    [Fact]
    public void Sort_on_a_device_without_a_line_is_reported_once()
    {
        PaperConditionError error = Assert.Single(ErrorsIn("sort\n\nsort\ngame:stick", new Junction()));
        Assert.Equal("sortunsupported", error.Reason);
        Assert.Equal(1, error.Line);
    }

    [Fact]
    public void A_junction_paper_is_an_ordinary_damper_paper()
    {
        Assert.Empty(ErrorsIn("game:firewood\namount 8", new Junction()));
        Assert.Equal("noselector", Assert.Single(ErrorsIn("in target\ngame:firewood 10-", new Junction())).Reason);
    }

    // ---------------------------------------------------------------- plumbing

    static PaperConditionsEvaluator Eval(string text) { var e = new PaperConditionsEvaluator(); e.SetConditionsText(text); return e; }
    static IDictionary<string, object> Ctx() => TestStacks.Ctx();
    static IReadOnlyList<PaperConditionError> ErrorsIn(string text, IPaperConditionsHost host) => BlockBehaviorPaperConditions.FindErrors(text, host);

    /// <summary>A damper or valve: the head of a bus.</summary>
    sealed class Head : IPaperConditionsHost
    {
        public string ConditionsText { get; set; }
        public int SignalInputsCount => 3;
        public bool SupportsGates => true;
        public bool SupportsSorting => true;
    }

    /// <summary>A sleeve junction: picks out of the head's chest, no pins, no line of its own.</summary>
    sealed class Junction : IPaperConditionsHost
    {
        public string ConditionsText { get; set; }
        public int SignalInputsCount => 2;
    }
}
