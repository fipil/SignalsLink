using ProtoBuf;

namespace SignalsLink.YTT.src.taxi
{
    /// <summary>Client to server: the ticket was used; what can this train do for me?</summary>
    [ProtoContract]
    public sealed class TaxiOpenRequest
    {
        [ProtoMember(1)] public int Nothing;
    }

    /// <summary>Server to client: the stations to pick from, or why there are none.</summary>
    [ProtoContract]
    public sealed class TaxiStationsPacket
    {
        [ProtoMember(1)] public long LocomotiveId;
        [ProtoMember(2)] public string[] Names = System.Array.Empty<string>();
        [ProtoMember(3)] public long[] Hashes = System.Array.Empty<long>();
        [ProtoMember(4)] public int[] Dimensions = System.Array.Empty<int>();

        /// <summary>0 ready, 1 pending (another packet follows), 2 could not be told.</summary>
        [ProtoMember(5)] public int Reach;

        [ProtoMember(6)] public bool HasRide;
        [ProtoMember(7)] public long ActiveHash;
        [ProtoMember(8)] public bool ActiveWait;
        [ProtoMember(9)] public string ActiveName = "";

        /// <summary>A lang key suffix when the ticket cannot be used here; empty otherwise.</summary>
        [ProtoMember(10)] public string Error = "";

        /// <summary>This player's train waits for them (or their destination) and may be let go.</summary>
        [ProtoMember(11)] public bool CanRelease;

        /// <summary>The region (continent) of each station, empty when none claims it; and the player's own. See RegionLookup.</summary>
        [ProtoMember(12)] public string[] Regions = System.Array.Empty<string>();
        [ProtoMember(13)] public string PlayerRegion = "";
    }

    /// <summary>Client to server: take me there.</summary>
    [ProtoContract]
    public sealed class TaxiOrderPacket
    {
        [ProtoMember(1)] public long LocomotiveId;
        [ProtoMember(2)] public long Hash;
        [ProtoMember(3)] public int Dimension;
        [ProtoMember(4)] public bool Wait;
    }

    /// <summary>Server to client: the ticket was used off a train; here is the station to summon to.</summary>
    [ProtoContract]
    public sealed class TaxiSummonOfferPacket
    {
        [ProtoMember(1)] public string StationName = "";
        [ProtoMember(2)] public long Hash;
        [ProtoMember(3)] public int Dimension;
        [ProtoMember(4)] public int Gauge;

        /// <summary>A summon of this player's is already under way.</summary>
        [ProtoMember(5)] public bool HasSummon;

        /// <summary>A lang key suffix when nothing can be summoned here; empty otherwise.</summary>
        [ProtoMember(6)] public string Error = "";

        /// <summary>A loaded train waiting for this player, to be let go from here; 0 when none.</summary>
        [ProtoMember(7)] public long HeldLocomotiveId;
        [ProtoMember(8)] public string HeldName = "";
    }

    /// <summary>Client to server: call a train to that station, or call the summon off.</summary>
    [ProtoContract]
    public sealed class TaxiSummonPacket
    {
        [ProtoMember(1)] public long Hash;
        [ProtoMember(2)] public int Dimension;
        [ProtoMember(3)] public int Gauge;
        [ProtoMember(4)] public bool WaitForMe;
        [ProtoMember(5)] public bool Cancel;
    }

    /// <summary>Client to server: let my waiting train go.</summary>
    [ProtoContract]
    public sealed class TaxiReleasePacket
    {
        [ProtoMember(1)] public long LocomotiveId;
    }

    /// <summary>Client to server: stop here (and wait, or not).</summary>
    [ProtoContract]
    public sealed class TaxiStopPacket
    {
        [ProtoMember(1)] public long LocomotiveId;
        [ProtoMember(2)] public bool Wait;
    }
}
