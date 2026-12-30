using System;
using System.Collections.Generic;
using Vintagestory.API.MathTools;

namespace SignalsLink.src.signals.vat
{
    /// <summary>A vat's measure in blocks: width across the player's view, depth along it, height.</summary>
    public readonly struct VatSize
    {
        /// <summary>One block of a vat holds a barrel's worth.</summary>
        public const int LitresPerBlock = 50;

        public readonly int Width;
        public readonly int Depth;
        public readonly int Height;

        public VatSize(int width, int depth, int height)
        {
            Width = width;
            Depth = depth;
            Height = height;
        }

        public int Blocks => Width * Depth * Height;

        public int CapacityLitres => LitresPerBlock * Blocks;

        /// <summary>Reads the `size` ("2x3") and `height` ("2") variants; the longer side is the width.</summary>
        public static bool TryParse(string size, string height, out VatSize result)
        {
            result = default;

            string[] sides = size?.Split('x');
            if (sides == null || sides.Length != 2) return false;
            if (!int.TryParse(sides[0], out int a) || !int.TryParse(sides[1], out int b) || !int.TryParse(height, out int h)) return false;
            if (a < 1 || b < 1 || h < 1) return false;

            result = new VatSize(Math.Max(a, b), Math.Min(a, b), h);
            return true;
        }
    }

    public static class VatGeometry
    {
        /// <summary>
        /// Every block of the vat as an offset from its controller. The controller is the near
        /// left bottom corner as the player saw it: the vat runs to the right, away and up.
        /// </summary>
        public static IEnumerable<Vec3i> Cells(VatSize size, BlockFacing away)
        {
            Vec3i a = away.Normali;
            Vec3i r = away.GetCW().Normali;

            for (int k = 0; k < size.Height; k++)
            {
                for (int j = 0; j < size.Depth; j++)
                {
                    for (int i = 0; i < size.Width; i++)
                    {
                        yield return new Vec3i(r.X * i + a.X * j, k, r.Z * i + a.Z * j);
                    }
                }
            }
        }

        /// <summary>The vanilla filler block that points back at a controller this far away.</summary>
        public static string FillerPath(Vec3i offset)
            => "multiblock-monolithic-" + Part(offset.X) + "-" + Part(offset.Y) + "-" + Part(offset.Z);

        private static string Part(int d) => (d < 0 ? "n" : d > 0 ? "p" : "") + Math.Abs(d);
    }
}
