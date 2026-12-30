using System.Linq;
using SignalsLink.src.signals.vat;
using Vintagestory.API.MathTools;

namespace SignalsLink.Tests;

/// <summary>
/// A vat's size, capacity and the blocks it takes up: from the controller to the right of the
/// way the player looked, along it and up.
/// </summary>
public class VatGeometryTests
{
    static VatSize Size(string size, string height)
    {
        Assert.True(VatSize.TryParse(size, height, out VatSize result));
        return result;
    }

    [Theory]
    [InlineData("2x1", "1", 100)]
    [InlineData("2x2", "1", 200)]
    [InlineData("2x3", "1", 300)]
    [InlineData("3x3", "1", 450)]
    [InlineData("3x3", "2", 900)]
    [InlineData("3x3", "3", 1350)]
    [InlineData("2x1", "3", 300)]
    public void A_vat_holds_a_barrel_for_every_block(string size, string height, int litres)
    {
        Assert.Equal(litres, Size(size, height).CapacityLitres);
    }

    [Fact]
    public void The_longer_side_is_the_width()
    {
        VatSize size = Size("2x3", "2");

        Assert.Equal(3, size.Width);
        Assert.Equal(2, size.Depth);
        Assert.Equal(2, size.Height);
    }

    [Theory]
    [InlineData(null, "1")]
    [InlineData("2", "1")]
    [InlineData("2xa", "1")]
    [InlineData("2x1", "")]
    [InlineData("0x1", "1")]
    public void A_wrong_variant_is_no_size(string size, string height)
    {
        Assert.False(VatSize.TryParse(size, height, out _));
    }

    [Fact]
    public void Looking_north_the_vat_runs_east_and_north()
    {
        var cells = VatGeometry.Cells(Size("2x3", "1"), BlockFacing.NORTH).ToList();

        Assert.Equal(6, cells.Count);
        Assert.Equal(new Vec3i(0, 0, 0), cells[0]);
        Assert.Contains(new Vec3i(2, 0, 0), cells);
        Assert.Contains(new Vec3i(2, 0, -1), cells);
        Assert.All(cells, c => Assert.True(c.X >= 0 && c.X <= 2 && c.Z <= 0 && c.Z >= -1 && c.Y == 0));
    }

    [Fact]
    public void Looking_east_the_vat_runs_south_and_east()
    {
        var cells = VatGeometry.Cells(Size("2x3", "1"), BlockFacing.EAST).ToList();

        Assert.Contains(new Vec3i(1, 0, 2), cells);
        Assert.All(cells, c => Assert.True(c.X >= 0 && c.X <= 1 && c.Z >= 0 && c.Z <= 2));
    }

    [Fact]
    public void Looking_south_and_west_it_turns_the_same_way()
    {
        Assert.Contains(new Vec3i(-2, 0, 1), VatGeometry.Cells(Size("2x3", "1"), BlockFacing.SOUTH));
        Assert.Contains(new Vec3i(-1, 0, -2), VatGeometry.Cells(Size("2x3", "1"), BlockFacing.WEST));
    }

    [Fact]
    public void Every_block_is_listed_once_and_the_controller_is_one_of_them()
    {
        foreach (BlockFacing away in BlockFacing.HORIZONTALS)
        {
            var cells = VatGeometry.Cells(Size("3x3", "3"), away).ToList();

            Assert.Equal(27, cells.Count);
            Assert.Equal(27, cells.Distinct().Count());
            Assert.Contains(new Vec3i(0, 0, 0), cells);
            Assert.Equal(2, cells.Max(c => c.Y));
        }
    }

    [Fact]
    public void Fillers_are_the_games_own_and_within_what_it_ships()
    {
        Assert.Equal("multiblock-monolithic-p2-p1-n1", VatGeometry.FillerPath(new Vec3i(2, 1, -1)));
        Assert.Equal("multiblock-monolithic-0-p2-0", VatGeometry.FillerPath(new Vec3i(0, 2, 0)));

        // The game ships dx/dz -2..2 and dy -2..3.
        foreach (BlockFacing away in BlockFacing.HORIZONTALS)
        {
            Assert.All(VatGeometry.Cells(Size("3x3", "3"), away), c => Assert.True(c.X is >= -2 and <= 2 && c.Z is >= -2 and <= 2 && c.Y is >= 0 and <= 3));
        }
    }
}
