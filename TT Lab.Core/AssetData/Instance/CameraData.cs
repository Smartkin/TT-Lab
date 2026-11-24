using Newtonsoft.Json;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

namespace TT_Lab.AssetData.Instance;

[ReferencesAssets]
[JsonObject(ItemTypeNameHandling = TypeNameHandling.Auto, MemberSerialization = MemberSerialization.OptIn)]
internal class CameraData : AbstractAssetData
{
    private const string AngleHint = "An angle in degrees (the game keeps 65536ths of a turn, read as signed).";
    private const string FlagsHint = "What the camera controller takes from the camera: the flags named Sets give it the angles and distance below, No Blend In cuts to it, Values Along Geometry takes the start and end values by where the target is along the line, path or spline. The rest tell the follow camera how to move: Steers keeps its probes on, Gives Target Box and Frames Instances move the point it looks at, Holds Still, Keeps Height and Only Looks At Target hold it back. Needs Running Camera and Ignores Player State say when it's taken (without the latter only while the character is on the ground), the Blends In From flags take the Blend In values while the yaw is nearer Blend In Yaw. Bit 14 is never read, bit 1 only by a switch back nothing starts. The values below are grayed out while the flags that have them read are off, they hold the tools' memory then";

    // What the derived values (a path's parameters, a spline's tangents and parameters, the boss camera's inverse matrix) were made
    // from, so the game's values are kept until the geometry changes
    private readonly Dictionary<CameraSubBase, CameraGeometry.Shape> _derivedFrom = [];

    // What most of the game's cameras have in their trigger's header (bits the game never reads) and check interval
    private const UInt32 NewTriggerHeader = 0x140000;

    public CameraData(IAsset asset) : base(asset)
    {
        Trigger = new TriggerData(asset) { CheckInterval = 0 };
        Trigger.SetHeader(NewTriggerHeader);
        TargetBoxMin = new Vector4(0, 0, 0, 1);
        TargetBoxMax = new Vector4(0, 0, 0, 1);
    }

    public CameraData(IAsset asset, Type? mainCam1T, Type? mainCam2T) : base(asset)
    {
        if (mainCam1T != null)
        {
            CameraLookAt = (CameraSubBase)Activator.CreateInstance(mainCam1T)!;
        }

        if (mainCam2T != null)
        {
            CameraPositioning = (CameraSubBase)Activator.CreateInstance(mainCam2T)!;
        }
    }

    public CameraData(IAsset asset, ITwinCamera camera) : this(asset)
    {
        SetTwinItem(camera);
    }

