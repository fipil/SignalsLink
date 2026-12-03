using System;

namespace SignalsLink.src.signals.transceiver;

public enum Pigment { Cinnabar = 0, Olivine = 1, Lapis = 2 }

/// <summary>The three crushed pigments a ring mold takes, by vanilla item code path.</summary>
public static class Pigments
{
    public static readonly string[] Codes = { "crushed-cinnabar", "crushed-olivine", "crushed-lapislazuli" };

    /// <summary>Particle colour of the loose powder, 0xAARRGGBB.</summary>
    public static readonly int[] PowderColour = { unchecked((int)0xFFBE3228), unchecked((int)0xFF78AA46), unchecked((int)0xFF2850C8) };

    public static Pigment? Of(string codePath)
    {
        if (codePath == null) return null;
        for (int i = 0; i < Codes.Length; i++) if (Codes[i] == codePath) return (Pigment)i;
        return null;
    }
}

/// <summary>
/// The pigment thrown into a placed ring mold before the pour: a count per pigment, each capped at
/// <see cref="Channel.MaxPerColour"/>. The counts are the channel the rings will carry. Nothing can be taken back
/// out; the bed is spilled as loose powder when the mold is picked up, and consumed by the first pour.
/// </summary>
public sealed class PigmentBed
{
    private readonly int[] counts = new int[3];

    public int Count(Pigment p) => counts[(int)p];
    public bool IsEmpty => counts[0] == 0 && counts[1] == 0 && counts[2] == 0;

    public Channel? Channel => IsEmpty ? null : new Channel(counts[0], counts[1], counts[2]);

    /// <summary>Puts up to <paramref name="pieces"/> of <paramref name="p"/> in; returns how many fitted.</summary>
    public int Add(Pigment p, int pieces)
    {
        int room = Channel_MaxPerColour - counts[(int)p];
        int accepted = Math.Clamp(pieces, 0, room);
        counts[(int)p] += accepted;
        return accepted;
    }

    private const int Channel_MaxPerColour = transceiver.Channel.MaxPerColour;

    /// <summary>Empties the bed; returns what was in it, by pigment.</summary>
    public int[] Clear()
    {
        var had = (int[])counts.Clone();
        Array.Clear(counts, 0, counts.Length);
        return had;
    }

    /// <summary>Saved form, "r-g-b" ("0-0-0" when empty).</summary>
    public string Code => $"{counts[0]}-{counts[1]}-{counts[2]}";

    public static PigmentBed Parse(string code)
    {
        var bed = new PigmentBed();
        if (code == null) return bed;
        var parts = code.Split('-');
        if (parts.Length != 3) return bed;
        for (int i = 0; i < 3; i++)
            if (int.TryParse(parts[i], out int n)) bed.counts[i] = Math.Clamp(n, 0, Channel_MaxPerColour);
        return bed;
    }
}
