using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace Twinsanity.TwinsanityInterchange.Common
{
    public class TwinChunkLink : ITwinSerializable
    {
        UInt32 type;
        UInt32 flags;
        /// <summary>
        /// A link with loading hulls only loads its chunk while the player is inside one of them. This makes it load while there
        /// is no player yet either (LoadLinkedChunks 0x2aa118), the game's tools set it on 3 links
        /// </summary>
        public Boolean LoadsWithoutPlayer { get; set; }
        /// <summary>
        /// Path to the linked chunk
        /// </summary>
        public String Path { get; set; }
        /// <summary>
        /// Whether and how the linked chunk's scenery is drawn from this chunk. The game reads the flags' low 7 bits as one number:
        /// 0 draws nothing, 1 draws it always and anything above draws it culled by the load wall as a portal
        /// </summary>
        public ChunkLinkVisibility Visibility { get; set; }
        /// <summary>
        /// Bits 7-13 of the flags as one number (ChunkLinkFlags::keep). A nonzero keep makes a keep link: the linked chunk's RM2 (its
        /// objects) loads with the focus chunk's, a plain link's linked chunk only gets its scenery (the loaders' keep depth,
        /// LoadLinkedChunks). An instance moving between chunks goes to the chunk of the link of the highest keep above 1 that takes it,
        /// else stays while its chunk's scenery has a cell for it, else goes through the first link that takes it whatever its keep
        /// (ChunkUpdateInstanceChunk). A link takes an instance through its load wall whatever its keep, a keep link without a wall
        /// once the linked RM2 is loaded where the linked scenery has a cell for it (LinkTakesInstance). The tools wrote 1 (their bit
        /// 7), 2 or 3 (bit 8)
        /// </summary>
        public Byte Keep { get; set; }
        /// <summary>
        /// How object is translated when crossing the load wall as well as how camera occlussion culling is calculated
        /// </summary>
        public Matrix4 ObjectMatrix { get; set; }
        /// <summary>
        /// How linked chunk is rendered before crossing the load wall
        /// </summary>
        public Matrix4 ChunkMatrix { get; set; }
        /// <summary>
        /// How load wall is positioned, touching it will move you into the linked chunk
        /// </summary>
        public Matrix4 LoadingWall { get; set; }
        /// <summary>
        /// The link's hulls (GameChunkLink::hulls): the linked chunk only loads while the player is inside one of them, a link without any
        /// always loads it
        /// </summary>
        public List<TwinChunkLinkHull> Hulls { get; set; }

        public TwinChunkLink()
        {
            ObjectMatrix = new Matrix4();
            ChunkMatrix = new Matrix4();
            LoadingWall = null;
            Hulls = new List<TwinChunkLinkHull>();
        }
        public int GetLength()
        {
            return 4 + 4 + Path.Length + 4 + Constants.SIZE_MATRIX4 * 2
                + (LoadingWall != null ? Constants.SIZE_MATRIX4 : 0)
                + Hulls.Sum(l => l.GetLength());
        }

        public void Compile()
        {
            return;
        }

        public void Read(BinaryReader reader, int length)
        {
            type = reader.ReadUInt32();
            {
                LoadsWithoutPlayer = (type & 0x2) != 0;
            }
            int pathLen = reader.ReadInt32();
            Path = GameText.ReadString(reader, pathLen);
            flags = reader.ReadUInt32();
            {
                Visibility = (ChunkLinkVisibility)(flags & 0x7F);
                Keep = (Byte)(flags >> 0x7 & 0x7F);
            }
            ObjectMatrix.Read(reader, Constants.SIZE_MATRIX4);
            ChunkMatrix.Read(reader, Constants.SIZE_MATRIX4);
            if ((flags & 0x80000) != 0)
            {
                LoadingWall = new Matrix4();
                LoadingWall.Read(reader, Constants.SIZE_MATRIX4);
            }
            if ((type & 0x1) != 0)
            {
                var clOgi3 = new TwinChunkLinkHull();
                Boolean hasNext;
                do
                {
                    clOgi3.Read(reader, length);
                    Hulls.Add(clOgi3);
                    hasNext = (clOgi3.Flags & 0x1) != 0;
                    if (hasNext)
                    {
                        clOgi3 = new TwinChunkLinkHull();
                    }
                } while (hasNext);
            }
        }

        public void Write(BinaryWriter writer)
        {
            flags = (UInt32)Visibility & 0x7F;
            type = 0;
            flags |= (UInt32)(Keep & 0x7F) << 0x7;
            if (LoadingWall != null)
            {
                flags |= 0x80000;
            }
            if (Hulls.Count != 0)
            {
                type |= 0x1;
            }
            if (LoadsWithoutPlayer)
            {
                type |= 0x2;
            }
            writer.Write(type);
            writer.Write(Path.Length);
            // The game's paths have backslashes, a path made on Linux has slashes on any system
            GameText.Write(writer, Path.Replace('/', '\\'));
            writer.Write(flags);
            ObjectMatrix.Write(writer);
            ChunkMatrix.Write(writer);
            LoadingWall?.Write(writer);
            if ((type & 0x1) != 0)
            {
                foreach (var colData in Hulls)
                {
                    colData.Flags &= ~0x1;
                    if (!colData.Equals(Hulls.Last()))
                    {
                        colData.Flags |= 0x1;
                    }
                    colData.Write(writer);
                }
            }
        }
    }

    /// <summary>
    /// How a chunk link's scenery is drawn from the linking chunk (the low 7 bits of the link's flags, verified in the PAL
    /// executable's chunk renderer 0x1ea3a8). Values above 2 draw like <see cref="ThroughLoadWall"/>, the game's tools never wrote any
    /// </summary>
    public enum ChunkLinkVisibility : byte
    {
        /// <summary>
        /// The linked chunk isn't drawn
        /// </summary>
        Hidden = 0,
        /// <summary>
        /// The linked chunk is always drawn
        /// </summary>
        Always = 1,
        /// <summary>
        /// The linked chunk is drawn through its load wall, which culls it like a portal
        /// </summary>
        ThroughLoadWall = 2
    }
}
