using System;
using System.IO;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

namespace Twinsanity.TwinsanityInterchange.Common.CameraSubtypes
{
    /// <summary>
    /// A camera around a centre at the target's height (0x1C0C, the scripts' top-down mode's, no data has one): its read only takes the
    /// four bytes of its follow flags, nothing gives it its other values
    /// </summary>
    public class OrbitCamera : CameraSubBase
    {
        public override int GetLength()
        {
            return 4;
        }

        public override void Read(BinaryReader reader, int length)
        {
            Follow = (FollowMode)reader.ReadUInt32();
        }

        public override void Write(BinaryWriter writer)
        {
            writer.Write((UInt32)Follow);
        }

        public override ITwinCamera.CameraType GetCameraType()
        {
            return ITwinCamera.CameraType.OrbitCamera;
        }
    }
}
