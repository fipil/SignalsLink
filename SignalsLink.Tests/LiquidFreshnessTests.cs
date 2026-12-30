using SignalsLink.src.signals.managedchute.transporting;

namespace SignalsLink.Tests;

/// <summary>
/// A valve or a dock pouring into the same liquid mixes the two ages by amount. It used to
/// leave the content at the age of whatever was there first.
/// </summary>
public class LiquidFreshnessTests
{
    [Fact]
    public void Equal_parts_meet_half_way()
    {
        Assert.Equal(50f, LiquidTransferService.BlendHours(0f, 100f, 1000, 1000));
    }

    [Fact]
    public void A_litre_of_fresh_into_a_full_vat_hardly_moves_it()
    {
        // 1 l into 99 l that are 100 hours old.
        Assert.Equal(99f, LiquidTransferService.BlendHours(0f, 100f, 100, 9900), 3);
    }

    [Fact]
    public void A_lot_of_fresh_onto_an_old_litre_is_nearly_fresh()
    {
        Assert.Equal(1f, LiquidTransferService.BlendHours(0f, 100f, 9900, 100), 3);
    }

    [Fact]
    public void Old_poured_onto_fresh_ages_it_too()
    {
        Assert.Equal(25f, LiquidTransferService.BlendHours(100f, 0f, 250, 750));
    }

    [Fact]
    public void The_same_age_stays_the_same()
    {
        Assert.Equal(40f, LiquidTransferService.BlendHours(40f, 40f, 123, 4567), 3);
    }

    [Fact]
    public void Nothing_poured_into_nothing_changes_nothing()
    {
        Assert.Equal(12f, LiquidTransferService.BlendHours(99f, 12f, 0, 0));
    }
}
