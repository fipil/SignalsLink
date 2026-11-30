using System;
using System.Collections.Generic;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// A transceiver channel: how many pieces of crushed cinnabar (R), olivine (G) and lapis (B) went into the
/// modulator ring, each 0..6, not all zero, at most 15 together. The exact triple is the identity; the light
/// colour is the triple scaled so that its largest component is full, so no ring glows dark.
/// </summary>
public readonly struct Channel : IEquatable<Channel>
{
    public const int MaxPerColour = 6;
    public const int Pigments = 15;
    /// <summary>Valid triples: 7^3 minus the all-zero one minus the ten whose sum exceeds 15.</summary>
    public const int Count = 332;

    public readonly int R, G, B;

    public Channel(int r, int g, int b)
    {
        R = r; G = g; B = b;
    }

    public bool IsValid =>
        R >= 0 && G >= 0 && B >= 0
        && R <= MaxPerColour && G <= MaxPerColour && B <= MaxPerColour
        && R + G + B > 0 && R + G + B <= Pigments;

    /// <summary>Borax pieces that fill the recipe up to 15 pigment slots.</summary>
    public int Borax => Pigments - R - G - B;

    /// <summary>Saved and command form, "r-g-b".</summary>
    public string Code => $"{R}-{G}-{B}";

    /// <summary>Tooltip form, "r·g·b".</summary>
    public string Label => $"{R}·{G}·{B}";

    public static bool TryParse(string code, out Channel channel)
    {
        channel = default;
        if (code == null) return false;
        var parts = code.Trim().Split('-', '·', ':', ',', ' ');
        if (parts.Length != 3) return false;
        if (!int.TryParse(parts[0], out int r) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int b)) return false;
        channel = new Channel(r, g, b);
        return channel.IsValid;
    }

    /// <summary>Light colour, each component 0..1, the largest one 1.</summary>
    public (float r, float g, float b) Light
    {
        get
        {
            int max = Math.Max(R, Math.Max(G, B));
            if (max <= 0) return (0, 0, 0);
            return (R / (float)max, G / (float)max, B / (float)max);
        }
    }

    /// <summary>Light colour as 0xRRGGBB.</summary>
    public int LightRgb
    {
        get
        {
            var (r, g, b) = Light;
            return ((int)Math.Round(r * 255) << 16) | ((int)Math.Round(g * 255) << 8) | (int)Math.Round(b * 255);
        }
    }

    public static IEnumerable<Channel> All()
    {
        for (int r = 0; r <= MaxPerColour; r++)
            for (int g = 0; g <= MaxPerColour; g++)
                for (int b = 0; b <= MaxPerColour; b++)
                {
                    var c = new Channel(r, g, b);
                    if (c.IsValid) yield return c;
                }
    }

    public bool Equals(Channel other) => R == other.R && G == other.G && B == other.B;
    public override bool Equals(object obj) => obj is Channel c && Equals(c);
    public override int GetHashCode() => (R * 7 + G) * 7 + B;
    public override string ToString() => Code;
    public static bool operator ==(Channel a, Channel b) => a.Equals(b);
    public static bool operator !=(Channel a, Channel b) => !a.Equals(b);
}
