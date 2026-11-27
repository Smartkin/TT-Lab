using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.AssetData.Cutscenes;

/// <summary>
/// A recorded cutscene as TT Lab keeps it: its length at 25 frames a second, the game object whose instance queues it (QueueObjectVideo
/// on the instance, the tracks' models its model slots, everything in the instance's space), the music, the actors (each an OGI of one of
/// the object's slots, keyed where it stands, how it's turned and whether it's shown, its body playing clips of the OGI's animations) and
/// the camera's shots. Positions are in the queuing instance's space, turns and the field of view in degrees. The build bakes it into
/// the game's parts (<see cref="CutsceneBaker"/>)
/// </summary>
[ReferencesAssets]
internal sealed class CutsceneData : AbstractAssetData
{
    public const Int32 FramesPerSecond = TwinCutscene.FramesPerSecond;

    /// <summary>
    /// The frames a cutscene can be written with, its count is 16 bits (<see cref="TwinCutscene.WrittenFrames"/> gives a length of whole parts
    /// one more)
    /// </summary>
    public const Int32 MostFrames = UInt16.MaxValue;

    public const Int32 MostActors = TwinCutscene.MostTracks;
    public const Int32 MostShots = TwinCutsceneCameraTrack.MostShots;

    // The game's follow camera's lens (g_DefaultFov), what most of its cameras keep
    public const Single DefaultFieldOfView = 45.0f;

    [JsonConstructor]
    internal CutsceneData() : base(null!)
    {
    }

    public CutsceneData(IAsset asset) : base(asset)
    {
    }

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Length", Hint = "The cutscene's frames, 25 a second: the game ends it once its clock gets there. The build writes it in parts of 150 frames")]
    [EditorParam(EditorParams.TextFieldNumberRange, new[] { 1, MostFrames })]
    public Int32 Frames { get; set; } = FramesPerSecond * 5;

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Queuing object", Hint = "The game object whose instance queues the cutscene: the actors play its model slots and everything is placed in its instance's space")]
    [EditorParam(EditorParams.BrowseType, typeof(GameObject))]
    [EditorParam(EditorParams.IncludeEmpty, true)]
    [OnReferenceDeleted(DeletedReferenceAction.Clear)]
    public LabURI QueuingObject { get; set; } = LabURI.Empty;

    /// <summary>
    /// The chunk the editor plays the cutscene in, never built
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    // The editor shows the chunk of a graph of its own: the cutscene's document doesn't edit it
    [Editable(Caption = "Preview chunk", Hint = "The chunk the editor shows the cutscene in. Nothing of it is built", MaxLinkGraphDepth = 1)]
    [EditorParam(EditorParams.BrowseType, typeof(LevelChunk))]
    [EditorParam(EditorParams.IncludeEmpty, true)]
    [OnReferenceDeleted(DeletedReferenceAction.Clear)]
    public LabURI PreviewChunk { get; set; } = LabURI.Empty;

