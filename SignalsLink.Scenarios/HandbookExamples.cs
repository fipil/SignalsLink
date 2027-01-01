using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Atlas.XUnit;
using SignalsLink.src.signals.handbook;
using Vintagestory.API.Common;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

public abstract class HandbookScenario(ITestOutputHelper log) : AtlasScenarioBase
{
    protected ITestOutputHelper Log => log;

    // One-based numbers follow the visible order within a section. A missing number requires a single example.
    protected string Paper(string page, string section, int? number = null)
    {
        var path = Path.Combine(Path.GetDirectoryName(typeof(HandbookScenario).Assembly.Location),
            "mods/signalslink/assets/signalslink/lang/cs.json");
        var text = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))[page];
        var fold = Tags(VtmlParser.Tokenize(null, text))
            .Single(tag => tag.Name == "sl-fold" && FoldComponent.GetSectionId(tag) == section);
        var codes = Tags(fold.ChildElements, skipFolds: true).Where(tag => tag.Name == "sl-code");
        var code = number.HasValue ? codes.ElementAt(number.Value - 1) : codes.Single();
        var paper = CodeBlockComponent.PlainText(CodeBlockComponent.ExtractLines(code));
        // Record only the selected paper. The report pairs this with the actual TRX outcome.
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        log.WriteLine($"HANDBOOK {page} {section} {number ?? 1} {hash}");
        log.WriteLine(paper);
        return paper;
    }

    private static IEnumerable<VtmlTagToken> Tags(IEnumerable<VtmlToken> tokens, bool skipFolds = false)
    {
        foreach (var tag in tokens.OfType<VtmlTagToken>())
        {
            if (skipFolds && tag.Name == "sl-fold") continue;
            yield return tag;
            foreach (var child in Tags(tag.ChildElements, skipFolds)) yield return child;
        }
    }
}
