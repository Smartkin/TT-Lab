using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using GlmSharp;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Extensions;
using Twinsanity.TwinsanityInterchange.Common.Animation;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using static Twinsanity.TwinsanityInterchange.Common.Animation.Enums;

namespace TT_Lab.AssetData.Cutscenes;

/// <summary>
/// What a cutscene's parts are (<see cref="TwinCutscene"/>, the game's <c>CutScene\_nnn_ppp.cts</c>): its frames cut into parts of 150 before a
/// shorter last one (<see cref="TwinCutscene.WrittenFrames"/>), and in every part an instance track per actor, the camera's shots and the
/// cuts. The keyed values are sampled at every frame of the part and the one after it (the game reads the next frame whatever the share of
/// the way it's at), the visibility stepping, turns and the field of view in radians, the end values the last frame's. The actors' bodies are
/// their clips sampled the way the game plays an animation (frames at the animation's rate, angle by angle between them, the last frame
/// blending into the first while it loops), crossfaded where clips overlap and holding the last pose where none plays, baked into the
/// 150 frames every part's joints are played for, once over the part's 6 seconds (frame j at the timeline's j * 150 / 149, past the
/// cutscene's end the last pose): a frame a clip plays on its own on one of its animation's frames keeps that frame's values (the part's
/// first and last of an animation of 25 frames a second), the others the game's Euler angles chosen over the part
/// (<see cref="TlmAnimationFrames.ChooseAngles"/>). Blend shapes for an OGI with a blend skin, of its clips' facial
/// animations. Sound and emitter tracks aren't written. What the game can't play is refused, saying why
/// </summary>
internal static class CutsceneBaker
{
    // The cut the camera takes its next shot at, a cut's value above 0 (4096ths)
    private const Int16 Cut = 4096;
    private const Int32 ChannelsPerJoint = 9;
    // The joints whose 9 channels a frame's values (10 bits of the layout) hold
    public const Int32 MostJoints = TwinCutsceneBlock<Int16>.MostValuesAFrame / ChannelsPerJoint;
    private const Int32 MostShapes = 15;

    /// <summary>
    /// The parts' files of the cutscene of the number: the kept file's while the cutscene is what it was unpacked as (<see cref="KeptParts"/>),
    /// else baked
    /// </summary>
    /// <exception cref="InvalidOperationException">What the game can't play of an edited cutscene, which the message says</exception>
    public static IReadOnlyList<Byte[]> PartFiles(CutsceneData data, Int32 number)
    {
        return KeptParts(data, number) ?? Bake(data, number).Select(part => part.ToBytes()).ToList();
    }

    /// <summary>
    /// An unpacked cutscene's parts as the disc had them while its values the files hold and its number are what it was unpacked with, whatever
    /// a bake would give or refuse; none once it's edited or renumbered, or of a cutscene that wasn't unpacked
    /// </summary>
    public static IReadOnlyList<Byte[]>? KeptParts(CutsceneData data, Int32 number)
    {
        return data.Kept is { Parts.Count: > 0 } kept && kept.DataHash == data.FilesHashOf(number) ? kept.Parts : null;
    }

    /// <summary>
    /// The cutscene's parts with the number
    /// </summary>
    /// <exception cref="InvalidOperationException">What the game can't play, which the message says</exception>
    public static IReadOnlyList<TwinCutscene> Bake(CutsceneData data, Int32 number)
    {
        Check(data, number);
        var bodies = Bodies(data, QueuingSlots(data));
        return Make(data, number, data.Camera.InOrder(), bodies.Select((body, actor) => (actor, body)).ToList(), null);
    }

    /// <summary>
    /// Why the build refuses the cutscene, none when it doesn't: what <see cref="Bake"/> would throw, found without baking the actors' joints
    /// </summary>
    public static String? WhyRefused(CutsceneData data) => WhyRefused(data, QueuingSlots(data), 0);

    /// <summary>
    /// Why the build refuses the cutscene of the queuing object's model slots' OGIs given (a copy of them), none without a queuing object
    /// </summary>
    public static String? WhyRefused(CutsceneData data, IReadOnlyList<LabURI>? slots) => WhyRefused(data, slots, 0);