    /// <summary>
    /// The instance of the preview chunk the editor plays the cutscene at, never built
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Preview instance", Hint = "The queuing object's instance in the preview chunk the editor plays the cutscene at. Nothing of it is built")]
    [EditorParam(EditorParams.BrowseType, typeof(ObjectInstance))]
    [EditorParam(EditorParams.IncludeEmpty, true)]
    [OnReferenceDeleted(DeletedReferenceAction.Clear)]
    public LabURI PreviewInstance { get; set; } = LabURI.Empty;

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "What plays while the cutscene does, packed with its number into QueueObjectVideo's word")]
    public CutsceneMusic Music { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Plays once", Hint = "The queuing instance remembers the cutscene played to its end (its persistent flag) and its script doesn't play it again until a new game. Restarting from a checkpoint while it plays skips it too: the game doesn't start the flagged instance's script again")]
    public Boolean PlaysOnce { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The models the cutscene moves, a track each: the game has room for 32. An actor whose OGI is deleted goes")]
    [EditorParam(EditorParams.MaxCount, MostActors)]
    [OnReferenceDeleted(DeletedReferenceAction.Remove)]
    public List<CutsceneActor> Actors { get; set; } = [];

    [JsonProperty(Required = Required.Always)]
    [Editable]
    public CutsceneCamera Camera { get; set; } = new();

    /// <summary>
    /// The parts of the game's files an unpacked cutscene was made of, written back while the cutscene is what it was unpacked as
    /// </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public CutsceneKeptFile? Kept { get; set; }

    /// <summary>
    /// The frames the game's files have: a length of whole parts gets a frame more (<see cref="TwinCutscene.WrittenFrames"/>)
    /// </summary>
    public Int32 WrittenFrames => TwinCutscene.WrittenFrames(Math.Max(Frames, 1));

    /// <summary>
    /// QueueObjectVideo's word of the cutscene of the number: the number and the music's settings, TT Lab's bit set
    /// </summary>
    public Int32 WordOf(Int32 number)
    {
        return new TwinCutsceneWord
        {
            Number = number,
            Track = Music.HasTrack ? Music.Track : null,
            Loops = Music.HasTrack && Music.Loops,
            PlaysOn = Music.HasTrack && Music.PlaysOn
        }.Pack();
    }

    /// <summary>
    /// The SHA-256 of the number and everything the game's files are made of, in hex: the data's JSON without what they don't hold (the kept
    /// file, the music and plays once, which QueueObjectVideo's word and the scripts have, the preview, the actors' and shots' names, the kept
    /// clips' bytes, taken as they are), and of each actor what baking reads of its slot and OGI: the queuing object's OGI in the slot, the
    /// OGI's joints (their count, rest poses and additional rotations), whether it gets an animator, its blend skin's shapes, and every clip's
    /// animation (a kept clip's bytes, the OGI's animation of a clip's ID as a build reads it). The objects and OGIs are read through the
    /// asset manager, so a build depends on them. An unpacked cutscene's parts are written back while it's what it was unpacked as
    /// (<see cref="CutsceneKeptFile.DataHash"/>)
    /// </summary>
    public String FilesHashOf(Int32 number)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendText(sha, number.ToString(CultureInfo.InvariantCulture));
        AppendText(sha, JsonConvert.SerializeObject(this, FilesSettings));
        var assets = AssetManager.Get();
        var slots = QueuingObject != LabURI.Empty && assets.DoesAssetExist(QueuingObject) && assets.GetAsset(QueuingObject) is GameObject queuing
            ? ((IAsset)queuing).GetData<GameObjectData>().ModelSlots
            : null;
        foreach (var actor in Actors)
        {
            AppendText(sha, slots == null ? "no queuing object" : actor.ModelSlot >= 0 && actor.ModelSlot < slots.Count ? slots[actor.ModelSlot].Ogi.ToString() : $"past {slots.Count}");
            var ogi = actor.Ogi != LabURI.Empty && assets.DoesAssetExist(actor.Ogi) ? assets.GetAsset(actor.Ogi).GetData<OGIData>() : null;
            AppendOgi(sha, ogi);
            foreach (var clip in actor.Clips)
            {
                AppendBytes(sha, clip.Kept ?? ogi?.Animations.FirstOrDefault(animation => animation.ID == clip.Animation)?.GetItemSource());
            }
        }

        return Convert.ToHexString(sha.GetHashAndReset());
    }

    // The data's JSON without what the game's files don't hold and without the kept clips' bytes, which are hashed as they are
    private static readonly JsonSerializerSettings FilesSettings = new() { ContractResolver = new FilesContract() };

    private sealed class FilesContract : Newtonsoft.Json.Serialization.DefaultContractResolver
    {
        protected override Newtonsoft.Json.Serialization.JsonProperty CreateProperty(System.Reflection.MemberInfo member, MemberSerialization memberSerialization)
        {
            var property = base.CreateProperty(member, memberSerialization);
            var unwritten = member.DeclaringType == typeof(CutsceneData) && member.Name is nameof(Kept) or nameof(Music) or nameof(PlaysOnce) or nameof(PreviewChunk) or nameof(PreviewInstance)
                            || (member.DeclaringType == typeof(CutsceneActor) || member.DeclaringType == typeof(CutsceneShot)) && member.Name == nameof(CutsceneActor.Name)
                            || member.DeclaringType == typeof(CutsceneClip) && member.Name == nameof(CutsceneClip.Kept);
            if (unwritten)
            {
                property.ShouldSerialize = _ => false;
            }

            return property;
        }
    }

    // What baking reads of an OGI: its joints' count, rest poses and additional rotations, whether it gets an animator and its blend skin's shapes
    private static void AppendOgi(IncrementalHash sha, OGIData? ogi)
    {
        if (ogi == null)
        {
            AppendText(sha, "no OGI");
            return;
        }

        Int32 shapes;
        try
        {
            shapes = CutsceneBaker.ShapesOf(ogi);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or ArgumentException)
        {
            shapes = -1;
        }

        sha.AppendData(BitConverter.GetBytes(ogi.Joints.Count));
        sha.AppendData(BitConverter.GetBytes(ogi.GetsAnimator));
        sha.AppendData(BitConverter.GetBytes(shapes));
        foreach (var joint in ogi.Joints)
        {
            foreach (var vector in new[] { joint.LocalTranslation, joint.LocalRotation, joint.AdditionalAnimationRotation })
            {
                foreach (var value in new[] { vector.X, vector.Y, vector.Z, vector.W })
                {
                    sha.AppendData(BitConverter.GetBytes(BitConverter.SingleToInt32Bits(value)));
                }
            }
        }
    }

    private static void AppendText(IncrementalHash sha, string text) => AppendBytes(sha, Encoding.UTF8.GetBytes(text));

    private static void AppendBytes(IncrementalHash sha, Byte[]? bytes)
    {
        sha.AppendData(BitConverter.GetBytes(bytes?.Length ?? -1));
        sha.AppendData(bytes ?? []);
    }

    protected override void Dispose(Boolean disposing)
    {
        Actors = [];
        Camera = new CutsceneCamera();
        Kept = null;
    }

    // A cutscene of the disc's parts, once its version's other assets are written and merged (CreationWriter.WriteUnpackedCutscenes)
    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
        if (Owner is Assets.Cutscenes.Cutscene { Unpacked: { } unpacked } cutscene)
        {
            CutsceneUnpacking.Fill(this, cutscene, unpacked);
        }
    }

    // The game's files of a cutscene are its parts, which the build writes (CutsceneBuild)
    public override ITwinItem Export(ITwinItemFactory factory)
    {
        throw new NotSupportedException($"{Owner.Name} is written as the parts of its file, a cutscene is no item of a chunk's");
    }
}

