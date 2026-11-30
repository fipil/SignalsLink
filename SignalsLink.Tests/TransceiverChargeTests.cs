using SignalsLink.src.signals.transceiver;
using Xunit;

namespace SignalsLink.Tests;

/// <summary>One unit per edge to a new non-zero value; nothing for holding, nothing for a chunk load.</summary>
public class TransceiverChargeTests
{
    [Fact]
    public void A_gear_is_1000_units_and_three_fit()
    {
        var charge = new TransceiverCharge();
        Assert.False(charge.Charged);
        Assert.True(charge.AddGear());
        Assert.True(charge.AddGear());
        Assert.True(charge.AddGear());
        Assert.Equal(3000, charge.Units);
        Assert.False(charge.AddGear());
        Assert.Equal(3000, charge.Units);
    }

    [Fact]
    public void A_gear_is_refused_while_a_whole_one_does_not_fit()
    {
        var charge = new TransceiverCharge(2001);
        Assert.False(charge.CanAddGear);
        charge.Restore(2000, 0);
        Assert.True(charge.CanAddGear);
    }

    [Fact]
    public void Edges_cost_holding_does_not()
    {
        var charge = new TransceiverCharge(10);
        Assert.Equal(5, charge.OnInput(5));    // 0 -> 5: an edge
        Assert.Equal(9, charge.Units);
        Assert.Equal(5, charge.OnInput(5));    // held
        Assert.Equal(9, charge.Units);
        Assert.Equal(0, charge.OnInput(0));    // 5 -> 0: free
        Assert.Equal(9, charge.Units);
        Assert.Equal(5, charge.OnInput(5));    // 0 -> 5 again: an edge
        Assert.Equal(8, charge.Units);
        Assert.Equal(7, charge.OnInput(7));    // 5 -> 7: an edge
        Assert.Equal(7, charge.Units);
    }

    [Fact]
    public void A_chunk_load_with_the_same_input_pays_nothing()
    {
        var charge = new TransceiverCharge();
        charge.Restore(100, 9);
        Assert.Equal(9, charge.OnInput(9));
        Assert.Equal(100, charge.Units);
        charge.Restore(100, 9);
        Assert.Equal(4, charge.OnInput(4));    // the input really changed while the chunk was out
        Assert.Equal(99, charge.Units);
    }

    [Fact]
    public void The_last_unit_takes_the_block_off_air()
    {
        var charge = new TransceiverCharge(1);
        Assert.Equal(0, charge.OnInput(3));
        Assert.False(charge.Charged);
        Assert.Equal(0, charge.OnInput(5));
        Assert.Equal(0, charge.Units);
    }

    [Fact]
    public void While_dark_nothing_is_tracked_so_a_recharge_pays_for_a_changed_input()
    {
        var charge = new TransceiverCharge(1);
        charge.OnInput(5);                      // paid, now dark with LastSent 5
        charge.OnInput(7);                      // dark: ignored
        Assert.Equal(5, charge.LastSent);
        charge.AddGear();
        Assert.Equal(7, charge.OnInput(7));
        Assert.Equal(999, charge.Units);
        charge.Restore(1, 5);
        charge.OnInput(5);                      // held: still charged with one unit
        charge.AddGear();
        Assert.Equal(5, charge.OnInput(5));     // the same signal continues for free
        Assert.Equal(1001, charge.Units);
    }
}
