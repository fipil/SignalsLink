using System.IO;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;

namespace SignalsLink.YTT.src.trainname
{
    /// <summary>
    /// What a virtual vehicle's entity bytes hold, as the other mod's offscreen simulation keeps
    /// them: Entity.ToBytes for the save. The layout, as far as this reads: the game version, the
    /// entity id, the watched attributes, the position, the position before falling, the code,
    /// then the server-side attributes.
    /// </summary>
    public static class SnapshotAttributes
    {
        /// <summary>The locomotive's name and owner, or nulls.</summary>
        public static void ReadName(byte[] bytes, out string name, out string owner)
        {
            ITreeAttribute ours = Watched(bytes)?.GetTreeAttribute(TrainName.TreeKey);
            name = ours?.GetString(TrainName.NameKey);
            owner = ours?.GetString(TrainName.OwnerKey);
        }

        /// <summary>The watched attributes, or null without bytes.</summary>
        public static ITreeAttribute Watched(byte[] bytes)
        {
            if (bytes == null) return null;

            using MemoryStream stream = new MemoryStream(bytes);
            using BinaryReader reader = new BinaryReader(stream);

            return ReadWatched(reader);
        }

        /// <summary>The server-side attributes (Entity.Attributes), or null without bytes.</summary>
        public static ITreeAttribute Server(byte[] bytes)
        {
            if (bytes == null) return null;

            using MemoryStream stream = new MemoryStream(bytes);
            using BinaryReader reader = new BinaryReader(stream);

            ReadWatched(reader);
            new EntityPos().FromBytes(reader);
            reader.ReadDouble();
            reader.ReadDouble();
            reader.ReadDouble();
            reader.ReadString();

            TreeAttribute attributes = new TreeAttribute();
            attributes.FromBytes(reader);
            return attributes;
        }

        private static ITreeAttribute ReadWatched(BinaryReader reader)
        {
            reader.ReadString();
            reader.ReadInt64();

            TreeAttribute attributes = new TreeAttribute();
            attributes.FromBytes(reader);
            return attributes;
        }
    }
}
