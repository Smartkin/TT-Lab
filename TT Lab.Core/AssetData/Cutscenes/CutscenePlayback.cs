using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GlmSharp;
using TT_Lab.AssetData.Code;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;

namespace TT_Lab.AssetData.Cutscenes;

/// <summary>
/// What the game shows of a cutscene's baked parts at a time of its clock (the decomp's <c>PlayInstanceTrackFrame</c>,
/// <c>PlayCameraTrackFrame</c>, <c>ReadTrackAngle</c>): the part's frame and the share of the way to the next one, the values a share of the
/// way between the two (turns the shorter way round, shown above a half), the joints of the part played once over its 6 seconds (frame
/// <c>p * 149 / 150</c> of the 150, angle by angle between frames like any animation) and the camera's shot the one after every cut it went
/// past: the cuts are blended too, so the camera takes a shot during the frame before its cut, as soon as they go above 0
/// </summary>
internal sealed class CutscenePlayback
{
    private const Int32 JointSteps = TwinCutscene.AnimationFrames - 1;

    private readonly CutscenePreviewBake _bake;
    private readonly Int32[] _partStarts;
    // The global frames whose cut rose above 0 from the frame before it
    private readonly Int32[] _cuts;
    private readonly Dictionary<(Int32 Part, Int32 Track), AnimationData> _bodies = new();

    public CutscenePlayback(CutscenePreviewBake bake)
    {
        _bake = bake;
        _partStarts = new Int32[bake.Parts.Count];
        var start = 0;
        var cuts = new List<Int32>();
        var before = 0.0f;
        for (var part = 0; part < bake.Parts.Count; part++)
        {
            _partStarts[part] = start;
            var track = bake.Parts[part].Camera.Cuts;
            var partFrames = bake.Parts[part].PartFrames;
            // A part's last row is the next one's first, read once
            var rows = part + 1 < bake.Parts.Count ? partFrames : partFrames + 1;
            for (var row = 0; row < rows; row++)
            {
                var value = CutAt(track, row);
                if (value > 0 && before <= 0)
                {
                    cuts.Add(start + row);
                }

                before = value;
            }

            start += partFrames;
        }

        _cuts = cuts.ToArray();
        Frames = bake.Parts.Count == 0 ? 0 : bake.Parts[0].Frames;
    }

    public CutscenePreviewBake Bake => _bake;

    /// <summary>
    /// The frames the game plays, the cutscene's length (a length of whole parts a frame more)
    /// </summary>
    public Int32 Frames { get; }

    /// <summary>
    /// The global frames of the cuts, each shot after the first taken during the frame before
    /// </summary>
    public IReadOnlyList<Int32> Cuts => _cuts;

    /// <summary>
    /// The shot playing at the time: one more for every cut it's past the frame before of
    /// </summary>
    public Int32 ShotAt(Double frame) => _cuts.Count(cut => frame > cut - 1);

    /// <summary>
    /// What plays at the frame of the cutscene's clock, its last frame past its end
    /// </summary>
    public CutsceneMoment At(Double frame)
    {
        if (_bake.Parts.Count == 0)
        {
            return new CutsceneMoment([], null);
        }

        frame = Math.Clamp(frame, 0, Math.Max(Frames - 1, 0));
        var part = Array.FindLastIndex(_partStarts, start => start <= Math.Floor(frame));
        part = Math.Max(part, 0);
        var cutscene = _bake.Parts[part];
        var partFrame = frame - _partStarts[part];
        var row = Math.Clamp((Int32)Math.Floor(partFrame), 0, Math.Max(cutscene.PartFrames - 1, 0));
        var share = (Single)Math.Clamp(partFrame - row, 0, 1);
        var actors = new List<ActorMoment>(cutscene.InstanceTracks.Count);
        for (var track = 0; track < cutscene.InstanceTracks.Count; track++)
        {
            var instance = cutscene.InstanceTracks[track];
            var values = Read(instance.Values, row, share, turns: 3);
            var jointFrame = Math.Clamp(partFrame * JointSteps / TwinCutscene.AnimationFrames, 0, JointSteps);
            actors.Add(new ActorMoment(_bake.TrackActors[track], new vec3(values[0], values[1], values[2]), new vec3(values[3], values[4], values[5]),
                values[6] > ShownAbove, BodyOf(part, track), jointFrame));
        }

        ShotMoment? camera = null;
        if (cutscene.Camera.Shots.Count > 0)
        {
            var shot = Math.Clamp(ShotAt(frame), 0, cutscene.Camera.Shots.Count - 1);
            var values = Read(cutscene.Camera.Shots[shot], row, share, turns: 3);
            camera = new ShotMoment(shot, _bake.Shots.Count > shot ? _bake.Shots[shot] : null, new vec3(values[0], values[1], values[2]),
                new vec3(values[3], values[4], values[5]), values[6]);
        }

        return new CutsceneMoment(actors, camera);
    }

