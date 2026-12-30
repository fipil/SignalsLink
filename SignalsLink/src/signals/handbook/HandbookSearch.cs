using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using static SignalsLink.src.signals.handbook.HandbookIndexDialog;

namespace SignalsLink.src.signals.handbook
{
    internal static class HandbookSearch
    {
        internal record Section(string PageCode, string Title, string[] Path, string Text)
        {
            internal readonly string Heading = Norm(Title);
            readonly (string text, int[] offsets) normalized = Normalize(Text);
            internal string Body => normalized.text;
            internal int[] SourceOffsets => normalized.offsets;

            static (string, int[]) Normalize(string text)
            {
                string body = Norm(text, out var map);
                return (body, map);
            }
        }

        internal record Hit(Section Section, int Score, int Position, string Word)
        {
            internal string Snippet()
            {
                string text = Section.Text;
                int start = Math.Max(0, Position - 45);
                int end = Math.Min(text.Length, Math.Max(0, Position) + 95);
                return (start > 0 ? "…" : "") + text[start..end].Replace('\n', ' ') + (end < text.Length ? "…" : "");
            }
        }

        internal record Row(string Text, CairoFont Font, double X, double Y, double Height);

        internal static string SectionId(VtmlTagToken tag) =>
            tag.Attributes.GetValueOrDefault("id") ?? tag.Attributes.GetValueOrDefault("title") ?? "";

        // Each fold owns only its direct content. A conditional is transparent when enabled.
        internal static List<Section> Parse(string page, string title, VtmlToken[] tokens, System.Func<string, bool> enabled)
        {
            var sections = new List<Section>();
            Visit(tokens, title, []);
            return sections;

            void Visit(IEnumerable<VtmlToken> children, string heading, string[] path)
            {
                var body = new StringBuilder();
                Append(children);
                sections.Add(new(page, heading, path, body.ToString().Trim()));

                void Append(IEnumerable<VtmlToken> nodes)
                {
                    foreach (var node in nodes)
                    {
                        if (node is VtmlTextToken text) body.Append(text.Text);
                        if (node is not VtmlTagToken tag) continue;
                        switch (tag.Name)
                        {
                            case FoldComponent.TagName:
                                Visit(tag.ChildElements, heading + " › " + tag.Attributes.GetValueOrDefault("title"),
                                    [.. path, SectionId(tag)]);
                                body.Append('\n');
                                break;
                            case FoldComponent.IfTagName:
                                if (tag.Attributes.TryGetValue("mod", out var mod) && enabled(mod)) Append(tag.ChildElements);
                                break;
                            case "hk":
                            case "hotkey":
                                // The token contains the binding ID, not visible text.
                                break;
                            case "br":
                                body.Append('\n');
                                break;
                            case CodeBlockComponent.TagName:
                                body.Append('\n');
                                Append(tag.ChildElements);
                                body.Append('\n');
                                break;
                            default:
                                Append(tag.ChildElements);
                                break;
                        }
                    }
                }
            }
        }

        internal static IEnumerable<Hit> Search(IEnumerable<Section> sections, string[] words)
        {
            if (words.Length == 0) yield break;
            foreach (var s in sections)
            {
                var needed = words.Where(w => !s.Heading.Contains(w)).ToArray();
                if (needed.Any(w => !s.Body.Contains(w))) continue;
                // Don't repeat every child when the query matches only an ancestor.
                string leaf = s.Heading.Split(" › ")[^1];
                int local = words.Count(w => leaf.Contains(w));
                if (s.Path.Length > 0 && local == 0 && needed.Length == 0) continue;
                int score = 4 * local + words.Length - needed.Length;
                if (leaf == string.Join(" ", words)) score += 2;
                if (needed.Length == 0)
                {
                    yield return new(s, score, -1, null);
                    continue;
                }

                // Select the tightest group of matching words, even across adjacent VTML tags.
                int best = int.MaxValue, pos = 0;
                string first = null;
                foreach (string w in needed)
                {
                    for (int i = s.Body.IndexOf(w, StringComparison.Ordinal); i >= 0;
                         i = s.Body.IndexOf(w, i + 1, StringComparison.Ordinal))
                    {
                        int span = 0;
                        foreach (string other in needed)
                        {
                            int next = s.Body.IndexOf(other, i, StringComparison.Ordinal);
                            if (next < 0) { span = int.MaxValue; break; }
                            span = Math.Max(span, next - i);
                        }
                        if (span < best) { best = span; pos = i; first = w; }
                        if (best == 0) break;
                    }
                    if (best == 0) break;
                }
                yield return new(s, score + (best < 80 ? 1 : 0), s.SourceOffsets[pos], first);
            }
        }

        // Layout can wrap lines, split styled text, and prepend vanilla handbook content.
        // Match the source context on both sides of the hit, ignoring layout whitespace.
        internal static string Compact(string text) => string.Concat(Norm(text).Where(c => !char.IsWhiteSpace(c)));

        internal static int Locate(Hit hit, string rendered)
        {
            string body = Compact(hit.Section.Text);
            int pos = Compact(hit.Section.Text[..hit.Position]).Length;
            int best = -1, bestContext = -1;
            for (int i = rendered.IndexOf(hit.Word, StringComparison.Ordinal); i >= 0;
                 i = rendered.IndexOf(hit.Word, i + 1, StringComparison.Ordinal))
            {
                int left = 0, right = 0;
                while (left < i && left < pos && rendered[i-left-1] == body[pos-left-1]) left++;
                while (i+right < rendered.Length && pos+right < body.Length && rendered[i+right] == body[pos+right]) right++;
                if (left + right > bestContext) { best = i; bestContext = left + right; }
                if (bestContext == body.Length) break;
            }
            return best;
        }
    }
}
