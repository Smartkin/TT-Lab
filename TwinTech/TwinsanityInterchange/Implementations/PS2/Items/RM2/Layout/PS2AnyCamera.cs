using System;
using System.Collections.Generic;
using System.IO;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

namespace Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Layout
{
    public class PS2AnyCamera : BaseTwinItem, ITwinCamera
    {
        public static readonly Dictionary<ITwinCamera.CameraType, Type> subCamIdToCamera = new();

        public TwinTrigger CamTrigger { get; set; }
        public ITwinCamera.CameraFlags Flags { get; set; }
        public ITwinCamera.CameraSwitches Switches { get; set; }
        public Single BlendTime { get; set; } // 10
        public Vector4 TargetBoxMin { get; set; }
        public Vector4 TargetBoxMax { get; set; } // 42
        public Single FramingDistance { get; set; }
        public Single FramingShare { get; set; } // 50
        public UInt32 FovStart { get; set; }
        public UInt32 FovEnd { get; set; }
        public UInt32 PitchStart { get; set; }
        public UInt32 PitchEnd { get; set; } // 66
        public UInt32 YawStart { get; set; }
        public UInt32 YawEnd { get; set; } // 74
        public Single DistanceStart { get; set; }
        public Single DistanceEnd { get; set; }
        public Single PositionFollowRate { get; set; }
        public Single TargetFollowRate { get; set; } // 90
        public UInt32 YawSpeed { get; set; }
        public UInt32 BlendInYaw { get; set; } // 98
        public UInt32 BlendInPitch { get; set; }
        public Single BlendInDistance { get; set; } // 106
        public ITwinCamera.CameraType CameraLookAtType { get; set; }
        public ITwinCamera.CameraType CameraPositioningType { get; set; } // 114
        public Byte Group { get; set; } // 115
        public CameraSubBase CameraLookAt { get; set; }
        public CameraSubBase CameraPositioning { get; set; }
        public PS2AnyCamera()
        {
            CamTrigger = new TwinTrigger();
            TargetBoxMin = new Vector4();
            TargetBoxMax = new Vector4();
        }

        static PS2AnyCamera()
        {
            subCamIdToCamera.Add(ITwinCamera.CameraType.BossCamera, typeof(BossCamera));
            subCamIdToCamera.Add(ITwinCamera.CameraType.CameraPoint, typeof(CameraPoint));
            subCamIdToCamera.Add(ITwinCamera.CameraType.CameraLine, typeof(CameraLine));
            subCamIdToCamera.Add(ITwinCamera.CameraType.CameraPath, typeof(CameraPath));
            subCamIdToCamera.Add(ITwinCamera.CameraType.CameraSpline, typeof(CameraSpline));
            subCamIdToCamera.Add(ITwinCamera.CameraType.SplineArmCamera, typeof(SplineArmCamera));
            subCamIdToCamera.Add(ITwinCamera.CameraType.CameraPoint2, typeof(CameraPoint2));
            subCamIdToCamera.Add(ITwinCamera.CameraType.OrbitCamera, typeof(OrbitCamera));
            subCamIdToCamera.Add(ITwinCamera.CameraType.CameraLine2, typeof(CameraLine2));
            subCamIdToCamera.Add(ITwinCamera.CameraType.CameraZone, typeof(CameraZone));
        }

        public override int GetLength()
        {
            var mainCam1Len = CameraLookAt == null ? 0 : CameraLookAt.GetLength();
            var mainCam2Len = CameraPositioning == null ? 0 : CameraPositioning.GetLength();
            return CamTrigger.GetLength() + 115 + mainCam1Len + mainCam2Len;
        }

        public override void Read(BinaryReader reader, int length)
        {
            CamTrigger.Read(reader, length);
            // Camera
            Flags = (ITwinCamera.CameraFlags)reader.ReadUInt32();
            Switches = (ITwinCamera.CameraSwitches)reader.ReadUInt16();
            BlendTime = reader.ReadSingle();
            TargetBoxMin.Read(reader, Constants.SIZE_VECTOR4);
            TargetBoxMax.Read(reader, Constants.SIZE_VECTOR4);
            FramingDistance = reader.ReadSingle();
            FramingShare = reader.ReadSingle();
            FovStart = reader.ReadUInt32();
            FovEnd = reader.ReadUInt32();
            PitchStart = reader.ReadUInt32();
            PitchEnd = reader.ReadUInt32();
            YawStart = reader.ReadUInt32();
            YawEnd = reader.ReadUInt32();
            DistanceStart = reader.ReadSingle();
            DistanceEnd = reader.ReadSingle();
            PositionFollowRate = reader.ReadSingle();
            TargetFollowRate = reader.ReadSingle();
            YawSpeed = reader.ReadUInt32();
            BlendInYaw = reader.ReadUInt32();
            BlendInPitch = reader.ReadUInt32();
            BlendInDistance = reader.ReadSingle();
            CameraLookAtType = (ITwinCamera.CameraType)reader.ReadUInt32();
            CameraPositioningType = (ITwinCamera.CameraType)reader.ReadUInt32();
            Group = reader.ReadByte();
            if (CameraLookAtType != ITwinCamera.CameraType.None && subCamIdToCamera.ContainsKey(CameraLookAtType))
            {
                CameraLookAt = (CameraSubBase)Activator.CreateInstance(subCamIdToCamera[CameraLookAtType]);
                CameraLookAt.Read(reader, length);
            }
            if (CameraPositioningType != ITwinCamera.CameraType.None && subCamIdToCamera.ContainsKey(CameraPositioningType))
            {
                CameraPositioning = (CameraSubBase)Activator.CreateInstance(subCamIdToCamera[CameraPositioningType]);
                CameraPositioning.Read(reader, length);
            }
        }

        public override void Write(BinaryWriter writer)
        {
            CamTrigger.Write(writer);
            //
            writer.Write((UInt32)Flags);
            writer.Write((UInt16)Switches);
            writer.Write(BlendTime);
            TargetBoxMin.Write(writer);
            TargetBoxMax.Write(writer);
            writer.Write(FramingDistance);
            writer.Write(FramingShare);
            writer.Write(FovStart);
            writer.Write(FovEnd);
            writer.Write(PitchStart);
            writer.Write(PitchEnd);
            writer.Write(YawStart);
            writer.Write(YawEnd);
            writer.Write(DistanceStart);
            writer.Write(DistanceEnd);
            writer.Write(PositionFollowRate);
            writer.Write(TargetFollowRate);
            writer.Write(YawSpeed);
            writer.Write(BlendInYaw);
            writer.Write(BlendInPitch);
            writer.Write(BlendInDistance);
            writer.Write((UInt32)CameraLookAtType);
            writer.Write((UInt32)CameraPositioningType);
            writer.Write(Group);
            CameraLookAt?.Write(writer);
            CameraPositioning?.Write(writer);
        }

        public override String GetName()
        {
            return $"Camera {id:X}";
        }
    }
}