/// <summary>
/// What plays while the cutscene does: a track of the version's music bank or none, looping or not, faded out at the end or playing on. The
/// level's own music plays on under it, at a quarter of its volume while a script's CutsceneStart holds (the game can't pause one music slot
/// and go on with it later, only fade it out and start it over)
/// </summary>
[JsonObject(MemberSerialization = MemberSerialization.OptIn)]
internal sealed class CutsceneMusic
{
    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Has a track", Hint = "Without a track the cutscene starts as soon as its file is read and asks nothing of the music")]
    public Boolean HasTrack { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The track of the version's music bank, by its index")]
    [EditorParam(EditorParams.TextFieldNumberRange, new[] { 0, TwinCutsceneWord.MostTracks - 1 })]
    public Int32 Track { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The track plays again from its start once it ends")]
    public Boolean Loops { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Plays on", Hint = "The track goes on after the cutscene's end instead of fading out")]
    public Boolean PlaysOn { get; set; }
}

/// <summary>
/// How a channel goes from a key to the next
/// </summary>
internal enum CutsceneInterpolation
{
    /// <summary>
    /// It keeps the key's value up to the next key
    /// </summary>
    Constant,
    /// <summary>
    /// It goes straight to the next key's value
    /// </summary>
    Linear,
    /// <summary>
    /// It eases along a curve through the keys (an automatic Bézier, flat at the first and last key and where it turns, never past a key)
    /// </summary>
    Smooth
}

/// <summary>
/// A channel's value at a frame of the timeline
/// </summary>
[JsonObject(MemberSerialization = MemberSerialization.OptIn)]
internal sealed class CutsceneKey
{
    [JsonProperty(Required = Required.Always)]
    [Editable]
    public Int32 Frame { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable]
    public Single Value { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "How the channel goes from this key to the next")]
    public CutsceneInterpolation Interpolation { get; set; } = CutsceneInterpolation.Smooth;
}

/// <summary>
/// One value over the timeline, its keys: before the first and after the last the channel holds their values, a channel without keys its
/// default
/// </summary>
[JsonObject(MemberSerialization = MemberSerialization.OptIn)]
internal sealed class CutsceneChannel
{
    [JsonProperty(Required = Required.Always)]
    [Editable]
    public List<CutsceneKey> Keys { get; set; } = [];

    public CutsceneChannel()
    {
    }

    public CutsceneChannel(params CutsceneKey[] keys)
    {
        Keys = [..keys];
    }

    /// <summary>
    /// A channel of one key at the start
    /// </summary>
    public static CutsceneChannel Of(Single value) => new(new CutsceneKey { Frame = 0, Value = value });

    /// <summary>
    /// The channel's value at a frame (a share of the way to the next one too), the value given without keys. Keys of the same frame: the
    /// last one counts
    /// </summary>
    /// <param name="steps">Every key keeps its value up to the next one whatever its interpolation (visibility)</param>
    public Single ValueAt(Double frame, Single none, Boolean steps = false)
    {
        var keys = Sorted();
        if (keys.Count == 0)
        {
            return none;
        }

        if (frame <= keys[0].Frame)
        {
            return keys[0].Value;
        }

        if (frame >= keys[^1].Frame)
        {
            return keys[^1].Value;
        }

        var index = keys.FindLastIndex(key => key.Frame <= frame);
        var from = keys[index];
        var to = keys[index + 1];
        var span = (Double)(to.Frame - from.Frame);
        var t = (frame - from.Frame) / span;
        var interpolation = steps ? CutsceneInterpolation.Constant : from.Interpolation;
        switch (interpolation)
        {
            case CutsceneInterpolation.Constant:
                return from.Value;
            case CutsceneInterpolation.Linear:
                return (Single)(from.Value + (to.Value - from.Value) * t);
            default:
                // Hermite of the automatic slopes, the Bézier whose handles are a third of the way along them
                var t2 = t * t;
                var t3 = t2 * t;
                var value = (2 * t3 - 3 * t2 + 1) * from.Value + (t3 - 2 * t2 + t) * span * SlopeAt(keys, index)
                            + (-2 * t3 + 3 * t2) * to.Value + (t3 - t2) * span * SlopeAt(keys, index + 1);
                return (Single)value;
        }
    }

    // The keys in their frames' order, one a frame (the last one written of a frame)
    private List<CutsceneKey> Sorted()
    {
        var keys = new List<CutsceneKey>(Keys.Count);
        foreach (var key in Keys.Select((key, order) => (key, order)).OrderBy(entry => entry.key.Frame).ThenBy(entry => entry.order).Select(entry => entry.key))
        {
            if (keys.Count > 0 && keys[^1].Frame == key.Frame)
            {
                keys[^1] = key;
                continue;
            }

            keys.Add(key);
        }

        return keys;
    }

    // A key's slope a frame: flat at the ends and where the keys turn, else the slope between its neighbours kept within three times the
    // slopes on either side (Fritsch and Carlson's), so a smooth curve never goes past a key
    private static Double SlopeAt(IReadOnlyList<CutsceneKey> keys, Int32 index)
    {
        if (index <= 0 || index >= keys.Count - 1)
        {
            return 0;
        }

        var before = (Double)(keys[index].Value - keys[index - 1].Value) / (keys[index].Frame - keys[index - 1].Frame);
        var after = (Double)(keys[index + 1].Value - keys[index].Value) / (keys[index + 1].Frame - keys[index].Frame);
        if (before * after <= 0)
        {
            return 0;
        }

        var slope = (Double)(keys[index + 1].Value - keys[index - 1].Value) / (keys[index + 1].Frame - keys[index - 1].Frame);
        var most = 3 * Math.Min(Math.Abs(before), Math.Abs(after));
        return Math.Sign(slope) * Math.Min(Math.Abs(slope), most);
    }
}

/// <summary>
/// A model the cutscene moves: an OGI the queuing object has in one of its model slots, where it stands and how it's turned (the
/// queuing instance's space, degrees about X, then Y, then Z like an instance's), whether it's shown, and the clips of the OGI's animations
/// its body plays
/// </summary>
[ReferencesAssets]
[JsonObject(MemberSerialization = MemberSerialization.OptIn)]
internal sealed class CutsceneActor
{
    [JsonProperty(Required = Required.Always)]
    [Editable]
    public String Name { get; set; } = string.Empty;

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "OGI", Hint = "The model the actor is, which the queuing object has in the model slot below")]
    [EditorParam(EditorParams.BrowseType, typeof(OGI))]
    [OnReferenceDeleted(DeletedReferenceAction.Clear)]
    public LabURI Ogi { get; set; } = LabURI.Empty;

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Model slot", Hint = "The queuing object's model slot the game plays the actor through: a playable character's first model takes the character over, any other is a copy made for the cutscene. -1 while the cutscene has no queuing object, which gets the actors' models in its slots once it's given")]
    public Int32 ModelSlot { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable]
    public CutsceneChannel X { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable]
    public CutsceneChannel Y { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable]
    public CutsceneChannel Z { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Turn X", Hint = "Degrees about X, turned first")]
    public CutsceneChannel TurnX { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Turn Y", Hint = "Degrees about Y, turned after X")]
    public CutsceneChannel TurnY { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Turn Z", Hint = "Degrees about Z, turned last")]
    public CutsceneChannel TurnZ { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "1 shows the actor, 0 hides it, always stepping from a key to the next. Without keys it's shown")]
    public CutsceneChannel Visible { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The OGI's animations the actor's body plays, crossfading where they overlap; where none plays it holds the last pose")]
    public List<CutsceneClip> Clips { get; set; } = [];
}

/// <summary>
/// An animation an actor's body plays: one of its OGI's by its ID, from a frame of the timeline for as long as its length, at the animation's
/// own rate, trimmed at both ends and looping past them. Where clips overlap the later one fades in over the overlap
/// </summary>
[JsonObject(MemberSerialization = MemberSerialization.OptIn)]
internal sealed class CutsceneClip
{
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The ID of one of the OGI's animations")]
    public UInt32 Animation { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The timeline's frame it starts at")]
    public Int32 Start { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The timeline's frames it plays for: past its trimmed animation's end it plays it again from the trimmed start")]
    public Int32 Length { get; set; } = 1;

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Trim start", Hint = "The animation's frames left out at its start")]
    public Int32 TrimStart { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Trim end", Hint = "The animation's frames left out at its end")]
    public Int32 TrimEnd { get; set; }

    /// <summary>
    /// Joints and blend shapes kept in the cutscene instead of an animation of the OGI's (an unpacked cutscene's that no animation has):
    /// what <see cref="AnimationData.GetItemSource"/> gives, its frames, its rate, its main and facial data. None for a clip of the OGI's
    /// animation
    /// </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public Byte[]? Kept { get; set; }

    public Int32 End => Start + Math.Max(Length, 0);

    /// <summary>
    /// The animation the clip keeps, none for one of the OGI's
    /// </summary>
    public AnimationData? KeptAnimation()
    {
        if (Kept == null)
        {
            return null;
        }

        using var reader = new BinaryReader(new MemoryStream(Kept));
        var animation = new AnimationData { ID = Animation, TotalFrames = reader.ReadUInt16(), DefaultFPS = reader.ReadByte() };
        animation.MainAnimation.Read(reader, Kept.Length);
        animation.FacialAnimation.Read(reader, Kept.Length);
        return animation;
    }
}

/// <summary>
/// The cutscene's camera: its shots, each from the cut it starts at to the next one
/// </summary>
[JsonObject(MemberSerialization = MemberSerialization.OptIn)]
internal sealed class CutsceneCamera
{
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The camera's shots, each keyed on its own: the first plays from the start, every other from the cut at its start frame. The game has room for 255")]
    [EditorParam(EditorParams.MaxCount, CutsceneData.MostShots)]
    public List<CutsceneShot> Shots { get; set; } = [];

    /// <summary>
    /// The shots in the order the game plays them (by their start, the first from the cutscene's start whatever its start says), with the
    /// frame each one starts at
    /// </summary>
    public IReadOnlyList<(CutsceneShot Shot, Int32 Start)> InOrder()
    {
        var shots = Shots.Select((shot, order) => (shot, order)).OrderBy(entry => entry.shot.Start).ThenBy(entry => entry.order).Select(entry => entry.shot).ToList();
        return shots.Select((shot, index) => (shot, index == 0 ? 0 : shot.Start)).ToList();
    }
}

/// <summary>
/// A shot of the camera: where it is (the queuing instance's space), how it's turned (degrees about X, then Y, then Z; it looks along its
/// turn's Z) and its field of view in degrees, keyed on the timeline
/// </summary>
[JsonObject(MemberSerialization = MemberSerialization.OptIn)]
internal sealed class CutsceneShot
{
    [JsonProperty(Required = Required.Always)]
    [Editable]
    public String Name { get; set; } = string.Empty;

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The timeline's frame the cut to the shot is at")]
    public Int32 Start { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable]
    public CutsceneChannel X { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable]
    public CutsceneChannel Y { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable]
    public CutsceneChannel Z { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Turn X", Hint = "Degrees about X, turned first")]
    public CutsceneChannel TurnX { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Turn Y", Hint = "Degrees about Y, turned after X")]
    public CutsceneChannel TurnY { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Turn Z", Hint = "Degrees about Z, turned last")]
    public CutsceneChannel TurnZ { get; set; } = new();

    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Field of view", Hint = "Degrees, the game's follow camera has 45")]
    public CutsceneChannel FieldOfView { get; set; } = new();
}

/// <summary>
/// What an unpacked cutscene's file was: its parts' bytes, written as they are while the cutscene's values the files hold are what unpacking
/// made of them and its number the one it had (<see cref="CutsceneData.FilesHashOf"/>), whatever a bake of them would give or refuse
/// </summary>
[JsonObject(MemberSerialization = MemberSerialization.OptIn)]
internal sealed class CutsceneKeptFile
{
    [JsonProperty(Required = Required.Always)]
    public List<Byte[]> Parts { get; set; } = [];

    [JsonProperty(Required = Required.Always)]
    public String DataHash { get; set; } = string.Empty;
}