    [JsonProperty(Required = Required.Always)]
    [Editable]
    public TriggerData Trigger { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = FlagsHint)]
    public ITwinCamera.CameraFlags Flags { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "0 on nearly every camera of the game's levels. Second Slot makes the camera one for the character's death: it's only taken once the character died and shown while the character is dead")]
    public ITwinCamera.CameraSwitches Switches { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Blend time", Hint = "Seconds the camera takes to blend in (1, 0.7, 2 and 1.5 in the game's levels)")]
    public Single BlendTime { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "With Gives Target Box, a corner of the box the follow camera looks into: it looks at the followed object's place plus the box's middle, turned with the object unless Target Box Unturned ((0, 1.6, 0) on many cameras). The tools' memory without the flag")]
    [ReadWhen(typeof(ReadWithTargetBox), nameof(Flags))]
    public Vector4 TargetBoxMin { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The target box's other corner, with Gives Target Box. The tools' memory without the flag")]
    [ReadWhen(typeof(ReadWithTargetBox), nameof(Flags))]
    public Vector4 TargetBoxMax { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "With Frames Instances, the furthest the point the follow camera looks at moves toward the middle of the trigger's instances. The tools' memory without the flag")]
    [ReadWhen(typeof(ReadWithFraming), nameof(Flags))]
    public Single FramingDistance { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "With Frames Instances, the share of the way from the followed object to the middle of the trigger's instances the point the camera looks at moves. The tools' memory without the flag")]
    [ReadWhen(typeof(ReadWithFraming), nameof(Flags))]
    public Single FramingShare { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Editor = EditorKeys.Angle, Hint = AngleHint + " The first angle blender, probably the field of view, starts here with Sets Fov, or has it at the start of the geometry")]
    [ReadWhen(typeof(ReadWithFov), nameof(Flags))]
    public UInt32 FovStart { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Editor = EditorKeys.Angle, Hint = AngleHint + " Where the first angle blender goes with Sets Fov, or its value at the end of the geometry")]
    [ReadWhen(typeof(ReadWithFov), nameof(Flags))]
    public UInt32 FovEnd { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Editor = EditorKeys.Angle, Hint = AngleHint + " The pitch starts here with Sets Pitch (20° in the game's levels)")]
    [ReadWhen(typeof(ReadWithPitch), nameof(Flags))]
    public UInt32 PitchStart { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Editor = EditorKeys.Angle, Hint = AngleHint + " Where the pitch goes with Sets Pitch")]
    [ReadWhen(typeof(ReadWithPitch), nameof(Flags))]
    public UInt32 PitchEnd { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Editor = EditorKeys.Angle, Hint = AngleHint + " The yaw starts here with Sets Yaw (half a turn in the game's levels)")]
    [ReadWhen(typeof(ReadAsYawStart), nameof(Flags))]
    public UInt32 YawStart { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Editor = EditorKeys.Angle, Hint = AngleHint + " Where the yaw goes with Sets Yaw")]
    [ReadWhen(typeof(ReadWithYaw), nameof(Flags))]
    public UInt32 YawEnd { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Units from the target the camera starts at with Sets Distance (5, 10 and 4.5 in the game's levels), or at the start of the geometry")]
    [ReadWhen(typeof(ReadWithDistance), nameof(Flags))]
    public Single DistanceStart { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Units from the target the camera goes to with Sets Distance, or at the end of the geometry")]
    [ReadWhen(typeof(ReadWithDistance), nameof(Flags))]
    public Single DistanceEnd { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "With Sets Position Follow Rate, the share of the way a second the camera's place moves to where the camera puts it")]
    [ReadWhen(typeof(ReadWithPositionFollowRate), nameof(Flags))]
    public Single PositionFollowRate { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "With Sets Target Follow Rate, the share of the way a second the point the camera looks at moves")]
    [ReadWhen(typeof(ReadWithTargetFollowRate), nameof(Flags))]
    public Single TargetFollowRate { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Editor = EditorKeys.Angle, Hint = AngleHint + " With Sets Yaw Speed, how fast the yaw turns a second, slowed by the sine of what it has left to turn. 0 in the game's levels")]
    [ReadWhen(typeof(ReadWithYawSpeed), nameof(Flags))]
    public UInt32 YawSpeed { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Editor = EditorKeys.Angle, Hint = AngleHint + " With Blends In From Yaw, the yaw goes here instead of the yaw's range whenever it's at least as near it as Yaw Start: a camera entered from that side keeps looking that way. The pitch and distance check the same yaw")]
    [ReadWhen(typeof(ReadAsBlendInYaw), nameof(Flags))]
    public UInt32 BlendInYaw { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Editor = EditorKeys.Angle, Hint = AngleHint + " With Blends In From Pitch, the pitch goes here instead of the pitch's range while the yaw is at least as near Blend In Yaw as Yaw Start")]
    [ReadWhen(typeof(ReadWithBlendInPitch), nameof(Flags))]
    public UInt32 BlendInPitch { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "With Blends In From Distance, the distance goes here instead of the distance's range while the yaw is at least as near Blend In Yaw as Yaw Start")]
    [ReadWhen(typeof(ReadWithBlendInDistance), nameof(Flags))]
    public Single BlendInDistance { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Cameras of different groups don't replace each other while both are nonzero, 0 on most cameras")]
    public Byte Group { get; set; }

    // The game's first subtype moves the follow camera's target, the second its place (the decomp's FollowCameraTarget::TakeCamera
    // and FollowCameraPositioner::TakeCamera): every boss camera of the game is a second one
    [JsonProperty(Required = Required.AllowNull)]
    [Editable(IsConstructible = true, Hint = "The point the camera looks at, worked out from where the player is. Without one the camera looks at the player. Drawn in the viewport where its points, lines, boxes and arena can be dragged")]
    public CameraSubBase? CameraLookAt { get; set; }

    [JsonProperty(Required = Required.AllowNull)]
    [Editable(IsConstructible = true, Hint = "Where the camera stands, worked out from where the player is. Without one the camera follows the player from behind, with the pitch, yaw and distance this camera sets. Drawn in the viewport where its points, lines, boxes and arena can be dragged")]
    public CameraSubBase? CameraPositioning { get; set; }

    // The trigger reading the camera's JSON made is the camera's, copies of a camera (duplicated, placed from a prefab) too: saving one
    // looked for its references and asked the ownerless trigger for its name
    protected override void OnRead()
    {
        Trigger.SetOwner(Owner);
        KeepDerivedValues();
    }

    protected override void Dispose(Boolean disposing)
    {
        Trigger.Dispose();
    }

    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
        var camera = GetTwinItem<ITwinCamera>();
        Trigger = new TriggerData(Owner, package, variant, camera.CamTrigger, layoutId);
        Flags = camera.Flags;
        Switches = camera.Switches;
        BlendTime = camera.BlendTime;
        TargetBoxMin = CloneUtils.Clone(camera.TargetBoxMin);
        TargetBoxMax = CloneUtils.Clone(camera.TargetBoxMax);
        FramingDistance = camera.FramingDistance;
        FramingShare = camera.FramingShare;
        FovStart = camera.FovStart;
        FovEnd = camera.FovEnd;
        PitchStart = camera.PitchStart;
        PitchEnd = camera.PitchEnd;
        YawStart = camera.YawStart;
        YawEnd = camera.YawEnd;
        DistanceStart = camera.DistanceStart;
        DistanceEnd = camera.DistanceEnd;
        PositionFollowRate = camera.PositionFollowRate;
        TargetFollowRate = camera.TargetFollowRate;
        YawSpeed = camera.YawSpeed;
        BlendInYaw = camera.BlendInYaw;
        BlendInPitch = camera.BlendInPitch;
        BlendInDistance = camera.BlendInDistance;
        Group = camera.Group;
        if (camera.CameraLookAt != null)
        {
            CameraLookAt = (CameraSubBase)CloneUtils.DeepClone(camera.CameraLookAt, camera.CameraLookAt.GetType());
        }

        if (camera.CameraPositioning != null)
        {
            CameraPositioning = (CameraSubBase)CloneUtils.DeepClone(camera.CameraPositioning, camera.CameraPositioning.GetType());
        }

        KeepDerivedValues();
    }

    [OnSerializing]
    private void OnSerializing(StreamingContext context) => UpdateDerivedValues();

    private void KeepDerivedValues()
    {
        _derivedFrom.Clear();
        foreach (var camera in new[] { CameraLookAt, CameraPositioning }.OfType<CameraSubBase>())
        {
            _derivedFrom[camera] = CameraGeometry.Snapshot(camera);
        }
    }

    /// <summary>
    /// A path's parameters, a spline's tangents and parameters and the boss camera's other matrix follow the geometry edited in the
    /// inspector and the viewport, the game's values are kept until it changes
    /// </summary>
    internal void UpdateDerivedValues()
    {
        foreach (var camera in new[] { CameraLookAt, CameraPositioning }.OfType<CameraSubBase>())
        {
            var snapshot = CameraGeometry.Snapshot(camera);
            if (_derivedFrom.TryGetValue(camera, out var previous) && CameraGeometry.SameSnapshot(previous, snapshot))
            {
                continue;
            }

            CameraGeometry.UpdateDerived(camera, previous);
            _derivedFrom[camera] = CameraGeometry.Snapshot(camera);
        }
    }

    internal override void WorkOutBuiltValues()
    {
        UpdateDerivedValues();
        CameraLookAt = Written(CameraLookAt);
        CameraPositioning = Written(CameraPositioning);
        KeepDerivedValues();
        Trigger.WorkOutBuiltValues();
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        UpdateDerivedValues();
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        var trigger = Trigger.Export(factory);
        trigger.Write(writer);
        // Reposition to where TriggerScripts start since they do not exist for the camera
        writer.Flush();
        ms.Position -= 2 * 4;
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
        writer.Write((UInt32)(CameraLookAt?.GetCameraType() ?? ITwinCamera.CameraType.None));
        writer.Write((UInt32)(CameraPositioning?.GetCameraType() ?? ITwinCamera.CameraType.None));
        writer.Write(Group);
        Written(CameraLookAt)?.Write(writer);
        Written(CameraPositioning)?.Write(writer);

        writer.Flush();
        ms.Position = 0;
        return factory.GenerateCamera(ms);
    }

    // The subtype the game gets: a boss camera's world to arena matrix is its arena to world matrix's inverse (the game uses each as the
    // other's). Values put together of layers needn't be, and the derived values only follow what changes once the data is read: a copy with
    // the inverse is written then, the data stays as it was read (editors and other chunks have it too)
    private CameraSubBase? Written(CameraSubBase? camera)
    {
        if (camera is not BossCamera boss)
        {
            return camera;
        }

        var worldToArena = InverseMatrices.Written(boss.WorldToArena, boss.ArenaToWorld, out var isOwn);
        if (isOwn)
        {
            return boss;
        }

        Log.WriteLine($"The boss camera of {Owner.Name} has a world to arena matrix that isn't its arena to world matrix's inverse, the inverse is written", Log.LogType.Warning);
        var copy = (BossCamera)CloneUtils.DeepClone(boss, typeof(BossCamera));
        copy.WorldToArena = worldToArena;
        return copy;
    }

    // The camera controller only reads these with their flags (FollowCamera's taking of a camera), without them they hold the tools'
    // memory: grayed out while the flags are off
    private abstract class ReadWithFlags : ReadRule<CameraData>
    {
        protected override Boolean IsRead(CameraData owner) => IsRead(owner.Flags);

        protected abstract Boolean IsRead(ITwinCamera.CameraFlags flags);

        protected static Boolean Has(ITwinCamera.CameraFlags flags, ITwinCamera.CameraFlags wanted) => (flags & wanted) == wanted;

        // The pitch and the distance blend in by Blend In Yaw as well (NearerBlendIn compares the yaw with it and Yaw Start), each only
        // when it's set at all
        protected static Boolean BlendsIn(ITwinCamera.CameraFlags flags) =>
            Has(flags, ITwinCamera.CameraFlags.SetsYaw | ITwinCamera.CameraFlags.BlendsInFromYaw) ||
            Has(flags, ITwinCamera.CameraFlags.SetsPitch | ITwinCamera.CameraFlags.BlendsInFromPitch) ||
            Has(flags, ITwinCamera.CameraFlags.SetsDistance | ITwinCamera.CameraFlags.BlendsInFromDistance);
    }

    private sealed class ReadWithTargetBox : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.GivesTargetBox);
    }

    private sealed class ReadWithFraming : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.FramesInstances);
    }

    private sealed class ReadWithFov : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.SetsFov);
    }

    private sealed class ReadWithPitch : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.SetsPitch);
    }

    private sealed class ReadWithYaw : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.SetsYaw);
    }

    private sealed class ReadAsYawStart : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.SetsYaw) || BlendsIn(flags);
    }

    private sealed class ReadWithDistance : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.SetsDistance);
    }

    private sealed class ReadWithPositionFollowRate : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.SetsPositionFollowRate);
    }

    private sealed class ReadWithTargetFollowRate : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.SetsTargetFollowRate);
    }

    private sealed class ReadWithYawSpeed : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.SetsYawSpeed);
    }

    private sealed class ReadAsBlendInYaw : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => BlendsIn(flags);
    }

    private sealed class ReadWithBlendInPitch : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.SetsPitch | ITwinCamera.CameraFlags.BlendsInFromPitch);
    }

    private sealed class ReadWithBlendInDistance : ReadWithFlags
    {
        protected override Boolean IsRead(ITwinCamera.CameraFlags flags) => Has(flags, ITwinCamera.CameraFlags.SetsDistance | ITwinCamera.CameraFlags.BlendsInFromDistance);
    }
}
