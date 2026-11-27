using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.AssetResolvers;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;

namespace TT_Lab.AssetData.Cutscenes;

/// <summary>
/// What an unpacked cutscene is made of (<see cref="CutsceneResolver"/>, <see cref="Cutscene.Unpacked"/>): its parts joined into one timeline,
/// the game's clock putting frame f at row f % 150 of part f / 150 (each part's row past its frames read with the next part's first), the
/// length the frames the files have (a length of whole parts of TT Lab's has its extra frame taken off). Every track is a linear key on
/// every frame it has (one key for a value that never changes), turns and the field of view in degrees, visibility constant keys where it
/// changes; the shots start at the cuts (where they rise above 0), each keyed over the frames it's on (the frame before its cut on). The
/// queuing object, the music and the preview chunk are the first script's queuing the number, an actor's OGI the queuing object's in the
/// track's slot. An actor's body is a clip of one of its OGI's animations from the start where baking it gives the part files' joints and
/// blend shapes exactly (no clip, one looping to the end, one played once), else a clip kept in the cutscene for each part, the part's own
/// data played the game's way (<see cref="CutsceneBaker.KeptFramesPerSecond"/>). The disc's parts are kept with the hash of what the
/// cutscene was unpacked as, which a build writes back while it's still that, unbaked (<see cref="CutsceneData.Kept"/>)
/// </summary>
internal static class CutsceneUnpacking
{
    private const Int32 PartLength = TwinCutscene.PartLength;

    /// <summary>
    /// The music of QueueObjectVideo's word: TT Lab's settings, the retail game's track 1 faded out at the end, a track of nothing without a word
    /// </summary>
    public static CutsceneMusic MusicOf(Int32? word)
    {
        if (word is not { } given)
        {
            return new CutsceneMusic { HasTrack = true, Track = TwinCutsceneWord.RetailTrack };
        }

        var decoded = TwinCutsceneWord.Decode(given);
        return new CutsceneMusic
        {
            HasTrack = decoded.Track != null,
            Track = decoded.Track ?? 0,
            Loops = decoded.Loops,
            PlaysOn = decoded.PlaysOn
        };
    }