    /// <summary>
    /// The actor's joints and blend shapes at the moment, played the way the game plays an animation (the OGI's joints past the track's at
    /// their bind pose)
    /// </summary>
    public static ActorPose PoseOf(ActorMoment actor, OGIData ogi)
    {
        var animation = actor.Body;
        var steps = Math.Max(animation.MainAnimation.AnimatedTransformations.Count - 1, 0);
        var first = Math.Clamp((Int32)Math.Floor(actor.JointFrame), 0, steps);
        var second = Math.Min(first + 1, steps);
        var share = (Single)Math.Clamp(actor.JointFrame - first, 0, 1);
        var joints = new List<JointPose>();
        var count = Math.Min(animation.MainAnimation.JointSettings.Count, ogi.Joints.Count);
        for (var joint = 0; joint < count; joint++)
        {
            var (translation, rotation, scale) = animation.GetJointPose(joint, ogi, first, second, share);
            joints.Add(new JointPose(joint, !animation.MainAnimation.JointSettings[joint].IndependentScaling, translation, rotation, scale));
        }

        Single[]? weights = null;
        if (animation.FacialAnimation.JointSettings.Count > 0)
        {
            var facialFrames = Math.Max(animation.FacialAnimation.AnimatedTransformations.Count - 1, 0);
            var from = animation.GetAnimationSampleForMorphAnimation(Math.Min(first, facialFrames)).Weights;
            var to = animation.GetAnimationSampleForMorphAnimation(Math.Min(second, facialFrames)).Weights;
            weights = from.Select((weight, index) => weight + (to[index] - weight) * share).ToArray();
        }

        return new ActorPose(joints, weights);
    }

    // The game's ShownAbove
    private const Single ShownAbove = 0.5f;

    // A block's first joint's channels a share of the way from the row to the next, the turns among them the shorter way round
    private static Single[] Read(TwinCutsceneFloats block, Int32 row, Single share, Int32 turns)
    {
        if (block.Frames == 0)
        {
            return new Single[7];
        }

        var now = block.ChannelsAt(Math.Min(row, block.Frames - 1));
        var next = block.ChannelsAt(Math.Min(row + 1, block.Frames - 1));
        var values = new Single[now.Length];
        for (var channel = 0; channel < now.Length; channel++)
        {
            var current = (Double)now[channel];
            var coming = (Double)next[channel];
            if (channel >= turns && channel < turns + 3)
            {
                var difference = current - coming;
                if (difference > Math.PI)
                {
                    current -= Math.PI * 2;
                }
                else if (difference < -Math.PI)
                {
                    current += Math.PI * 2;
                }
            }

            values[channel] = (Single)(coming * share + current * (1 - share));
        }

        return values;
    }

    private static Single CutAt(TwinCutsceneShorts cuts, Int32 row)
    {
        if (cuts.Frames == 0 || cuts.Joints.Count == 0)
        {
            return 0;
        }

        return cuts.ChannelsAt(Math.Min(row, cuts.Frames - 1))[0];
    }

    // The part's joints and blend shapes of the track as an animation
    private AnimationData BodyOf(Int32 part, Int32 track)
    {
        if (_bodies.TryGetValue((part, track), out var body))
        {
            return body;
        }

        var instance = _bake.Parts[part].InstanceTracks[track];
        body = new AnimationData { TotalFrames = TwinCutscene.AnimationFrames, DefaultFPS = TwinCutscene.FramesPerSecond };
        var joints = BytesOf(instance.Joints);
        body.MainAnimation.Read(new BinaryReader(new MemoryStream(joints)), joints.Length);
        if (instance.BlendShapes is { } blendShapes)
        {
            var face = BytesOf(blendShapes);
            body.FacialAnimation.Read(new BinaryReader(new MemoryStream(face)), face.Length);
        }

        _bodies[(part, track)] = body;
        return body;
    }

    private static Byte[] BytesOf(TwinCutsceneShorts block)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        block.Write(writer);
        writer.Flush();
        return stream.ToArray();
    }
}

/// <summary>
/// What a cutscene shows at a moment: every actor's track and the camera's shot, none without shots
/// </summary>
internal sealed record CutsceneMoment(IReadOnlyList<ActorMoment> Actors, ShotMoment? Camera);

/// <summary>
/// An actor at a moment, in the queuing instance's space: where it is, its turns in radians (about X, then Y, then Z), whether it's shown, its
/// part's body and the frame of it shown
/// </summary>
internal sealed record ActorMoment(Int32 Actor, vec3 Position, vec3 Turns, bool Visible, AnimationData Body, Double JointFrame);

/// <summary>
/// The camera at a moment, in the queuing instance's space: the shot's index, the shot, where it is, its turns in radians and its field of
/// view in radians
/// </summary>
internal sealed record ShotMoment(Int32 Index, CutsceneShot? Shot, vec3 Position, vec3 Turns, Single FieldOfView);

/// <summary>
/// An actor's joints at a moment and its blend shapes' weights
/// </summary>
internal sealed record ActorPose(IReadOnlyList<JointPose> Joints, Single[]? Weights);

internal sealed record JointPose(Int32 Index, bool InheritScale, vec3 Translation, quat Rotation, vec3 Scale);
