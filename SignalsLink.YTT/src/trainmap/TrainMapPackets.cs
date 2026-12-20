using ProtoBuf;

namespace SignalsLink.YTT.src.trainmap
{
    /// <summary>Client to server: where are my named locomotives?</summary>
    [ProtoContract]
    public sealed class TrainMapRequest
    {
        [ProtoMember(1)] public int Nothing;
    }

    /// <summary>Server to client: the asking player's named locomotives in their dimension, or that the markers are switched off.</summary>
    [ProtoContract]
    public sealed class TrainMapPacket
    {
        [ProtoMember(1)] public TrainMapEntry[] Trains = System.Array.Empty<TrainMapEntry>();
        [ProtoMember(2)] public bool Disabled;
    }

    [ProtoContract]
    public sealed class TrainMapEntry
    {
        [ProtoMember(1)] public string Name = "";
        [ProtoMember(2)] public double X;
        [ProtoMember(3)] public double Z;
        [ProtoMember(4)] public float Yaw;

        /// <summary>Driven off-screen by the other mod's simulation, not an entity in a loaded chunk.</summary>
        [ProtoMember(5)] public bool Virtual;
    }
}
