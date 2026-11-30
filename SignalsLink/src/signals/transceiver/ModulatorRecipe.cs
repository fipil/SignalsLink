using System.Collections.Generic;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// The crucible load that melts into modulator alloy: 3 native silver nuggets, 2 pentlandite (nickel) nuggets and
/// 15 pieces of pigment - crushed cinnabar, olivine and lapis lazuli, each 0..6, the rest powdered borax. Twenty
/// pieces, 100 units, four rings. The pigment counts are the channel.
/// </summary>
public static class ModulatorRecipe
{
    public const string Silver = "nugget-nativesilver";
    public const string Nickel = "nugget-pentlandite";
    public const string Cinnabar = "crushed-cinnabar";
    public const string Olivine = "crushed-olivine";
    public const string Lapis = "crushed-lapislazuli";
    public const string Borax = "powder-borax";

    public const int SilverPieces = 3;
    public const int NickelPieces = 2;
    public const int Pieces = SilverPieces + NickelPieces + Channel.Pigments;
    public const int Units = 100;
    public const int MeltingPoint = 961;   // silver

    /// <summary>Stacks by item code path (domain dropped) and count; the same code may appear in several slots.</summary>
    public static bool TryMatch(IEnumerable<(string code, int count)> stacks, out Channel channel)
    {
        channel = default;
        var counts = new Dictionary<string, int>();
        foreach (var (code, count) in stacks)
        {
            if (code == null || count <= 0) continue;
            string path = code.Contains(':') ? code.Substring(code.IndexOf(':') + 1) : code;
            counts[path] = counts.GetValueOrDefault(path) + count;
        }
        if (counts.Count == 0) return false;
        foreach (var code in counts.Keys)
            if (code is not (Silver or Nickel or Cinnabar or Olivine or Lapis or Borax)) return false;
        if (counts.GetValueOrDefault(Silver) != SilverPieces || counts.GetValueOrDefault(Nickel) != NickelPieces) return false;
        int r = counts.GetValueOrDefault(Cinnabar), g = counts.GetValueOrDefault(Olivine), b = counts.GetValueOrDefault(Lapis);
        var candidate = new Channel(r, g, b);
        if (!candidate.IsValid) return false;
        if (counts.GetValueOrDefault(Borax) != candidate.Borax) return false;
        channel = candidate;
        return true;
    }
}
