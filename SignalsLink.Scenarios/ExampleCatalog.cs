using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SignalsLink.src.signals.handbook;
using SignalsLink.src.signals.paperConditions;
using Vintagestory.API.Common;
using Xunit;
using Xunit.Abstractions;

namespace SignalsLink.Scenarios;

internal record Example(string Page, string Section, int Number, string Text, string Digest)
{
    public string Id => $"{Section}/{Number}";

    public void Record(ITestOutputHelper log, string level)
    {
        log.WriteLine($"{level} {Page} {Section} {Number} {Digest}");
        log.WriteLine(Text);
    }

    private static IEnumerable<Example> Read()
    {
        var root = Path.GetDirectoryName(typeof(Example).Assembly.Location);
        foreach (var file in Directory.GetFiles(Path.Combine(root, "handbook"), "*.json").Order())
            foreach (var (key, page) in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)))
            {
                if (!page.Contains("<sl-code")) continue;
                var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(page)));
                var seen = new Dictionary<string, int>();
                foreach (var example in Walk(VtmlParser.Tokenize(null, page), "")) yield return example;
                if (seen.Values.Sum() != page.Split("<sl-code").Length - 1)
                    throw new InvalidDataException($"Some examples in {key} were lost in VTML parsing.");

                IEnumerable<Example> Walk(IEnumerable<VtmlToken> tokens, string section)
                {
                    foreach (var tag in tokens.OfType<VtmlTagToken>())
                    {
                        if (tag.Name == "sl-code")
                        {
                            var number = seen[section] = seen.GetValueOrDefault(section) + 1;
                            yield return new Example(key, section, number,
                                CodeBlockComponent.PlainText(CodeBlockComponent.ExtractLines(tag)), digest);
                        }
                        else
                        {
                            foreach (var nested in Walk(tag.ChildElements,
                                tag.Name == "sl-fold" ? FoldComponent.GetSectionId(tag) : section)) yield return nested;
                        }
                    }
                }
            }
    }

    public static readonly Dictionary<string, Example> All = Read().ToDictionary(x => x.Id);
}

// Keep syntax and behavior separate. A green parser test must never imply a working device.
[Trait("Oblast", "Syntaxe pergamenů")]
[Trait("Typ", "Syntaxe")]
[Trait("Profil", "Základ")]
public class ExampleSyntaxTests(ITestOutputHelper log)
{
    public static IEnumerable<object[]> Examples() =>
        Example.All.Keys.Order().Select(id => new object[] { id });

    [Theory(DisplayName = "Syntaxe pergamenů · Kopírování a načtení pergamenu")]
    [MemberData(nameof(Examples))]
    public void CopiedPaperParses(string id)
    {
        var example = Example.All[id];
        example.Record(log, "SYNTAX");
        Assert.NotEmpty(example.Section);
        Assert.DoesNotContain("<strong>", example.Text);
        var errors = new List<PaperConditionError>();
        var paper = PaperConditionsParser.Parse(example.Text, errors);
        Assert.True(errors.Count == 0, string.Join(", ", errors.Select(e => $"{e.Line}: {e.Reason}")));
        Assert.NotEmpty(paper.Blocks);
    }
}
