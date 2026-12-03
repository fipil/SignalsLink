using SignalsLink.src.signals.transceiver;
using Xunit;

namespace SignalsLink.Tests;

/// <summary>Pigment thrown into the mold: counted per colour, capped at nine, the counts are the channel.</summary>
public class PigmentBedTests
{
    [Fact]
    public void Counts_make_the_channel_and_an_empty_bed_has_none()
    {
        var bed = new PigmentBed();
        Assert.True(bed.IsEmpty);
        Assert.Null(bed.Channel);
        Assert.Equal(3, bed.Add(Pigment.Cinnabar, 3));
        Assert.Equal(1, bed.Add(Pigment.Lapis, 1));
        Assert.Equal(new Channel(3, 0, 1), bed.Channel);
        Assert.Equal("3-0-1", bed.Code);
    }

    [Fact]
    public void Nine_fit_and_the_rest_is_handed_back()
    {
        var bed = new PigmentBed();
        Assert.Equal(9, bed.Add(Pigment.Olivine, 14));   // five did not fit
        Assert.Equal(0, bed.Add(Pigment.Olivine, 1));
        Assert.Equal(9, bed.Count(Pigment.Olivine));
        Assert.Equal(new Channel(0, 9, 0), bed.Channel);
    }

    [Fact]
    public void Clearing_returns_what_was_in_it()
    {
        var bed = new PigmentBed();
        bed.Add(Pigment.Cinnabar, 2);
        bed.Add(Pigment.Lapis, 7);
        Assert.Equal(new[] { 2, 0, 7 }, bed.Clear());
        Assert.True(bed.IsEmpty);
        Assert.Equal("0-0-0", bed.Code);
    }

    [Fact]
    public void Saved_form_round_trips_and_bad_input_is_an_empty_bed()
    {
        var back = PigmentBed.Parse("4-9-0");
        Assert.Equal(new Channel(4, 9, 0), back.Channel);
        Assert.True(PigmentBed.Parse(null).IsEmpty);
        Assert.True(PigmentBed.Parse("x").IsEmpty);
        Assert.Equal(9, PigmentBed.Parse("12-0-0").Count(Pigment.Cinnabar));   // never above the cap
    }

    [Fact]
    public void Pigments_are_known_by_their_vanilla_codes()
    {
        Assert.Equal(Pigment.Cinnabar, Pigments.Of("crushed-cinnabar"));
        Assert.Equal(Pigment.Olivine, Pigments.Of("crushed-olivine"));
        Assert.Equal(Pigment.Lapis, Pigments.Of("crushed-lapislazuli"));
        Assert.Null(Pigments.Of("powder-borax"));
        Assert.Null(Pigments.Of(null));
    }
}