    /// <summary>
    /// Fills the data of an unpacked cutscene, reading its queuing object's and OGIs' data, and keeps its parts with the hash of what it's made
    /// of. Parts that don't make a cutscene the game plays as one (<see cref="UnpackedCutscene.Problem"/>), or that don't read into one, make a
    /// cutscene of nothing but them, built back as they are while it's unedited: never one half made
    /// </summary>
    public static void Fill(CutsceneData data, Cutscene owner, UnpackedCutscene unpacked)
    {
        var bytes = unpacked.ReadParts();
        if (unpacked.Problem != null)
        {
            KeepAsTheyAre(data, owner, unpacked, unpacked.Problem, bytes);
            return;
        }

        CutsceneData made;
        try
        {
            made = Make(owner, unpacked, bytes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            KeepAsTheyAre(data, owner, unpacked, $"{TwinCutscene.Folder}\\{TwinCutscene.FileName(unpacked.Number, 0)} doesn't read into a cutscene ({ex.Message})", bytes);
            return;
        }

        data.Frames = made.Frames;
        data.QueuingObject = made.QueuingObject;
        data.Music = made.Music;
        data.PlaysOnce = made.PlaysOnce;
        data.PreviewChunk = made.PreviewChunk;
        data.PreviewInstance = made.PreviewInstance;
        data.Camera = made.Camera;
        data.Actors = made.Actors;
        data.Kept = made.Kept;
        WarnIfRefused(data, owner, unpacked.Number);
    }

    // The whole cutscene of the parts, hashed as a build reads it (its data's JSON read again)
    private static CutsceneData Make(Cutscene owner, UnpackedCutscene unpacked, List<Byte[]> bytes)
    {
        var parts = bytes.Select(TwinCutscene.FromBytes).ToList();
        var timeline = new Timeline(parts);
        var assets = AssetManager.Get();
        var name = owner.Name;
        var queuing = unpacked.Queue?.Object is { } queuer && assets.DoesAssetExist(queuer) && assets.GetAsset(queuer) is GameObject gameObject ? gameObject : null;
        if (unpacked.Queue == null)
        {
            Log.WriteLine($"No script of the disc queues cutscene {unpacked.Number}: {name} has no queuing object", Log.LogType.Warning);
        }
        else if (queuing == null)
        {
            Log.WriteLine($"No object runs {unpacked.Queue.Describe()}, which queues cutscene {unpacked.Number}: {name} has no queuing object", Log.LogType.Warning);
        }

        var data = new CutsceneData(owner);
        var shots = Shots(timeline, name);
        data.Frames = LengthOf(timeline.Written, shots);
        data.QueuingObject = queuing?.URI ?? LabURI.Empty;
        data.Music = MusicOf(unpacked.Queue?.Word);
        (data.PreviewChunk, data.PreviewInstance) = PreviewOf(owner, unpacked.Queue, queuing);
        // The persistent flag the editor's Plays once gives the queuing instance (the template ends at once when it's set): it came back off
        data.PlaysOnce = data.PreviewInstance != LabURI.Empty &&
                         (assets.GetAssetData<TT_Lab.AssetData.Instance.ObjectInstanceData>(data.PreviewInstance).StateFlags & CutsceneFiles.PlaysOnceFlags) == CutsceneFiles.PlaysOnceFlags;
        data.Camera = new CutsceneCamera { Shots = shots };
        var slots = queuing == null ? [] : ((IAsset)queuing).GetData<GameObjectData>().ModelSlots;
        data.Actors = Enumerable.Range(0, parts[0].InstanceTracks.Count).Select(track => Actor(timeline, track, slots, data.Frames)).ToList();
        data.Kept = new CutsceneKeptFile { Parts = bytes, DataHash = ((CutsceneData)data.CopyFor(owner)).FilesHashOf(unpacked.Number) };
        return data;
    }

    // A cutscene of the disc's parts alone: its length the files' (none read, a frame), the queuing object and music of the script queuing it,
    // no actors and no shots, written back as it is while it's unedited
    public static void KeepAsTheyAre(CutsceneData data, Cutscene owner, UnpackedCutscene unpacked, string why, List<Byte[]>? read = null)
    {
        var bytes = read ?? unpacked.ReadParts();
        Log.WriteLine($"{why}: {owner.Name} keeps the disc's parts as they are, built back as the disc has them while it's unedited", Log.LogType.Warning);
        Int32 frames;
        try
        {
            frames = TwinCutscene.FromBytes(bytes[0]).Frames;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
        {
            frames = 1;
        }

        var assets = AssetManager.Get();
        data.Frames = Math.Max(frames, 1);
        data.QueuingObject = unpacked.Queue?.Object is { } queuer && assets.DoesAssetExist(queuer) && assets.GetAsset(queuer) is GameObject ? queuer : LabURI.Empty;
        data.Music = MusicOf(unpacked.Queue?.Word);
        data.PlaysOnce = false;
        data.PreviewChunk = LabURI.Empty;
        data.PreviewInstance = LabURI.Empty;
        data.Camera = new CutsceneCamera();
        data.Actors = [];
        data.Kept = new CutsceneKeptFile { Parts = bytes, DataHash = ((CutsceneData)data.CopyFor(owner)).FilesHashOf(unpacked.Number) };
    }

    // Unedited, the disc's parts are built whatever they hold; edited, they're baked, which the game's limits can refuse
    private static void WarnIfRefused(CutsceneData data, Cutscene owner, Int32 number)
    {
        try
        {
            CutsceneBaker.Bake(data, number);
        }
        catch (InvalidOperationException ex)
        {
            Log.WriteLine($"{owner.Name} is built as the disc has it while it's unedited, edited the build refuses it until it's fixed: {ex.Message}", Log.LogType.Warning);
        }
    }

    // The files' frames, TT Lab's length of whole parts without the frame it writes more (TwinCutscene.WrittenFrames) unless a shot starts there
    private static Int32 LengthOf(Int32 written, IReadOnlyList<CutsceneShot> shots)
    {
        var length = written > PartLength && (written - 1) % PartLength == 0 ? written - 1 : written;
        return shots.Any(shot => shot.Start >= length) ? written : length;
    }

    // The chunk the first script queuing it is in and its first instance of the queuing object there, of the cutscene's version
    private static (LabURI Chunk, LabURI Instance) PreviewOf(IAsset cutscene, CutsceneQueue? queue, GameObject? queuing)
    {
        if (queue == null || ProjectContext.Current is not TT_Lab.Project.Project project)
        {
            return (LabURI.Empty, LabURI.Empty);
        }

        var assets = project.AssetManager;
        var version = project.VersionOf(cutscene);
        var path = PathOf(queue.ChunkPath);
        var chunk = assets.GetAllAssetsOf<LevelChunk>().Where(candidate => PathOf(candidate.AdditionalPath) == path && project.VersionOf(candidate) == version)
            .OrderBy(candidate => candidate.URI.ToString(), StringComparer.Ordinal).FirstOrDefault();
        if (chunk == null)
        {
            return (LabURI.Empty, LabURI.Empty);
        }

        var instance = queuing == null
            ? null
            : assets.GetAllAssetsOf<ObjectInstance>().Where(candidate => PathOf(candidate.Chunk) == path && project.VersionOf(candidate) == version && candidate.References.Contains(queuing.URI))
                .OrderBy(candidate => candidate.URI.ToString(), StringComparer.Ordinal).FirstOrDefault();
        return (chunk.URI, instance?.URI ?? LabURI.Empty);
    }

    private static string PathOf(string? chunkPath) => (chunkPath ?? string.Empty).Replace('\\', '/').ToLowerInvariant();

    // Every shot of the camera's track: the first from the start, the next ones from the frames the cuts rise above 0 at, each keyed over the
    // frames it's on and the one before its cut, which the game blends from. Shots no cut gets to never play and cuts past the last shot cut
    // to nothing, both are left out
    private static List<CutsceneShot> Shots(Timeline timeline, string name)
    {
        var count = timeline.Parts[0].Camera.Shots.Count;
        var cuts = new List<Int32>();
        var previous = 0.0f;
        for (var frame = 0; frame < timeline.Written; frame++)
        {
            var cut = timeline.ValuesAt<Int16>(frame, part => part.Camera.Cuts) is { Length: > 0 } values ? (Single)values[0] : 0.0f;
            if (frame > 0 && cut > 0 && previous <= 0)
            {
                cuts.Add(frame);
            }

            previous = cut;
        }

        if (count == 0)
        {
            Log.WriteLine($"{name}'s camera has no shot", Log.LogType.Warning);
            return [];
        }

        if (cuts.Count >= count)
        {
            Log.WriteLine($"{name}'s camera cuts {cuts.Count} times to its {count - 1} shots after the first: the cuts past them are left out", Log.LogType.Warning);
            cuts = cuts.Take(count - 1).ToList();
        }
        else if (cuts.Count < count - 1)
        {
            Log.WriteLine($"{name}'s camera has {count} shots and cuts {cuts.Count} times: the {count - 1 - cuts.Count} shots no cut gets to are left out", Log.LogType.Warning);
        }

        var shots = new List<CutsceneShot>();
        for (var index = 0; index <= cuts.Count; index++)
        {
            var start = index == 0 ? 0 : cuts[index - 1];
            var from = Math.Max(start - 1, 0);
            var to = index < cuts.Count ? cuts[index] - 1 : timeline.Written;
            var rows = Enumerable.Range(from, to - from + 1).Select(frame => (frame, values: timeline.FloatsAt(frame, part => part.Camera.Shots[index]))).ToList();
            shots.Add(new CutsceneShot
            {
                Name = $"Shot {index + 1}",
                Start = start,
                X = Channel(rows, 0, start, timeline.Written, 0),
                Y = Channel(rows, 1, start, timeline.Written, 0),
                Z = Channel(rows, 2, start, timeline.Written, 0),
                TurnX = Channel(rows, 3, start, timeline.Written, 0, degrees: true),
                TurnY = Channel(rows, 4, start, timeline.Written, 0, degrees: true),
                TurnZ = Channel(rows, 5, start, timeline.Written, 0, degrees: true),
                FieldOfView = Channel(rows, 6, start, timeline.Written, CutsceneBaker.Radians(CutsceneData.DefaultFieldOfView), degrees: true)
            });
        }

        return shots;
    }

    private static CutsceneActor Actor(Timeline timeline, Int32 track, IReadOnlyList<ModelSlot> slots, Int32 frames)
    {
        var first = timeline.Parts[0].InstanceTracks[track];
        var slot = first.ModelSlot;
        var assets = AssetManager.Get();
        var ogi = slot < slots.Count && slots[slot].Ogi is { } uri && uri != LabURI.Empty && assets.DoesAssetExist(uri) ? assets.GetAsset(uri) : null;
        var rows = Enumerable.Range(0, timeline.Written + 1).Select(frame => (frame, values: timeline.FloatsAt(frame, part => part.InstanceTracks[track].Values))).ToList();
        return new CutsceneActor
        {
            Name = ogi?.Alias ?? $"Model slot {slot}",
            Ogi = ogi?.URI ?? LabURI.Empty,
            ModelSlot = slot,
            X = Channel(rows, 0, 0, timeline.Written, 0),
            Y = Channel(rows, 1, 0, timeline.Written, 0),
            Z = Channel(rows, 2, 0, timeline.Written, 0),
            TurnX = Channel(rows, 3, 0, timeline.Written, 0, degrees: true),
            TurnY = Channel(rows, 4, 0, timeline.Written, 0, degrees: true),
            TurnZ = Channel(rows, 5, 0, timeline.Written, 0, degrees: true),
            Visible = Visibility(rows),
            Clips = Clips(timeline, track, ogi?.GetData<OGIData>(), frames)
        };
    }

    // A linear key on every frame of the rows, one key (at the frame given) for a value whose bits never change; the row of the frame past
    // the cutscene's last, which the game reads during its last, only when it isn't the last frame's value
    private static CutsceneChannel Channel(IReadOnlyList<(Int32 Frame, Single[]? Values)> rows, Int32 channel, Int32 single, Int32 written, Single none, bool degrees = false)
    {
        var values = rows.Select(row => (row.Frame, Value: row.Values is { } given && channel < given.Length ? given[channel] : none)).ToList();
        if (values.Count > 1 && values[^1].Frame == written && Same(values[^1].Value, values[^2].Value))
        {
            values.RemoveAt(values.Count - 1);
        }

        if (values.All(value => Same(value.Value, values[0].Value)))
        {
            values = [(single, values.Count == 0 ? none : values[0].Value)];
        }

        return new CutsceneChannel([..values.Select(value => new CutsceneKey
        {
            Frame = value.Frame, Value = degrees ? DegreesOf(value.Value) : value.Value, Interpolation = CutsceneInterpolation.Linear
        })]);
    }

    // Shown above a half, a constant key where it changes
    private static CutsceneChannel Visibility(IReadOnlyList<(Int32 Frame, Single[]? Values)> rows)
    {
        var keys = new List<CutsceneKey>();
        foreach (var (frame, values) in rows)
        {
            var shown = values is not { Length: > 6 } || values[6] > 0.5f ? 1.0f : 0.0f;
            if (keys.Count == 0 || !Same(keys[^1].Value, shown))
            {
                keys.Add(new CutsceneKey { Frame = frame, Value = shown, Interpolation = CutsceneInterpolation.Constant });
            }
        }

        return new CutsceneChannel([..keys]);
    }

    private static bool Same(Single first, Single second) => BitConverter.SingleToInt32Bits(first) == BitConverter.SingleToInt32Bits(second);

    /// <summary>
    /// Degrees that bake into the radians given, bit for bit where a float near them does (<see cref="CutsceneBaker.Radians"/>)
    /// </summary>
    public static Single DegreesOf(Single radians)
    {
        var degrees = (Single)(radians * 180.0 / Math.PI);
        if (!Single.IsFinite(degrees) || Same(CutsceneBaker.Radians(degrees), radians))
        {
            return degrees;
        }

        var bits = BitConverter.SingleToInt32Bits(degrees);
        for (var step = 1; step <= 16; step++)
        {
            foreach (var candidate in new[] { BitConverter.Int32BitsToSingle(bits + step), BitConverter.Int32BitsToSingle(bits - step) })
            {
                if (Same(CutsceneBaker.Radians(candidate), radians))
                {
                    return candidate;
                }
            }
        }

        return degrees;
    }

    // The actor's body: what baking a clip of one of its OGI's animations gives exactly, else every part's own joints kept
    private static List<CutsceneClip> Clips(Timeline timeline, Int32 track, OGIData? ogi, Int32 frames)
    {
        if (ogi != null && MatchingClips(timeline, track, ogi, frames) is { } matching)
        {
            return matching;
        }

        return KeptClips(timeline, track, frames);
    }

    // The clips tried, in order: none (the bind pose), then of each animation whose frame the first part starts on, one looping to the end
    // and one played once
    private static List<CutsceneClip>? MatchingClips(Timeline timeline, Int32 track, OGIData ogi, Int32 frames)
    {
        var tracks = timeline.Parts.Select(part => part.InstanceTracks[track]).ToList();
        if (tracks[0].Joints.Frames == 0 || tracks[0].Joints.Joints.Count != ogi.Joints.Count || (CutsceneBaker.ShapesOf(ogi) > 0) != tracks.All(part => part.BlendShapes != null)
            || ogi.Joints.Count > CutsceneBaker.MostJoints || !ogi.GetsAnimator)
        {
            return null;
        }

        var written = timeline.Written;
        var wanted = tracks.Select(part => (Joints: BytesOf(part.Joints), Shapes: part.BlendShapes == null ? null : BytesOf(part.BlendShapes))).ToList();
        if (Bakes(ogi, [], written, wanted))
        {
            return [];
        }

        var start = AnimationOf(tracks[0].Joints);
        foreach (var animation in ogi.Animations)
        {
            var total = Math.Max((Int32)animation.TotalFrames, 1);
            var fps = animation.DefaultFPS == 0 ? CutsceneData.FramesPerSecond : animation.DefaultFPS;
            for (var frame = 0; frame < total; frame++)
            {
                if (!StartsOn(start, animation, frame))
                {
                    continue;
                }

                var once = (Int32)Math.Ceiling((total - frame) * (Double)CutsceneData.FramesPerSecond / fps);
                foreach (var length in new[] { frames, once }.Distinct())
                {
                    List<CutsceneClip> clips = [new CutsceneClip { Animation = animation.ID, Start = 0, Length = length, TrimStart = frame }];
                    if (Bakes(ogi, clips, written, wanted))
                    {
                        return clips;
                    }
                }
            }
        }

        return null;
    }

    // Whether the clips bake into the parts' joints and blend shapes, a part at a time
    private static bool Bakes(OGIData ogi, List<CutsceneClip> clips, Int32 written, List<(Byte[] Joints, Byte[]? Shapes)> wanted)
    {
        try
        {
            var part = 0;
            foreach (var (joints, shapes) in CutsceneBaker.BodyParts(ogi, clips, written))
            {
                if (part >= wanted.Count || !BytesOf(joints).AsSpan().SequenceEqual(wanted[part].Joints)
                                         || (shapes == null ? wanted[part].Shapes != null : wanted[part].Shapes == null || !BytesOf(shapes).AsSpan().SequenceEqual(wanted[part].Shapes)))
                {
                    return false;
                }

                part++;
            }

            return part == wanted.Count;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    // The first part's first frame is the animation's frame, every joint the animation has values of
    private static bool StartsOn(AnimationData start, AnimationData animation, Int32 frame)
    {
        var joints = Math.Min(start.MainAnimation.JointSettings.Count, animation.MainAnimation.JointSettings.Count);
        if (joints == 0)
        {
            return false;
        }

        var frames = animation.MainAnimation.AnimatedTransformations.Count;
        var at = frames == 0 ? -1 : Math.Min(frame, frames - 1);
        for (var joint = 0; joint < joints; joint++)
        {
            if (!TlmAnimations.GetRawValues(start, joint, 0).AsSpan().SequenceEqual(TlmAnimations.GetRawValues(animation, joint, at)))
            {
                return false;
            }
        }

        return true;
    }

    // A clip kept in the cutscene for each part the cutscene's length reaches: its joints and blend shapes, from the part's start, the last one
    // to the files' end
    private static List<CutsceneClip> KeptClips(Timeline timeline, Int32 track, Int32 frames)
    {
        var clips = new List<CutsceneClip>();
        var parts = Enumerable.Range(0, timeline.Parts.Count).Count(part => part * PartLength < frames);
        for (var part = 0; part < parts; part++)
        {
            var start = part * PartLength;
            var instance = timeline.Parts[part].InstanceTracks[track];
            clips.Add(new CutsceneClip
            {
                Animation = 0,
                Start = start,
                Length = part + 1 < parts ? PartLength : timeline.Written - start,
                Kept = KeptBytesOf(instance)
            });
        }

        return clips;
    }

    // What AnimationData.GetItemSource gives of the part's joints and blend shapes: their frames, the game's rate, the main and facial data
    private static Byte[] KeptBytesOf(TwinCutsceneInstanceTrack track)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((UInt16)track.Joints.Frames);
        writer.Write((Byte)CutsceneData.FramesPerSecond);
        WriteBlock(writer, track.Joints);
        WriteBlock(writer, track.BlendShapes);
        writer.Flush();
        return stream.ToArray();
    }

    // A block without frames as an animation's data of nothing: an animation reads the joints of its layout whatever its frames
    private static void WriteBlock(BinaryWriter writer, TwinCutsceneShorts? block)
    {
        if (block == null || block.Frames == 0)
        {
            writer.Write(0);
            writer.Write((UInt16)0);
            return;
        }

        block.Write(writer);
    }

    private static AnimationData AnimationOf(TwinCutsceneShorts block)
    {
        var bytes = BytesOf(block);
        var animation = new AnimationData { TotalFrames = (UInt16)block.Frames, DefaultFPS = CutsceneData.FramesPerSecond };
        animation.MainAnimation.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);
        return animation;
    }

    private static Byte[] BytesOf(TwinCutsceneShorts block)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        block.Write(writer);
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>
    /// The cutscene's parts on its timeline the way the game's clock plays them: frame f is row f % 150 of part f / 150, the files' last frame
    /// (the row past the last part's, read during its last frame) the last part's
    /// </summary>
    private sealed class Timeline(List<TwinCutscene> parts)
    {
        public List<TwinCutscene> Parts { get; } = parts;
        public Int32 Written { get; } = parts[0].Frames;

        public Single[]? FloatsAt(Int32 frame, Func<TwinCutscene, TwinCutsceneFloats> block) => ValuesAt<Single>(frame, block);

        public T[]? ValuesAt<T>(Int32 frame, Func<TwinCutscene, TwinCutsceneBlock<T>> block) where T : struct
        {
            var part = Math.Min(frame >= Written ? Math.Max(Written - 1, 0) / PartLength : frame / PartLength, Parts.Count - 1);
            var values = block(Parts[part]);
            if (values.Frames == 0 || values.Joints.Count == 0)
            {
                return null;
            }

            return values.ChannelsAt(Math.Clamp(frame - part * PartLength, 0, values.Frames - 1));
        }
    }
}
