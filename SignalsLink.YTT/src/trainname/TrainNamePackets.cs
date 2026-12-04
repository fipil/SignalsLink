using ProtoBuf;

namespace SignalsLink.YTT.src.trainname
{
    /// <summary>Server to client: a wrench touched a locomotive; here is its name, or why not.</summary>
    [ProtoContract]
    public sealed class TrainNameOpenPacket
    {
        [ProtoMember(1)] public long LocomotiveId;
        [ProtoMember(2)] public string Name = "";
        [ProtoMember(3)] public string OwnerName = "";

        /// <summary>This player may write: no owner yet, the owner, or an admin.</summary>
        [ProtoMember(4)] public bool CanEdit;

        /// <summary>A lang key suffix when a change was refused; empty otherwise.</summary>
        [ProtoMember(5)] public string Error = "";
    }

    /// <summary>Client to server: name this locomotive; an empty name clears it.</summary>
    [ProtoContract]
    public sealed class TrainNameSetPacket
    {
        [ProtoMember(1)] public long LocomotiveId;
        [ProtoMember(2)] public string Name = "";
    }
}