    private static String? WhyRefused(CutsceneData data, IReadOnlyList<LabURI>? slots, Int32 number)
    {
        try
        {
            Check(data, number);
            Bodies(data, slots);
            return null;
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>
    /// What the editor plays of the cutscene: its parts as the build bakes them, but for what the build refuses, which is left out (an actor
    /// whose OGI can't be had, no camera without shots) or baked as it is (shots too close, a slot that isn't the actor's), and why the
    /// build refuses it. The data is read as it is, give it a copy the editors don't change meanwhile
    /// </summary>
    /// <param name="slots">The queuing object's model slots' OGIs (a copy), none without a queuing object</param>
    /// <param name="cache">The joints already baked of the same clips, kept across bakes</param>
    /// <param name="number">The cutscene's number: an unpacked one still as it was plays its kept parts, which the build writes</param>
    public static CutscenePreviewBake BakeForPreview(CutsceneData data, IReadOnlyList<LabURI>? slots, CutsceneJointCache? cache = null, Int32? number = null)
    {
        var shots = data.Camera.InOrder();
        if (number is { } given && KeptParts(data, given) is { Count: > 0 } kept)
        {
            var keptParts = kept.Select(TwinCutscene.FromBytes).ToList();
            // Unpacking makes an actor of every instance track in its order
            var tracks = Enumerable.Range(0, Math.Min(keptParts[0].InstanceTracks.Count, data.Actors.Count)).ToList();
            foreach (var part in keptParts)
            {
                part.InstanceTracks = part.InstanceTracks.Take(tracks.Count).ToList();
            }

            return new CutscenePreviewBake(keptParts, tracks, shots.Take(keptParts[0].Camera.Shots.Count).Select(shot => shot.Shot).ToList(), null);
        }

        var refusal = WhyRefused(data, slots, 0);
        var frames = Math.Clamp(data.Frames, 1, CutsceneData.MostFrames - 1);
        var bodies = new List<(Int32 Actor, ActorBody Body)>();
        for (var actor = 0; actor < data.Actors.Count && actor < CutsceneData.MostActors; actor++)
        {
            if (BodyOf(data, data.Actors[actor], lenient: true) is { } body)
            {
                bodies.Add((actor, body));
            }
        }

        var played = shots.Where(shot => shot.Start < frames).Take(CutsceneData.MostShots).ToList();
        var copy = new CutsceneData { Frames = frames };
        var parts = Make(copy, 0, played, bodies, cache, data);
        return new CutscenePreviewBake(parts, bodies.Select(entry => entry.Actor).ToList(), played.Select(shot => shot.Shot).ToList(), refusal);
    }

    // What the build refuses before it looks at the actors
    private static void Check(CutsceneData data, Int32 number)
    {
        if (number is < 0 or >= TwinCutsceneWord.MostCutscenes)
        {
            throw new InvalidOperationException($"A cutscene's number is 0 to {TwinCutsceneWord.MostCutscenes - 1}, not {number}");
        }

        if (data.Frames < 1)
        {
            throw new InvalidOperationException("It has no frames");
        }

        if (data.Frames > CutsceneData.MostFrames || TwinCutscene.WrittenFrames(data.Frames) > CutsceneData.MostFrames)
        {
            throw new InvalidOperationException($"It has {data.Frames} frames, the game's files count them in 16 bits ({CutsceneData.MostFrames - 1} at most)");
        }

        if (data.Actors.Count > CutsceneData.MostActors)
        {
            throw new InvalidOperationException($"It has {data.Actors.Count} actors, the game has room for {CutsceneData.MostActors} tracks");
        }

        var shots = data.Camera.InOrder();
        if (shots.Count == 0)
        {
            throw new InvalidOperationException("Its camera has no shot, the game plays the first one from the start");
        }

        if (shots.Count > CutsceneData.MostShots)
        {
            throw new InvalidOperationException($"Its camera has {shots.Count} shots, its file counts them in a byte");
        }

        CheckShots(data, shots);
    }

    // The parts of the bodies' actors (of the data the actors are of, the data baked without it), a camera without shots none
    private static IReadOnlyList<TwinCutscene> Make(CutsceneData data, Int32 number, IReadOnlyList<(CutsceneShot Shot, Int32 Start)> shots,
        IReadOnlyList<(Int32 Actor, ActorBody Body)> bodies, CutsceneJointCache? cache, CutsceneData? actorsOf = null)
    {
        var actors = (actorsOf ?? data).Actors;
        var frames = data.WrittenFrames;
        var parts = TwinCutscene.PartFramesOf(frames);
        var result = new List<TwinCutscene>(parts.Count);
        var partStart = 0;
        for (var part = 0; part < parts.Count; part++)
        {
            var cutscene = new TwinCutscene
            {
                Frames = (UInt16)frames,
                PartFrames = (UInt16)parts[part],
                Number = (UInt16)number,
                Part = (UInt16)part,
                Camera = shots.Count == 0 ? new TwinCutsceneCameraTrack() : CameraTrack(shots, frames, partStart, parts[part])
            };
            foreach (var (actor, body) in bodies)
            {
                cutscene.InstanceTracks.Add(InstanceTrack(actors[actor], body, frames, partStart, parts[part], cache));
            }

            result.Add(cutscene);
            partStart += parts[part];
        }

        return result;
    }

    // Every shot starts within the cutscene, at a frame of its own. The camera takes the next shot where the cuts it blends from a frame into
    // the next go above 0, and they're 0 only where a frame and the next are, on whole frames of a clock that runs in real time: two cuts
    // closer than 3 frames are one rise, the game would miss the second and play every later shot one behind
    public const Int32 LeastFramesBetweenCuts = 3;

    private static void CheckShots(CutsceneData data, IReadOnlyList<(CutsceneShot Shot, Int32 Start)> shots)
    {
        var starts = new Dictionary<Int32, CutsceneShot>();
        foreach (var shot in data.Camera.Shots)
        {
            if (shot.Start < 0 || shot.Start >= data.Frames)
            {
                throw new InvalidOperationException($"{ShotName(data, shot)} starts at frame {shot.Start}, its {data.Frames} frames are 0 to {data.Frames - 1}");
            }

            if (!starts.TryAdd(shot.Start, shot))
            {
                throw new InvalidOperationException($"{ShotName(data, shot)} starts at frame {shot.Start} like {ShotName(data, starts[shot.Start])}: the camera cuts to one shot at a time");
            }
        }

        for (var index = 2; index < shots.Count; index++)
        {
            var gap = shots[index].Start - shots[index - 1].Start;
            if (gap < LeastFramesBetweenCuts)
            {
                throw new InvalidOperationException($"{ShotName(data, shots[index].Shot)} starts {gap} frames after the cut before it: the game blends the cuts from a frame into the " +
                                                    $"next and misses a cut less than {LeastFramesBetweenCuts} frames after another");
            }
        }
    }

    private static string ShotName(CutsceneData data, CutsceneShot shot)
    {
        var index = data.Camera.Shots.IndexOf(shot);
        return string.IsNullOrEmpty(shot.Name) ? $"Shot {index}" : $"Shot {index} ({shot.Name})";
    }

    // The OGIs of the queuing object's model slots, none without a queuing object
    private static IReadOnlyList<LabURI>? QueuingSlots(CutsceneData data)
    {
        var assets = AssetManager.Get();
        if (data.QueuingObject == LabURI.Empty || !assets.DoesAssetExist(data.QueuingObject) || assets.GetAsset(data.QueuingObject) is not GameObject queuing)
        {
            return null;
        }

        return ((IAsset)queuing).GetData<GameObjectData>().ModelSlots.Select(slot => slot.Ogi).ToList();
    }

    // Every actor's OGI and clips, refused where the game can't play them: the OGI is the queuing object's in the actor's slot, and the game
    // gives it an animator (more than one joint or an exit point)
    private static List<ActorBody> Bodies(CutsceneData data, IReadOnlyList<LabURI>? slots)
    {
        if (data.Actors.Count == 0)
        {
            return [];
        }

        var assets = AssetManager.Get();
        if (slots == null)
        {
            throw new InvalidOperationException("It has actors and no queuing object, whose model slots they're played through");
        }

        var queuingName = Named(assets, data.QueuingObject);
        var bodies = new List<ActorBody>(data.Actors.Count);
        foreach (var actor in data.Actors)
        {
            var name = ActorName(data, actor);
            if (actor.ModelSlot < 0 || actor.ModelSlot >= slots.Count)
            {
                throw new InvalidOperationException($"{name} plays model slot {actor.ModelSlot} of {queuingName}, which has {slots.Count} model slots");
            }

            var slot = slots[actor.ModelSlot];
            if (slot == LabURI.Empty)
            {
                throw new InvalidOperationException($"{name} plays model slot {actor.ModelSlot} of {queuingName}, which is empty");
            }

            if (actor.Ogi != slot)
            {
                throw new InvalidOperationException($"{name} is {Named(assets, actor.Ogi)}, model slot {actor.ModelSlot} of {queuingName} has {Named(assets, slot)}");
            }

            bodies.Add(BodyOf(data, actor, lenient: false)!);
        }

        return bodies;
    }

    // The actor's OGI and clips, refused where the game can't play them. Lenient (the editor's preview), none for an OGI the game can't play
    // or that can't be had, and the clips the game couldn't play (an animation the OGI hasn't got, a kept clip of another skeleton) left out
    private static ActorBody? BodyOf(CutsceneData data, CutsceneActor actor, bool lenient)
    {
        var assets = AssetManager.Get();
        var name = ActorName(data, actor);
        if (actor.Ogi == LabURI.Empty || !assets.DoesAssetExist(actor.Ogi))
        {
            return lenient ? null : throw new InvalidOperationException($"{name} has no OGI");
        }

        var ogi = assets.GetAsset(actor.Ogi).GetData<OGIData>();
        if (!ogi.GetsAnimator)
        {
            return lenient ? null : throw new InvalidOperationException($"{name}'s {Named(assets, actor.Ogi)} has one joint and no exit points: the game gives it no animator and draws only its rigid models");
        }

        if (ogi.Joints.Count > MostJoints)
        {
            return lenient ? null : throw new InvalidOperationException($"{name}'s {Named(assets, actor.Ogi)} has {ogi.Joints.Count} joints, a cutscene's joints hold {MostJoints} at most");
        }

        if (!lenient)
        {
            return BodyOf(ogi, actor.Clips, clip => $"{name} plays animation 0x{clip.Animation:X} of {Named(assets, actor.Ogi)}, which hasn't got it",
                (clip, what, kept, has) => $"{name}'s clip kept at frame {clip.Start} has {kept} {what}, {Named(assets, actor.Ogi)} has {has}: the game would play it on another skeleton", actor.Ogi);
        }

        var playable = actor.Clips.Where(clip =>
        {
            try
            {
                BodyOf(ogi, [clip], _ => string.Empty);
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }).ToList();
        return BodyOf(ogi, playable, _ => string.Empty, null, actor.Ogi);
    }

    // The OGI's body playing the clips, by their starts, and the shapes of its blend skin. A kept clip is of the joints and shapes the disc's
    // model had: the game reads a joint's settings past the track's with no check, so one of another count than the OGI's is refused
    private static ActorBody BodyOf(OGIData ogi, IEnumerable<CutsceneClip> clipsPlayed, Func<CutsceneClip, string> missing,
        Func<CutsceneClip, string, Int32, Int32, string>? otherSkeleton = null, LabURI? uri = null)
    {
        var shapes = ShapesOf(ogi);
        var clips = new List<(CutsceneClip Clip, AnimationData Animation)>();
        foreach (var clip in clipsPlayed.Where(clip => clip.Length > 0).OrderBy(clip => clip.Start))
        {
            var kept = clip.KeptAnimation();
            if (kept != null)
            {
                var joints = kept.MainAnimation.JointSettings.Count;
                var keptShapes = kept.FacialAnimation.JointSettings.Count > 0 ? kept.FacialAnimation.JointSettings[0].FacialShapesAmount : 0;
                if (joints != ogi.Joints.Count)
                {
                    throw new InvalidOperationException(otherSkeleton?.Invoke(clip, "joints", joints, ogi.Joints.Count) ?? $"A kept clip of {joints} joints on an OGI of {ogi.Joints.Count}");
                }

                if (keptShapes != shapes)
                {
                    throw new InvalidOperationException(otherSkeleton?.Invoke(clip, "blend shapes", keptShapes, shapes) ?? $"A kept clip of {keptShapes} blend shapes on an OGI of {shapes}");
                }
            }

            var animation = kept ?? ogi.Animations.FirstOrDefault(candidate => candidate.ID == clip.Animation) ?? throw new InvalidOperationException(missing(clip));
            clips.Add((clip, animation));
        }

        return new ActorBody(uri ?? LabURI.Empty, ogi, clips, shapes);
    }

    /// <summary>
    /// The blend shapes an actor of the OGI has in the game's files: its blend skin's, none without one
    /// </summary>
    public static Int32 ShapesOf(OGIData ogi)
    {
        return ogi.BlendSkin == LabURI.Empty ? 0 : Math.Clamp(AssetManager.Get().GetAssetData<BlendSkinData>(ogi.BlendSkin).BlendsAmount, 0, MostShapes);
    }

    /// <summary>
    /// The joints and blend shapes (none for an OGI without a blend skin) of every part of a cutscene of the written frames an actor of the OGI
    /// playing the clips has, a part at a time: what <see cref="Bake"/> writes of its body
    /// </summary>
    public static IEnumerable<(TwinCutsceneShorts Joints, TwinCutsceneShorts? BlendShapes)> BodyParts(OGIData ogi, IReadOnlyList<CutsceneClip> clips, Int32 writtenFrames)
    {
        var body = BodyOf(ogi, clips, clip => $"The OGI hasn't got animation 0x{clip.Animation:X}");
        var partStart = 0;
        foreach (var partFrames in TwinCutscene.PartFramesOf(writtenFrames))
        {
            var shapes = body.Shapes > 0 ? new List<Int16[]>(TwinCutscene.AnimationFrames) : null;
            var joints = JointsOf(body, writtenFrames, partStart, shapes);
            yield return (joints, shapes == null ? null : FacialBlock(shapes, body.Shapes));
            partStart += partFrames;
        }
    }

    /// <summary>
    /// The rate a kept clip (<see cref="CutsceneClip.Kept"/>, a part's joints of an unpacked cutscene) plays its frames at: the game's own
    /// part's, 150 frames over its 149 steps of 150 frames of the timeline, so a kept clip at a part's start bakes into what it was
    /// </summary>
    public const Double KeptFramesPerSecond = (Double)CutsceneData.FramesPerSecond * (TwinCutscene.AnimationFrames - 1) / TwinCutscene.AnimationFrames;

    private static string ActorName(CutsceneData data, CutsceneActor actor)
    {
        var index = data.Actors.IndexOf(actor);
        return string.IsNullOrEmpty(actor.Name) ? $"Actor {index}" : $"Actor {index} ({actor.Name})";
    }

    private static string Named(AssetManager assets, LabURI uri) => assets.DoesAssetExist(uri) ? assets.GetAsset(uri).Name : uri.ToString();

    private static TwinCutsceneInstanceTrack InstanceTrack(CutsceneActor actor, ActorBody body, Int32 frames, Int32 partStart, Int32 partFrames, CutsceneJointCache? cache)
    {
        var rows = Enumerable.Range(partStart, partFrames + 1).Select(frame => ActorValues(actor, frame)).ToList();
        var (joints, blendShapes) = cache != null ? cache.Of(body.Key, body.Ogi, frames, partStart, () => BodyBlocks(body, frames, partStart)) : BodyBlocks(body, frames, partStart);
        return new TwinCutsceneInstanceTrack
        {
            ModelSlot = (UInt16)actor.ModelSlot,
            Values = TwinCutsceneFloats.OfFrames(rows),
            EndValues = TwinCutsceneFloats.OfFrames([ActorValues(actor, frames - 1)]),
            Joints = joints,
            BlendShapes = blendShapes,
            Unused40 = blendShapes == null ? null : new TwinCutsceneShorts()
        };
    }

    // The part's joints and blend shapes of the body
    private static (TwinCutsceneShorts Joints, TwinCutsceneShorts? BlendShapes) BodyBlocks(ActorBody body, Int32 frames, Int32 partStart)
    {
        var shapes = body.Shapes > 0 ? new List<Int16[]>(TwinCutscene.AnimationFrames) : null;
        var joints = JointsOf(body, frames, partStart, shapes);
        return (joints, shapes == null ? null : FacialBlock(shapes, body.Shapes));
    }

    // x, y, z, the turns about x, y and z in radians and shown above a half
    private static Single[] ActorValues(CutsceneActor actor, Int32 frame)
    {
        return
        [
            actor.X.ValueAt(frame, 0), actor.Y.ValueAt(frame, 0), actor.Z.ValueAt(frame, 0),
            Radians(actor.TurnX.ValueAt(frame, 0)), Radians(actor.TurnY.ValueAt(frame, 0)), Radians(actor.TurnZ.ValueAt(frame, 0)),
            actor.Visible.ValueAt(frame, 1, steps: true) > 0.5f ? 1.0f : 0.0f
        ];
    }

    internal static Single Radians(Single degrees) => degrees * MathF.PI / 180;

    // Every shot's values over the part where it can be on (the frame before its cut too: the game takes the next shot as soon as the cuts it
    // blends go above 0), one row of its first values where it can't; the cuts 4096 at every shot's first frame but the first one's
    private static TwinCutsceneCameraTrack CameraTrack(IReadOnlyList<(CutsceneShot Shot, Int32 Start)> shots, Int32 frames, Int32 partStart, Int32 partFrames)
    {
        var partEnd = partStart + partFrames;
        var track = new TwinCutsceneCameraTrack();
        for (var index = 0; index < shots.Count; index++)
        {
            var (shot, start) = shots[index];
            var end = index + 1 < shots.Count ? shots[index + 1].Start : frames;
            var shown = start - 1 <= partEnd && end >= partStart;
            track.Shots.Add(TwinCutsceneFloats.OfFrames(shown
                ? Enumerable.Range(partStart, partFrames + 1).Select(frame => ShotValues(shot, frame)).ToList()
                : [ShotValues(shot, start)]));
        }

        var cuts = shots.Skip(1).Select(shot => shot.Start).ToHashSet();
        track.Cuts = TwinCutsceneShorts.OfFrames(Enumerable.Range(partStart, partFrames + 1).Select(frame => new[] { cuts.Contains(frame) ? Cut : (Int16)0 }).ToList());
        var last = frames - 1;
        var lastShot = shots.Last(shot => shot.Start <= last).Shot;
        track.EndValues = TwinCutsceneFloats.OfFrames([ShotValues(lastShot, last)]);
        return track;
    }

    // x, y, z, the turns about x, y and z and the field of view, in radians
    private static Single[] ShotValues(CutsceneShot shot, Int32 frame)
    {
        return
        [
            shot.X.ValueAt(frame, 0), shot.Y.ValueAt(frame, 0), shot.Z.ValueAt(frame, 0),
            Radians(shot.TurnX.ValueAt(frame, 0)), Radians(shot.TurnY.ValueAt(frame, 0)), Radians(shot.TurnZ.ValueAt(frame, 0)),
            Radians(shot.FieldOfView.ValueAt(frame, CutsceneData.DefaultFieldOfView))
        ];
    }

    // The game plays a part's 150 frames of joints once over the part's 6 seconds (the animation's rate and frames forced, SetAnimationData's
    // (frames - 1) * through): its 149 steps over 150 frames of the timeline, frame j at j * 150 / 149
    private const Double TimelineFramesAJointFrame = (Double)TwinCutscene.AnimationFrames / (TwinCutscene.AnimationFrames - 1);

    // The part's 150 frames of every joint of the OGI, an animation's main data, and the blend shapes' weights of each frame into shapes:
    // each the pose at the timeline's frame the game shows it at, the cutscene's last past its end
    private static TwinCutsceneShorts JointsOf(ActorBody body, Int32 frames, Int32 partStart, List<Int16[]>? shapes)
    {
        var jointCount = body.Ogi.Joints.Count;
        var samples = new FrameSample[TwinCutscene.AnimationFrames];
        for (var frame = 0; frame < samples.Length; frame++)
        {
            samples[frame] = body.SampleAt(Math.Min(partStart + frame * TimelineFramesAJointFrame, frames - 1));
            shapes?.Add(samples[frame].Weights(body.Shapes));
        }

        var animation = new TwinAnimation { TotalFrames = TwinCutscene.AnimationFrames };
        var animated = Enumerable.Range(0, samples.Length).Select(_ => new List<Transformation>()).ToList();
        for (var joint = 0; joint < jointCount; joint++)
        {
            var values = JointValues(body, samples, joint, out var additional, out var independent);
            var settings = new JointSettings
            {
                IndependentScaling = independent,
                UseAdditionalRotation = additional,
                TransformationIndex = (UInt16)animation.StaticTransformations.Count,
                AnimationTransformationIndex = (UInt16)animated[0].Count
            };
            var choices = new TransformType[ChannelsPerJoint];
            for (var channel = 0; channel < ChannelsPerJoint; channel++)
            {
                if (values.All(frameValues => frameValues[channel] == values[0][channel]))
                {
                    choices[channel] = TransformType.Static;
                    animation.StaticTransformations.Add(new Transformation { PureValue = values[0][channel] });
                    continue;
                }

                choices[channel] = TransformType.Animated;
                for (var frame = 0; frame < values.Length; frame++)
                {
                    animated[frame].Add(new Transformation { PureValue = values[frame][channel] });
                }
            }

            settings.TranslateX = choices[0];
            settings.TranslateY = choices[1];
            settings.TranslateZ = choices[2];
            settings.RotateX = choices[3];
            settings.RotateY = choices[4];
            settings.RotateZ = choices[5];
            settings.ScaleX = choices[6];
            settings.ScaleY = choices[7];
            settings.ScaleZ = choices[8];
            animation.JointSettings.Add(settings);
        }

        foreach (var frameValues in animated)
        {
            var transformation = new AnimatedTransformation((UInt16)frameValues.Count);
            transformation.Transforms.AddRange(frameValues);
            animation.AnimatedTransformations.Add(transformation);
        }

        return TwinCutsceneShorts.OfAnimationData(BytesOf(animation.Write));
    }

    // A joint's raw values of every frame: the frames a clip plays on its own on an animation's frame keep its values while the joint turns by
    // its additional rotation as the part does (the part turns by it when every frame's animation does), the others are the poses made the
    // game's values, their angles chosen over the part so that the game's blends between them follow their turns
    private static Int16[][] JointValues(ActorBody body, FrameSample[] samples, Int32 joint, out bool additional, out bool independent)
    {
        var poses = samples.Select(sample => sample.Joints[joint]).ToArray();
        additional = poses.All(pose => pose.UsesAdditionalRotation);
        independent = poses[0].IndependentScaling;
        var turnsWith = additional;
        var additionalRotation = AdditionalRotationOf(body.Ogi, joint);
        var inverse = glm.Inverse(additionalRotation);
        var values = new Int16[poses.Length][];
        var kept = new vec3?[poses.Length];
        var turns = new quat[poses.Length];
        for (var frame = 0; frame < poses.Length; frame++)
        {
            var pose = poses[frame];
            if (pose.Raw is { } raw && pose.UsesAdditionalRotation == turnsWith)
            {
                values[frame] = (Int16[])raw.Clone();
                var angles = new vec3(ToAngle(raw[3]), ToAngle(raw[4]), ToAngle(raw[5]));
                kept[frame] = angles;
                turns[frame] = new quat(angles);
                continue;
            }

            values[frame] =
            [
                TlmAnimations.ToRawValue(pose.Translation.x), TlmAnimations.ToRawValue(pose.Translation.y), TlmAnimations.ToRawValue(pose.Translation.z), 0, 0, 0,
                TlmAnimations.ToRawValue(pose.Scale.x), TlmAnimations.ToRawValue(pose.Scale.y), TlmAnimations.ToRawValue(pose.Scale.z)
            ];
            turns[frame] = turnsWith ? inverse * pose.Rotation : pose.Rotation;
        }

        if (kept.All(angles => angles != null))
        {
            return values;
        }

        var chosen = kept.All(angles => angles == null) && turns.All(turn => turn == turns[0])
            ? Enumerable.Repeat(TlmAnimationFrames.ChooseAngles([turns[0]], [null])[0], turns.Length).ToArray()
            : TlmAnimationFrames.ChooseAngles(turns, kept);
        for (var frame = 0; frame < values.Length; frame++)
        {
            if (kept[frame] != null)
            {
                continue;
            }

            var angles = chosen[frame];
            values[frame][3] = TlmAnimations.ToRawRotation(WithinRawRange(angles.x));
            values[frame][4] = TlmAnimations.ToRawRotation(WithinRawRange(angles.y));
            values[frame][5] = TlmAnimations.ToRawRotation(WithinRawRange(angles.z));
        }

        return values;
    }

    // Whole turns come off an angle before its raw value overflows (TlmAnimations)
    private static Single WithinRawRange(Single angle)
    {
        const Single turn = MathF.PI * 2;
        return Math.Abs(angle) < turn * 7 ? angle : angle - MathF.Round(angle / turn) * turn;
    }

    private static Single ToAngle(Int16 raw) => raw / 4096.0f * MathF.PI * 2;

    private static quat AdditionalRotationOf(OGIData ogi, Int32 joint)
    {
        var rotation = ogi.Joints[joint].AdditionalAnimationRotation;
        return new quat(rotation.X, rotation.Y, rotation.Z, rotation.W);
    }

    private static TwinCutsceneShorts FacialBlock(IReadOnlyList<Int16[]> weights, Int32 shapes)
    {
        var facial = new TwinMorphAnimation { TotalFrames = (UInt16)weights.Count };
        var settings = new MorphJointSettings { FacialShapesAmount = (Byte)shapes };
        var animated = Enumerable.Range(0, weights.Count).Select(_ => new List<Transformation>()).ToList();
        for (var shape = 0; shape < shapes; shape++)
        {
            if (weights.All(frame => frame[shape] == weights[0][shape]))
            {
                settings.AnimationMorph[shape] = TransformType.Static;
                facial.StaticTransformations.Add(new Transformation { PureValue = weights[0][shape] });
                continue;
            }

            settings.AnimationMorph[shape] = TransformType.Animated;
            for (var frame = 0; frame < weights.Count; frame++)
            {
                animated[frame].Add(new Transformation { PureValue = weights[frame][shape] });
            }
        }

        facial.JointSettings.Add(settings);
        foreach (var frameValues in animated)
        {
            var transformation = new AnimatedTransformation((UInt16)frameValues.Count);
            transformation.Transforms.AddRange(frameValues);
            facial.AnimatedTransformations.Add(transformation);
        }

        return TwinCutsceneShorts.OfAnimationData(BytesOf(facial.Write));
    }

    private static Byte[] BytesOf(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        write(writer);
        writer.Flush();
        return stream.ToArray();
    }

    // A joint at a frame: its pose (the joint's local translation, rotation with the additional one and scale), the raw values of the
    // animation's frame it's on when a clip plays it on its own there, and its animation's settings
    private readonly record struct JointPose(vec3 Translation, quat Rotation, vec3 Scale, Int16[]? Raw, bool UsesAdditionalRotation, bool IndependentScaling);

    private sealed class FrameSample(JointPose[] joints, Single[]? weights)
    {
        public JointPose[] Joints { get; } = joints;

        // The raw weights of the facial animation, 0 for shapes it hasn't got
        public Int16[] Weights(Int32 shapes)
        {
            var result = new Int16[shapes];
            for (var shape = 0; shape < shapes && weights != null && shape < weights.Length; shape++)
            {
                result[shape] = (Int16)Math.Clamp(Math.Round(weights[shape]), Int16.MinValue, Int16.MaxValue);
            }

            return result;
        }

        public static FrameSample Blend(FrameSample from, FrameSample to, Single share)
        {
            var joints = from.Joints.Select((pose, joint) =>
            {
                var other = to.Joints[joint];
                return new JointPose(vec3.Lerp(pose.Translation, other.Translation, share), GlmExtensions.SLerpSafe(pose.Rotation, other.Rotation, share), vec3.Lerp(pose.Scale, other.Scale, share),
                    null, pose.UsesAdditionalRotation && other.UsesAdditionalRotation, pose.IndependentScaling);
            }).ToArray();
            Single[]? weights = null;
            if (from.WeightsOrNull != null || to.WeightsOrNull != null)
            {
                var a = from.WeightsOrNull ?? [];
                var b = to.WeightsOrNull ?? [];
                weights = Enumerable.Range(0, Math.Max(a.Length, b.Length))
                    .Select(shape => (shape < a.Length ? a[shape] : 0) * (1 - share) + (shape < b.Length ? b[shape] : 0) * share).ToArray();
            }

            return new FrameSample(joints, weights);
        }

        public Single[]? WeightsOrNull => weights;
    }

    // An actor's OGI, its clips by their starts and the shapes of its blend skin, 0 without one
    private sealed class ActorBody(LabURI uri, OGIData ogi, List<(CutsceneClip Clip, AnimationData Animation)> clips, Int32 shapes)
    {
        public LabURI Uri { get; } = uri;
        public OGIData Ogi { get; } = ogi;
        public Int32 Shapes { get; } = shapes;

        // What the body's joints are made of: its OGI, its clips and the animations they play
        public String Key => String.Join(";", clips.Select(entry =>
            $"{entry.Clip.Animation:X}:{entry.Clip.Start}:{entry.Clip.Length}:{entry.Clip.TrimStart}:{entry.Clip.TrimEnd}:{entry.Animation.TotalFrames}:{entry.Animation.DefaultFPS}:" +
            (entry.Clip.Kept is { } kept ? Convert.ToHexString(SHA256.HashData(kept)) : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(entry.Animation).ToString()))) +
            $"|{Uri}|{Shapes}|{Ogi.Joints.Count}";

        // The clips playing at the frame crossfaded in their starts' order, each fading in over its overlap with the ones before it; where none
        // plays, the last pose one played (the first clip's first one before any did), the rest pose without clips
        public FrameSample SampleAt(Double frame)
        {
            var playing = clips.Where(entry => entry.Clip.Start <= frame && frame < entry.Clip.End).ToList();
            if (playing.Count == 0)
            {
                var ended = clips.Where(entry => entry.Clip.End <= frame).OrderBy(entry => entry.Clip.End).LastOrDefault();
                if (ended.Clip != null)
                {
                    return Sample(ended, ended.Clip.End - 1);
                }

                return clips.Count > 0 ? Sample(clips[0], clips[0].Clip.Start) : Rest();
            }

            var sample = Sample(playing[0], frame);
            var overlapEnd = playing[0].Clip.End;
            foreach (var entry in playing.Skip(1))
            {
                var end = Math.Min(overlapEnd, entry.Clip.End);
                var share = (Single)((frame - entry.Clip.Start + 1) / (end - entry.Clip.Start + 1));
                sample = FrameSample.Blend(sample, Sample(entry, frame), share);
                overlapEnd = Math.Max(overlapEnd, entry.Clip.End);
            }

            return sample;
        }

        // The clip at a frame of the timeline: the animation's frame it's on at its rate, trimmed, looping while the clip plays on past its
        // trimmed end (the last frame blending into the first), holding the last frame on its last cycle; a kept clip at the game's part rate
        private FrameSample Sample((CutsceneClip Clip, AnimationData Animation) entry, Double frame)
        {
            var (clip, animation) = entry;
            var total = Math.Max((Int32)animation.TotalFrames, 1);
            var first = Math.Clamp(clip.TrimStart, 0, total - 1);
            var span = Math.Clamp(total - first - Math.Max(clip.TrimEnd, 0), 1, total - first);
            Double fps = clip.Kept != null ? KeptFramesPerSecond : animation.DefaultFPS == 0 ? CutsceneData.FramesPerSecond : animation.DefaultFPS;
            var position = (frame - clip.Start) * fps / CutsceneData.FramesPerSecond;
            var length = (Double)clip.Length * fps / CutsceneData.FramesPerSecond;
            // A sample on one of the animation's frames is that frame (exact copies), whatever the doubles' rounding made of it
            var rounded = Math.Round(position);
            if (Math.Abs(position - rounded) < 1e-6)
            {
                position = rounded;
            }

            var cycle = Math.Floor(position / span);
            var local = position - cycle * span;
            var at = Math.Clamp((Int32)Math.Floor(local), 0, span - 1);
            var share = (Single)Math.Clamp(local - at, 0, 1);
            var loopsOn = (cycle + 1) * span < length;
            var next = at + 1 < span ? at + 1 : loopsOn ? 0 : at;
            return Sample(animation, first + at, first + next, share);
        }

        private FrameSample Sample(AnimationData animation, Int32 frame, Int32 next, Single share)
        {
            var frames = animation.MainAnimation.AnimatedTransformations.Count;
            var settings = animation.MainAnimation.JointSettings;
            var joints = new JointPose[Ogi.Joints.Count];
            for (var joint = 0; joint < joints.Length; joint++)
            {
                if (joint >= settings.Count)
                {
                    joints[joint] = RestOf(joint);
                    continue;
                }

                var (translation, rotation, scale) = animation.GetJointPose(joint, Ogi, frame, next, share);
                var raw = share == 0 || frame == next ? TlmAnimations.GetRawValues(animation, joint, frames == 0 ? -1 : Math.Min(frame, frames - 1)) : null;
                joints[joint] = new JointPose(translation, rotation, scale, raw, settings[joint].UseAdditionalRotation, settings[joint].IndependentScaling);
            }

            Single[]? weights = null;
            if (animation.FacialAnimation.JointSettings.Count > 0)
            {
                var facialFrames = animation.FacialAnimation.AnimatedTransformations.Count;
                var from = TlmAnimations.GetFacialRawValues(animation.FacialAnimation, facialFrames == 0 ? -1 : Math.Min(frame, facialFrames - 1));
                var to = TlmAnimations.GetFacialRawValues(animation.FacialAnimation, facialFrames == 0 ? -1 : Math.Min(next, facialFrames - 1));
                weights = from.Select((weight, shape) => weight + (to[shape] - weight) * share).ToArray();
            }

            return new FrameSample(joints, weights);
        }

        private FrameSample Rest() => new(Enumerable.Range(0, Ogi.Joints.Count).Select(RestOf).ToArray(), null);

        private JointPose RestOf(Int32 joint)
        {
            var rest = Ogi.Joints[joint];
            return new JointPose(new vec3(rest.LocalTranslation.X, rest.LocalTranslation.Y, rest.LocalTranslation.Z),
                new quat(rest.LocalRotation.X, rest.LocalRotation.Y, rest.LocalRotation.Z, rest.LocalRotation.W), vec3.Ones, null, false, false);
        }
    }
}

/// <summary>
/// What the editor plays of a cutscene (<see cref="CutsceneBaker.BakeForPreview"/>): the parts, the actor each instance track is of, the shots in
/// the camera track's order, and why the build refuses it
/// </summary>
internal sealed record CutscenePreviewBake(IReadOnlyList<TwinCutscene> Parts, IReadOnlyList<Int32> TrackActors, IReadOnlyList<CutsceneShot> Shots, String? Refusal);

/// <summary>
/// The joints and blend shapes the preview baked of an actor's clips in a part, kept while the same clips play the same OGI's animations
/// there: moving a key bakes only the values again
/// </summary>
internal sealed class CutsceneJointCache
{
    private const Int32 MostEntries = 1024;
    private readonly Dictionary<String, (OGIData Ogi, TwinCutsceneShorts Joints, TwinCutsceneShorts? BlendShapes)> _entries = new();
    private readonly object _lock = new();

    public Int32 Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    internal (TwinCutsceneShorts Joints, TwinCutsceneShorts? BlendShapes) Of(String body, OGIData ogi, Int32 frames, Int32 partStart,
        Func<(TwinCutsceneShorts Joints, TwinCutsceneShorts? BlendShapes)> bake)
    {
        var key = $"{body}|{frames}|{partStart}";
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var entry) && ReferenceEquals(entry.Ogi, ogi))
            {
                return (entry.Joints, entry.BlendShapes);
            }
        }

        var baked = bake();
        lock (_lock)
        {
            if (_entries.Count >= MostEntries)
            {
                _entries.Clear();
            }

            _entries[key] = (ogi, baked.Joints, baked.BlendShapes);
        }

        return baked;
    }
}

