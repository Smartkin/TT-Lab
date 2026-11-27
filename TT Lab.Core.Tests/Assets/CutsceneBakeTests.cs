using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Graphics;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.Animation;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using static Twinsanity.TwinsanityInterchange.Common.Animation.Enums;

namespace TT_Lab.Tests.Assets;

// A cutscene baked into the game's parts (CutsceneBaker), read back through TwinTech's reader the way the game reads them
[Collection(ProjectCollection.Name)]
public sealed class CutsceneBakeTests : IDisposable
{
    private const uint WalkId = 0x10;
    private const uint FastId = 0x11;
    private const uint FaceId = 0x12;
    private const int Joints = 3;

    private readonly TestProject _project = new();
    private readonly OGI _ogi;
    private readonly GameObject _queuing;
    private readonly Cutscene _cutscene;

    public CutsceneBakeTests()
    {
        _ogi = AddOgi("Actor", Joints, blendShapes: 2);
        _queuing = _project.Add(new GameObject(), "QUEUER", 0x30, _project.Project.Ps2Package);
        _queuing.SetData(new GameObjectData(_queuing) { ModelSlots = [new ModelSlot(), new ModelSlot { Ogi = _ogi.URI }] });
        _cutscene = _project.Add(new Cutscene(), "CUT", 0, _project.Project.Ps2Package);
    }

    public void Dispose() => _project.Dispose();

    // A skeleton of a chain of joints, animations of TestAnimations' values: Walk 40 frames at 25 a second, Fast 40 at 50, Face 30 with two shapes
    private OGI AddOgi(string name, int joints, int blendShapes = 0, bool exitPoint = false)
    {
        var ogi = _project.Add(new OGI(), name, 0x5, _project.Project.Ps2Package);
        var data = new OGIData(ogi)
        {
            Joints = Enumerable.Range(0, joints).Select(index => new TwinJoint
            {
                Index = (byte)index, ParentIndex = (byte)(index == 0 ? 255 : index - 1), Id = 255, ChildCount = (byte)(index + 1 < joints ? 1 : 0),
                LocalTranslation = new Vector4(0, index * 0.5f, 0, 1), LocalRotation = new Vector4(0, 0, 0, 1), WorldTranslation = new Vector4(0, index * 0.5f, 0, 1),
                AdditionalAnimationRotation = new Vector4(0, 0, 0, 1)
            }).ToList(),
            Animations =
            [
                new AnimationData { ID = WalkId, Name = "Walk", TotalFrames = 40, DefaultFPS = 25, MainAnimation = TestAnimations.CreateTwinAnimation(40, joints) },
                new AnimationData { ID = FastId, Name = "Fast", TotalFrames = 40, DefaultFPS = 50, MainAnimation = TestAnimations.CreateTwinAnimation(40, joints, variant: 1) },
                new AnimationData { ID = FaceId, Name = "Face", TotalFrames = 30, DefaultFPS = 25, MainAnimation = TestAnimations.CreateTwinAnimation(30, joints, variant: 2), FacialAnimation = Face(30, 2) }
            ]
        };
        if (exitPoint)
        {
            data.ExitPoints.Add(new TwinExitPoint());
        }

        if (blendShapes > 0)
        {
            var blendSkin = _project.Add(new BlendSkin(), $"{name} Face", 0, _project.Project.Ps2Package);
            blendSkin.SetData(new BlendSkinData(blendSkin) { BlendsAmount = blendShapes });
            data.BlendSkin = blendSkin.URI;
        }

        ogi.SetData(data);
        return ogi;
    }

    private static short FaceWeight(int frame, int shape) => (short)(shape == 0 ? frame * 100 : 4096 - frame * 50);

    private static TwinMorphAnimation Face(int frames, int shapes)
    {
        var face = new TwinMorphAnimation { TotalFrames = (ushort)frames };
        var settings = new MorphJointSettings { FacialShapesAmount = (byte)shapes };
        for (var shape = 0; shape < shapes; shape++)
        {
            settings.AnimationMorph[shape] = TransformType.Animated;
        }

        face.JointSettings.Add(settings);
        for (var frame = 0; frame < frames; frame++)
        {
            var transformation = new AnimatedTransformation((ushort)shapes);
            transformation.Transforms.AddRange(Enumerable.Range(0, shapes).Select(shape => new Transformation { PureValue = FaceWeight(frame, shape) }));
            face.AnimatedTransformations.Add(transformation);
        }

        return face;
    }

