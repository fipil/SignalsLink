using System;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// The transceiver's temporal charge and what it pays for. A gear is 1000 units, the block holds three. Receiving
/// is free. Transmitting costs one unit per edge: the input turns into a non-zero value other than the one last
/// sent. Holding a value costs nothing, 5 → 0 → 5 costs one, 5 → 7 costs one, 5 → 0 nothing. The last sent value
/// is persisted, so a chunk load compares and does not pay unless the input really changed meanwhile.
/// The block is on air (and listening) only while it holds at least one unit.
/// </summary>
public sealed class TransceiverCharge
{
    public const int UnitsPerGear = 1000;
    public const int MaxGears = 3;
    public const int MaxUnits = UnitsPerGear * MaxGears;

    public int Units { get; private set; }

    /// <summary>What the block last put on air; tracked only while charged.</summary>
    public int LastSent { get; private set; }

    public bool Charged => Units > 0;

    public TransceiverCharge(int units = 0, int lastSent = 0)
    {
        Units = Math.Clamp(units, 0, MaxUnits);
        LastSent = lastSent;
    }

    public static bool EdgeCosts(int lastSent, int input) => input != 0 && input != lastSent;

    /// <summary>A gear fits only while a whole one still fits: nothing of it is wasted.</summary>
    public bool CanAddGear => Units + UnitsPerGear <= MaxUnits;

    public bool AddGear()
    {
        if (!CanAddGear) return false;
        Units += UnitsPerGear;
        return true;
    }

    /// <summary>
    /// The input pin now holds <paramref name="input"/>. Pays the edge if there is one and returns what is on air
    /// afterwards: the input while charged, 0 once the charge is gone.
    /// </summary>
    public int OnInput(int input)
    {
        if (!Charged) return 0;
        if (EdgeCosts(LastSent, input)) Units--;
        LastSent = input;
        return Charged ? input : 0;
    }

    /// <summary>Restores a saved state without paying anything.</summary>
    public void Restore(int units, int lastSent)
    {
        Units = Math.Clamp(units, 0, MaxUnits);
        LastSent = lastSent;
    }
}
