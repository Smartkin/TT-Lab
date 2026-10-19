using System;
using System.IO;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace Twinsanity.TwinsanityInterchange.Common
{
    /// <summary>
    /// A collision hull of a chunk link (the game's LinkHullList)
    /// </summary>
    public class TwinChunkLinkHull : ITwinSerializable
    {
        /// <summary>
        /// Bit 0 says another hull follows, the rest is never read
        /// </summary>
        public Int32 Flags { get; set; }
        public TwinCollisionHull Hull { get; set; }

        public TwinChunkLinkHull()
        {
            Hull = new TwinCollisionHull();
        }

        public Int32 GetLength()
        {
            return 4 + Hull.GetLength();
        }

        public void Compile()
        {
        }

        public void Read(BinaryReader reader, Int32 length)
        {
            Flags = reader.ReadInt32();
            Hull.Read(reader, length);
        }

        public void Write(BinaryWriter writer)
        {
            writer.Write(Flags);
            Hull.Write(writer);
        }
    }
}