    private CutsceneData NewCutscene(int frames, params CutsceneClip[] clips)
    {
        return new CutsceneData(_cutscene)
        {
            Frames = frames,
            QueuingObject = _queuing.URI,
            Actors = [new CutsceneActor { Name = "Crash", Ogi = _ogi.URI, ModelSlot = 1, Clips = [..clips] }],
            Camera = new CutsceneCamera { Shots = [new CutsceneShot { FieldOfView = CutsceneChannel.Of(45) }] }
        };
    }

    // The joints the part's block has, read as the animation it is
    private static AnimationData JointsOf(TwinCutsceneShorts block)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        block.Write(writer);
        var bytes = stream.ToArray();
        var animation = new AnimationData();
        animation.MainAnimation.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);
        return animation;
    }

    private static short[] Raw(AnimationData animation, int joint, int frame) => TlmAnimations.GetRawValues(animation, joint, frame);

    private AnimationData Animation(uint id) => ((IAsset)_ogi).GetData<OGIData>().Animations.Single(animation => animation.ID == id);

    private static TwinCutscene Read(TwinCutscene part) => TwinCutscene.FromBytes(part.ToBytes());

    // Degrees made radians in floats, as close as their roundings
    private static void AssertClose(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.True(Math.Abs(expected[i] - actual[i]) < 1e-6f, $"{actual[i]} at {i}, not {expected[i]}");
        }
    }

    [Fact]
    public void PartsAre150FramesWithAFrameMoreOfEveryTrack()
    {
        var data = NewCutscene(300);
        var actor = data.Actors[0];
        actor.X = new CutsceneChannel(new CutsceneKey { Frame = 0, Value = 0, Interpolation = CutsceneInterpolation.Linear }, new CutsceneKey { Frame = 300, Value = 30 });
        actor.TurnY = CutsceneChannel.Of(90);
        actor.Visible = new CutsceneChannel(new CutsceneKey { Frame = 0, Value = 1, Interpolation = CutsceneInterpolation.Linear }, new CutsceneKey { Frame = 100, Value = 0 });

        var parts = CutsceneBaker.Bake(data, 7).Select(Read).ToList();

        // 300 frames are two whole parts: the game asks for the part after a last part of 150, so it's written with a frame more
        Assert.Equal([(301, 150, 7, 0), (301, 150, 7, 1), (301, 1, 7, 2)], parts.Select(part => ((int)part.Frames, (int)part.PartFrames, (int)part.Number, (int)part.Part)));
        Assert.All(parts, part => Assert.Equal((1, 0, 0), (part.InstanceTracks.Count, part.SoundTracks.Count, part.EmitterTracks.Count)));
        var second = parts[1].InstanceTracks[0];
        Assert.Equal((ushort)1, second.ModelSlot);
        Assert.Equal(151, second.Values.Frames);
        AssertClose([15.0f, 0, 0, 0, MathF.PI / 2, 0, 0], second.Values.ChannelsAt(0));
        Assert.Equal(30.0f, second.Values.ChannelsAt(150)[0]);
        // The visibility steps at its key whatever the key says, the end values are the last frame's
        var first = parts[0].InstanceTracks[0];
        Assert.Equal([1.0f, 0.0f], new[] { 99, 100 }.Select(frame => first.Values.ChannelsAt(frame)[6]));
        AssertClose([30.0f, 0, 0, 0, MathF.PI / 2, 0, 0], first.EndValues.ChannelsAt(0));
        Assert.All(parts, part => Assert.Equal(TwinCutscene.AnimationFrames, part.InstanceTracks[0].Joints.Frames));
        // Values that never change over a part are a frame of statics, which the game reads at every frame
        Assert.Equal(1, parts[2].InstanceTracks[0].Values.Frames);
    }

    [Fact]
    public void ShotsArePlayedOnByTheirIndexAndCutAt4096()
    {
        var data = NewCutscene(200);
        data.Camera.Shots =
        [
            new CutsceneShot
            {
                Name = "Close", Start = 160, FieldOfView = CutsceneChannel.Of(30),
                X = new CutsceneChannel(new CutsceneKey { Frame = 160, Value = 2, Interpolation = CutsceneInterpolation.Linear }, new CutsceneKey { Frame = 200, Value = 4 })
            },
            new CutsceneShot { Name = "Wide", Start = 50, Z = new CutsceneChannel(new CutsceneKey { Frame = 0, Value = -10, Interpolation = CutsceneInterpolation.Linear }, new CutsceneKey { Frame = 150, Value = -5 }) }
        ];

        var parts = CutsceneBaker.Bake(data, 0).Select(Read).ToList();

        // The first shot by its start plays from the cutscene's start: Wide, then Close from its cut
        Assert.All(parts, part => Assert.Equal(2, part.Camera.Shots.Count));
        var wide = parts[0].Camera.Shots[0];
        Assert.Equal(151, wide.Frames);
        AssertClose([0, 0, -10.0f, 0, 0, 0, MathF.PI / 4], wide.ChannelsAt(0));
        Assert.Equal(-5.0f, wide.ChannelsAt(150)[2]);
        // Close can't be on in the first part: one frame of its start
        Assert.Equal(1, parts[0].Camera.Shots[1].Frames);
        AssertClose([2.0f, 0, 0, 0, 0, 0, MathF.PI / 6], parts[0].Camera.Shots[1].ChannelsAt(0));
        Assert.Equal(51, parts[1].Camera.Shots[1].Frames);
        // The cuts: none in the first part (static 0, which never cuts), 4096 at frame 160 of the cutscene, the second part's 10th
        Assert.Equal((short)0, parts[0].Camera.Cuts.ChannelsAt(0)[0]);
        Assert.Equal(0, parts[0].Camera.Cuts.ValuesAFrame);
        Assert.Equal(Enumerable.Range(0, 51).Select(frame => (short)(frame == 10 ? 4096 : 0)), Enumerable.Range(0, 51).Select(frame => parts[1].Camera.Cuts.ChannelsAt(frame)[0]));
        AssertClose([3.95f, 0, 0, 0, 0, 0, MathF.PI / 6], parts[1].Camera.EndValues.ChannelsAt(0));
    }

    // The game plays a part's 150 frames of joints once over its 6 seconds: frame j at the timeline's j * 150 / 149
    private static double TimelineFrameOf(int jointFrame) => jointFrame * 150.0 / 149;

    // A raw value a share of the way from an animation's frame to the next, the way the baker rounds a pose's translation
    private static void AssertBetween(short[] from, short[] to, double share, short[] baked, int channel = 0)
    {
        var expected = from[channel] + (to[channel] - from[channel]) * share;
        Assert.InRange(baked[channel], expected - 1, expected + 1);
    }

    [Fact]
    public void JointFramesAreThePosesWhereTheGameShowsThem()
    {
        var data = NewCutscene(60, new CutsceneClip { Animation = WalkId, Start = 0, Length = 40 });

        var joints = JointsOf(Read(CutsceneBaker.Bake(data, 0)[0]).InstanceTracks[0].Joints);

        var walk = Animation(WalkId);
        Assert.Equal(Joints, joints.MainAnimation.JointSettings.Count);
        for (var joint = 0; joint < Joints; joint++)
        {
            // On the animation's own frames the frame's values: the part's first, and past the clip's end its last frame held, the
            // cutscene's end too
            Assert.Equal(Raw(walk, joint, 0), Raw(joints, joint, 0));
            Assert.Equal(Raw(walk, joint, 39), Raw(joints, joint, 39));
            Assert.Equal(Raw(walk, joint, 39), Raw(joints, joint, 149));
        }

        // Between them a share of the way, frame 10 of the part shown at 10.07
        foreach (var frame in new[] { 1, 10, 25, 38 })
        {
            var at = TimelineFrameOf(frame);
            AssertBetween(Raw(walk, 0, (int)at), Raw(walk, 0, (int)at + 1), at - (int)at, Raw(joints, 0, frame));
        }

        Assert.NotEqual(Raw(walk, 0, 38), Raw(joints, 0, 38));
    }

    [Fact]
    public void ClipsAreTrimmedLoopedAndPlayedAtTheirRate()
    {
        var walk = Animation(WalkId);
        var fast = Animation(FastId);
        var looped = JointsOf(Read(CutsceneBaker.Bake(NewCutscene(150, new CutsceneClip { Animation = WalkId, Start = 10, Length = 100, TrimStart = 5, TrimEnd = 15 }), 0)[0]).InstanceTracks[0].Joints);
        var quick = JointsOf(Read(CutsceneBaker.Bake(NewCutscene(150, new CutsceneClip { Animation = FastId, Start = 0, Length = 20 }), 0)[0]).InstanceTracks[0].Joints);

        // Frames 5 to 24 of the animation, again and again: before it starts the clip's first pose, the last frame blending into the first
        Assert.Equal(Raw(walk, 1, 5), Raw(looped, 1, 0));
        var shown = TimelineFrameOf(29) - 10;
        AssertBetween(Raw(walk, 0, 24), Raw(walk, 0, 5), shown - 19, Raw(looped, 0, 29));
        shown = TimelineFrameOf(30) - 10 - 20;
        AssertBetween(Raw(walk, 0, 5), Raw(walk, 0, 6), shown, Raw(looped, 0, 30));
        shown = TimelineFrameOf(100) - 10 - 80;
        AssertBetween(Raw(walk, 0, 15), Raw(walk, 0, 16), shown - 10, Raw(looped, 0, 100));
        // Once it's over its last pose: the trimmed animation's last frame, the clip doesn't go on into the first
        Assert.Equal(Raw(walk, 1, 24), Raw(looped, 1, 120));
        // At 50 frames a second two of the animation's a frame, the last one held once it ends
        Assert.Equal(Raw(fast, 2, 0), Raw(quick, 2, 0));
        var fastAt = TimelineFrameOf(5) * 2;
        AssertBetween(Raw(fast, 0, (int)fastAt), Raw(fast, 0, (int)fastAt + 1), fastAt - (int)fastAt, Raw(quick, 0, 5));
        Assert.Equal(Raw(fast, 2, 38), Raw(quick, 2, 25));
    }

    [Fact]
    public void OverlappingClipsCrossfade()
    {
        var data = NewCutscene(100, new CutsceneClip { Animation = WalkId, Start = 0, Length = 40 }, new CutsceneClip { Animation = FastId, Start = 30, Length = 20 });

        var joints = JointsOf(Read(CutsceneBaker.Bake(data, 0)[0]).InstanceTracks[0].Joints);

        var walk = Animation(WalkId);
        var fast = Animation(FastId);
        var before = TimelineFrameOf(29);
        AssertBetween(Raw(walk, 0, 29), Raw(walk, 0, 30), before - 29, Raw(joints, 0, 29));
        // A share of the way from the first to the second over the overlap, their own values on either side of it
        var middle = Raw(joints, 0, 35);
        var from = Raw(walk, 0, 35);
        var to = Raw(fast, 0, 10);
        Assert.InRange(middle[0], Math.Min(from[0], to[0]) + 30, Math.Max(from[0], to[0]) - 30);
        var after = (TimelineFrameOf(45) - 30) * 2;
        AssertBetween(Raw(fast, 0, (int)after), Raw(fast, 0, (int)after + 1), after - (int)after, Raw(joints, 0, 45));
        // Where no clip plays it holds the last pose played
        Assert.Equal(Raw(fast, 0, 38), Raw(joints, 0, 80));
    }

    [Fact]
    public void BlendShapesFollowThePlayingClipsFacialAnimation()
    {
        var data = NewCutscene(60, new CutsceneClip { Animation = FaceId, Start = 0, Length = 30 });

        var track = Read(CutsceneBaker.Bake(data, 0)[0]).InstanceTracks[0];

        Assert.NotNull(track.BlendShapes);
        Assert.Equal((150, 2), (track.BlendShapes!.Frames, track.BlendShapes.Channels));
        Assert.Equal(new[] { FaceWeight(0, 0), FaceWeight(0, 1) }, track.BlendShapes.ChannelsAt(0));
        // Where the game shows the joints' frame 12, at the timeline's 12.08
        var at = TimelineFrameOf(12);
        for (var shape = 0; shape < 2; shape++)
        {
            var expected = FaceWeight(12, shape) + (FaceWeight(13, shape) - FaceWeight(12, shape)) * (at - 12);
            Assert.InRange(track.BlendShapes.ChannelsAt(12)[shape], expected - 1, expected + 1);
        }

        Assert.Equal(new[] { FaceWeight(29, 0), FaceWeight(29, 1) }, track.BlendShapes.ChannelsAt(100));

        // An OGI without a blend skin has none
        var plain = AddOgi("Plain", 2, exitPoint: true);
        ((IAsset)_queuing).GetData<GameObjectData>().ModelSlots.Add(new ModelSlot { Ogi = plain.URI });
        data.Actors.Add(new CutsceneActor { Ogi = plain.URI, ModelSlot = 2 });
        var parts = CutsceneBaker.Bake(data, 0).Select(Read).ToList();
        Assert.Null(parts[0].InstanceTracks[1].BlendShapes);
        Assert.Equal((ushort)2, parts[0].InstanceTracks[1].ModelSlot);
    }

    // The second part's joints go on from where the first's ended: its frame 0 is the timeline's 150, the first's last
    [Fact]
    public void PartsJointsMeetAtTheirBoundary()
    {
        var data = NewCutscene(300, new CutsceneClip { Animation = WalkId, Start = 0, Length = 300 });

        var parts = CutsceneBaker.Bake(data, 0).Select(part => JointsOf(Read(part).InstanceTracks[0].Joints)).ToList();

        var walk = Animation(WalkId);
        // 150 frames of the timeline are 3 times through the 40 frames and 30 more: frame 30 of the animation, as it is
        Assert.Equal(Raw(walk, 1, 30), Raw(parts[0], 1, 149));
        Assert.Equal(Raw(walk, 1, 30), Raw(parts[1], 1, 0));
    }

    [Fact]
    public void AnActorWithoutClipsRestsInItsBindPose()
    {
        var joints = JointsOf(Read(CutsceneBaker.Bake(NewCutscene(10), 0)[0]).InstanceTracks[0].Joints);

        Assert.Equal(new short[] { 0, 2048, 0, 0, 0, 0, 4096, 4096, 4096 }, Raw(joints, 1, 0));
        Assert.Equal(new short[] { 0, 4096, 0, 0, 0, 0, 4096, 4096, 4096 }, Raw(joints, 2, 149));
    }

    [Fact]
    public void WhatTheGameCantPlayIsRefused()
    {
        var data = NewCutscene(60, new CutsceneClip { Animation = WalkId, Start = 0, Length = 40 });
        string Why(Action change)
        {
            var copy = NewCutscene(60, new CutsceneClip { Animation = WalkId, Start = 0, Length = 40 });
            data = copy;
            change();
            return Assert.Throws<InvalidOperationException>(() => CutsceneBaker.Bake(data, 0)).Message;
        }

        Assert.Contains("model slot 5 of QUEUER, which has 2 model slots", Why(() => data.Actors[0].ModelSlot = 5));
        Assert.Contains("model slot 0 of QUEUER, which is empty", Why(() => data.Actors[0].ModelSlot = 0));
        var other = AddOgi("Other", 2, exitPoint: true);
        Assert.Contains("is Other, model slot 1 of QUEUER has Actor", Why(() => data.Actors[0].Ogi = other.URI));
        Assert.Contains("no queuing object", Why(() => data.QueuingObject = LabURI.Empty));
        Assert.Contains("animation 0x99 of Actor, which hasn't got it", Why(() => data.Actors[0].Clips[0].Animation = 0x99));
        Assert.Contains("the game has room for 32 tracks", Why(() => data.Actors = Enumerable.Range(0, 33).Select(_ => data.Actors[0]).ToList()));
        Assert.Contains("16 bits", Why(() => data.Frames = 70000));
        Assert.Contains("no shot", Why(() => data.Camera.Shots.Clear()));
        // The game blends the cuts from a frame into the next: two cuts closer than 3 frames are one
        Assert.Contains("Shot 2 (Third) starts 2 frames after the cut before it", Why(() => data.Camera.Shots.AddRange([new CutsceneShot { Start = 10 }, new CutsceneShot { Name = "Third", Start = 12 }])));
        Assert.Contains("Shot 1 starts at frame -1, its 60 frames are 0 to 59", Why(() => data.Camera.Shots.Add(new CutsceneShot { Start = -1 })));
        Assert.Contains("Shot 1 starts at frame 60, its 60 frames are 0 to 59", Why(() => data.Camera.Shots.Add(new CutsceneShot { Start = 60 })));
        Assert.Contains("Shot 1 (Twin) starts at frame 0 like Shot 0", Why(() => data.Camera.Shots.Add(new CutsceneShot { Name = "Twin" })));
        var spaced = NewCutscene(60);
        spaced.Camera.Shots.AddRange([new CutsceneShot { Start = 10 }, new CutsceneShot { Start = 13 }]);
        Assert.Equal(3, CutsceneBaker.Bake(spaced, 0)[0].Camera.Shots.Count);
        Assert.Contains("number is 0 to 999", Assert.Throws<InvalidOperationException>(() => CutsceneBaker.Bake(NewCutscene(10), 1000)).Message);

        // A model of one joint and no exit points gets no animator: the game draws its rigid models alone
        var rigid = AddOgi("Rigid", 1);
        ((IAsset)_queuing).GetData<GameObjectData>().ModelSlots.Add(new ModelSlot { Ogi = rigid.URI });
        Assert.Contains("has one joint and no exit points", Why(() => data.Actors[0] = new CutsceneActor { Ogi = rigid.URI, ModelSlot = 2 }));
    }

    // An unpacked cutscene's parts are written as they were while it's what it was unpacked as, without baking: what the game can't take of
    // an edited one (cuts 2 frames apart) included. What the files don't hold (music, the preview, names) is no edit
    [Fact]
    public void AnUnpackedFileIsWrittenAsItWasWhileItsWhatItWasUnpackedAs()
    {
        var data = NewCutscene(200, new CutsceneClip { Animation = WalkId, Start = 0, Length = 40 });
        data.Camera.Shots.AddRange([new CutsceneShot { Start = 100 }, new CutsceneShot { Start = 102 }]);
        data.Kept = new CutsceneKeptFile { Parts = [[1, 2, 3], [4, 5]], DataHash = data.FilesHashOf(3) };

        Assert.Equal(new[] { new byte[] { 1, 2, 3 }, new byte[] { 4, 5 } }, CutsceneBaker.PartFiles(data, 3));
        data.Music.Track = 9;
        data.PlaysOnce = true;
        data.Actors[0].Name = "Coco";
        data.Camera.Shots[0].Name = "Wide";
        Assert.Equal(new[] { new byte[] { 1, 2, 3 }, new byte[] { 4, 5 } }, CutsceneBaker.PartFiles(data, 3));
        // A clip of the OGI's animation stands for it: the animation edited, the parts aren't the cutscene any more
        var walk = Animation(WalkId).MainAnimation.AnimatedTransformations[5].Transforms[0];
        walk.PureValue += 100;
        Assert.Null(CutsceneBaker.KeptParts(data, 3));
        walk.PureValue -= 100;
        Assert.NotNull(CutsceneBaker.KeptParts(data, 3));

        // Another number or an edit bakes it, and what the game can't take is refused then
        Assert.Contains("less than 3 frames", Assert.Throws<InvalidOperationException>(() => CutsceneBaker.PartFiles(data, 4)).Message);
        data.Camera.Shots.RemoveAt(2);
        data.Kept.DataHash = data.FilesHashOf(3);
        data.Actors[0].X = CutsceneChannel.Of(1);
        Assert.Null(CutsceneBaker.KeptParts(data, 3));
        Assert.Equal(CutsceneBaker.Bake(data, 3).Select(part => part.ToBytes()), CutsceneBaker.PartFiles(data, 3));
    }
}
