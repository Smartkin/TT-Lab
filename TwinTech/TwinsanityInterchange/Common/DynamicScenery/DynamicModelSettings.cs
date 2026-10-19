using System;
using System.IO;
using Twinsanity.TwinsanityInterchange.Interfaces;
using static Twinsanity.TwinsanityInterchange.Common.Animation.Enums;

namespace Twinsanity.TwinsanityInterchange.Common.DynamicScenery
{
    public class DynamicModelSettings : ITwinSerializable
    {
        UInt16 flags;
        /// <summary>
        /// The low byte of the settings' flags: how many channels are animated (the high nibble) and static (the low one), which every
        /// retail model has (22, 37, 52, 67 or 82) and nothing reads (JointTrackFlags)
        /// </summary>
        public UInt16 LeftoverByte { get; set; }
        /// <summary>
        /// Bits 8-11 of the settings' flags: how many channels the transformations have, 7 (the position's x, y and z, the turns
        /// about x, y and z, and whether the instance is shown) on every retail model. The animation code turns it into a mask it
        /// shifts along with the channel choices and never tests (DoDynamicSceneryAnimation 0x1fe640)
        /// </summary>
        public UInt16 ChannelCount { get; set; }

        UInt16 transformationChoice;
        public TransformType TranslateX { get; set; }
        public TransformType TranslateY { get; set; }
        public TransformType TranslateZ { get; set; }
        public TransformType RotateX { get; set; }
        public TransformType RotateY { get; set; }
        public TransformType RotateZ { get; set; }
        /// <summary>
        /// The seventh channel's choice: whether the instance is shown, which the game shows once the value goes above a half and
        /// hides once it goes below (ShownAbove, DoDynamicSceneryAnimation 0x1fe640). A static 1 on every retail model
        /// </summary>
        public TransformType Shown { get; set; }

        public UInt16 StaticTransformationIndex { get; set; }
        public UInt16 AnimationTransformationIndex { get; set; }

        public Int32 GetLength()
        {
            return 4 * 2;
        }

        public void Compile()
        {
            return;
        }

        public void Read(BinaryReader reader, Int32 length)
        {
            flags = reader.ReadUInt16();
            {
                LeftoverByte = (UInt16)(flags & 0xFF);
                ChannelCount = (UInt16)((flags >> 0x8) & 0xF);
            }
            transformationChoice = reader.ReadUInt16();
            {
                TranslateX = (TransformType)(transformationChoice & 0x1);
                TranslateY = (TransformType)((transformationChoice & 0x2) >> 0x1);
                TranslateZ = (TransformType)((transformationChoice & 0x4) >> 0x2);
                RotateX = (TransformType)((transformationChoice & 0x8) >> 0x3);
                RotateY = (TransformType)((transformationChoice & 0x10) >> 0x4);
                RotateZ = (TransformType)((transformationChoice & 0x20) >> 0x5);
                Shown = (TransformType)((transformationChoice & 0x40) >> 0x6);
            }
            StaticTransformationIndex = reader.ReadUInt16();
            AnimationTransformationIndex = reader.ReadUInt16();
        }

        public void Write(BinaryWriter writer)
        {
            flags = LeftoverByte;
            flags |= (UInt16)((ChannelCount & 0xF) << 0x8);
            writer.Write(flags);

            UInt16 newTransformationChoice = (UInt16)TranslateX;
            newTransformationChoice |= (UInt16)((UInt16)TranslateY << 0x1);
            newTransformationChoice |= (UInt16)((UInt16)TranslateZ << 0x2);
            newTransformationChoice |= (UInt16)((UInt16)RotateX << 0x3);
            newTransformationChoice |= (UInt16)((UInt16)RotateY << 0x4);
            newTransformationChoice |= (UInt16)((UInt16)RotateZ << 0x5);
            newTransformationChoice |= (UInt16)((UInt16)Shown << 0x6);
            transformationChoice = newTransformationChoice;
            writer.Write(transformationChoice);

            writer.Write(StaticTransformationIndex);
            writer.Write(AnimationTransformationIndex);
        }
    }
}
