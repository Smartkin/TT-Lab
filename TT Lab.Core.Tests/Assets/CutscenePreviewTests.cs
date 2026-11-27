using GlmSharp;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Code.Resolvers;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Instance;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using Twinsanity.AgentLab;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.Animation;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using Vector3 = Twinsanity.TwinsanityInterchange.Common.Vector3;

namespace TT_Lab.Tests.Assets;

// What the cutscene editor plays: the parts the build bakes (CutsceneBaker.BakeForPreview) played the way the game plays them
// (CutscenePlayback), the camera looked through with the game's lens (CutsceneView), Takes over and Copy, and the queuing object's template
[Collection(ProjectCollection.Name)]
public sealed class CutscenePreviewTests : IDisposable
{
    private const uint WalkId = 0x10;
    private const int Joints = 3;

    private readonly TestProject _project = new();
    private readonly OGI _ogi;
    private readonly GameObject _queuing;
    private readonly Cutscene _cutscene;

    public CutscenePreviewTests()
    {
        _ogi = AddOgi("Actor");
        _queuing = _project.Add(new GameObject(), "QUEUER", 0x30, _project.Project.Ps2Package);
        _queuing.SetData(new GameObjectData(_queuing) { ModelSlots = [new ModelSlot(), new ModelSlot { Ogi = _ogi.URI }] });
        _cutscene = _project.Add(new Cutscene(), "CUT", 0, _project.Project.Ps2Package);
    }

    public void Dispose() => _project.Dispose();

    private OGI AddOgi(string name)
    {
        var ogi = _project.Add(new OGI(), name, 0x5, _project.Project.Ps2Package);
        ogi.SetData(new OGIData(ogi)
        {
            Joints = Enumerable.Range(0, Joints).Select(index => new TwinJoint
            {
                Index = (byte)index, ParentIndex = (byte)(index == 0 ? 255 : index - 1), Id = 255, ChildCount = (byte)(index + 1 < Joints ? 1 : 0),
                LocalTranslation = new Vector4(0, index * 0.5f, 0, 1), LocalRotation = new Vector4(0, 0, 0, 1), WorldTranslation = new Vector4(0, index * 0.5f, 0, 1),
                AdditionalAnimationRotation = new Vector4(0, 0, 0, 1)
            }).ToList(),
            Animations = [new AnimationData { ID = WalkId, Name = "Walk", TotalFrames = 40, DefaultFPS = 25, MainAnimation = TestAnimations.CreateTwinAnimation(40, Joints) }]
        });
        return ogi;
    }

    private CutsceneData NewCutscene(int frames)
    {
        return new CutsceneData(_cutscene)
        {
            Frames = frames,
            QueuingObject = _queuing.URI,
            Actors =
            [
                new CutsceneActor
                {
                    Name = "Crash", Ogi = _ogi.URI, ModelSlot = 1,
                    X = new CutsceneChannel(new CutsceneKey { Frame = 0, Value = 0, Interpolation = CutsceneInterpolation.Linear }, new CutsceneKey { Frame = 200, Value = 20 }),
                    Clips = [new CutsceneClip { Animation = WalkId, Start = 0, Length = frames }]
                }
            ],
            Camera = new CutsceneCamera { Shots = [new CutsceneShot { Name = "Wide" }, new CutsceneShot { Name = "Close", Start = 100 }, new CutsceneShot { Name = "Far", Start = 150 }] }
        };
    }

    private static IReadOnlyList<LabURI> Slots(CutsceneData data) => ((IAsset)AssetManager.Get().GetAsset(data.QueuingObject)).GetData<GameObjectData>().OGISlots;

    [Fact]
    public void ThePreviewPlaysThePartsTheBuildWrites()
    {
        var data = NewCutscene(300);

        var preview = CutsceneBaker.BakeForPreview(data, Slots(data));
        var built = CutsceneBaker.Bake(data, 0);

        Assert.Null(preview.Refusal);
        Assert.Equal(built.Select(part => part.ToBytes()), preview.Parts.Select(part => part.ToBytes()));
        Assert.Equal([0], preview.TrackActors);
        var playback = new CutscenePlayback(preview);
        Assert.Equal(301, playback.Frames);
        // Halfway between two frames, the values halfway between them
        var actor = Assert.Single(playback.At(10.5).Actors);
        Assert.Equal(1.05f, actor.Position.x, 4);
        Assert.True(actor.Visible);
        // The joints of the second part from its start, the 150 frames over its 6 seconds
        Assert.Equal(75.0 * 149 / 150, playback.At(225).Actors[0].JointFrame, 6);
    }

    // The game blends the cuts from a frame into the next: the camera takes a shot during the frame before its cut, at a part's start too
    [Fact]
    public void TheCameraTakesAShotDuringTheFrameBeforeItsCut()
    {
        var playback = new CutscenePlayback(CutsceneBaker.BakeForPreview(NewCutscene(300), null));

        Assert.Equal([100, 150], playback.Cuts);
        Assert.Equal(0, playback.At(99).Camera!.Index);
        Assert.Equal(1, playback.At(99.01).Camera!.Index);
        Assert.Equal("Close", playback.At(100).Camera!.Shot!.Name);
        Assert.Equal(1, playback.At(149).Camera!.Index);
        Assert.Equal(2, playback.At(149.5).Camera!.Index);
        Assert.Equal(2, playback.At(299).Camera!.Index);
    }

    // ReadTrackAngle: from 170 degrees to -170 the turn goes through 180, not 0
    [Fact]
    public void TurnsGoTheShorterWayRound()
    {
        var data = NewCutscene(50);
        data.Actors[0].TurnY = new CutsceneChannel(new CutsceneKey { Frame = 0, Value = 170, Interpolation = CutsceneInterpolation.Linear }, new CutsceneKey { Frame = 1, Value = -170 });

        var turn = new CutscenePlayback(CutsceneBaker.BakeForPreview(data, Slots(data))).At(0.5).Actors[0].Turns.y;

        Assert.Equal(MathF.PI, MathF.Abs(turn), 4);
    }

    // What the build refuses still plays in the editor, saying why
    [Fact]
    public void WhatTheBuildRefusesStillPlays()
    {
        var data = NewCutscene(100);
        data.QueuingObject = LabURI.Empty;
        data.Camera.Shots.Clear();

        var preview = CutsceneBaker.BakeForPreview(data, null);

        Assert.Equal("Its camera has no shot, the game plays the first one from the start", preview.Refusal);
        Assert.Single(preview.Parts[0].InstanceTracks);
        Assert.Null(new CutscenePlayback(preview).At(5).Camera);
        Assert.Equal(CutsceneBaker.WhyRefused(data), preview.Refusal);
    }

    // Moving a key bakes only the values again, the joints of the same clips are kept
    [Fact]
    public void TheJointsOfTheSameClipsAreKept()
    {
        var cache = new CutsceneJointCache();
        var data = NewCutscene(300);
        var first = CutsceneBaker.BakeForPreview(data, Slots(data), cache);
        Assert.Equal(3, cache.Count);

        data.Actors[0].X.Keys[1].Value = 5;
        var second = CutsceneBaker.BakeForPreview(data, Slots(data), cache);

        Assert.Equal(3, cache.Count);
        Assert.Same(first.Parts[1].InstanceTracks[0].Joints, second.Parts[1].InstanceTracks[0].Joints);
        Assert.NotEqual(first.Parts[1].InstanceTracks[0].Values.FrameValues[10][0], second.Parts[1].InstanceTracks[0].Values.FrameValues[10][0]);

        data.Actors[0].Clips[0].TrimStart = 3;
        var third = CutsceneBaker.BakeForPreview(data, Slots(data), cache);
        Assert.NotSame(first.Parts[1].InstanceTracks[0].Joints, third.Parts[1].InstanceTracks[0].Joints);
    }

    // TT Lab's camera looks down its -Z and its frame is shown mirrored: looking through the game's camera it looks along the camera's Z, up
    // its Y, its X on the shown frame's right, the game's lens fitting the 4:3 frame in the viewport
    [Fact]
    public void LookingThroughTheCameraIsTheGamesView()
    {
        var origin = CutsceneView.OriginOf(new Vector3(10, 0, -4), new Vector3(0, 90, 0));
        var camera = CutsceneView.PlaceOf(origin, new vec3(0, 2, 0), new vec3(glm.Radians(20f), glm.Radians(30f), 0));

        var view = CutsceneView.ViewOf(camera);

        AssertClose(camera.Column2.xyz, -view.Column2.xyz);
        AssertClose(camera.Column1.xyz, view.Column1.xyz);
        // GL's X is the shown frame's left
        AssertClose(camera.Column0.xyz, -view.Column0.xyz);
        AssertClose(camera.Column3.xyz, view.Column3.xyz);
        AssertClose(camera.Column2.xyz, CutsceneView.GameCameraOf(view).Column2.xyz);

        var (wide, wideFrame) = CutsceneView.LensOf(glm.Radians(45f), new vec2(1600, 900));
        Assert.Equal(glm.Radians(45f), wide, 5);
        Assert.Equal(new vec4(200, 0, 1200, 900), wideFrame);
        var (tall, tallFrame) = CutsceneView.LensOf(glm.Radians(45f), new vec2(800, 1200));
        Assert.Equal(new vec4(0, 300, 800, 600), tallFrame);
        Assert.Equal(MathF.Tan(glm.Radians(45f) / 2) * 1200 / 600, MathF.Tan(tall / 2), 5);
    }

    // A camera placed in the world keyed back: its values in the queuing instance's space, the turns nearest the ones it had
    [Fact]
    public void AViewKeysTheShotsValuesInTheInstancesSpace()
    {
        var origin = CutsceneView.OriginOf(new Vector3(3, 1, 2), new Vector3(0, 45, 0));
        var turns = new vec3(10, 350, 5);
        var world = CutsceneView.PlaceOf(origin, new vec3(1, 2, 3), turns * (MathF.PI / 180));

        var (position, keyed) = CutsceneView.ValuesOf(origin, world, new vec3(0, 340, 0));

        AssertClose(new vec3(1, 2, 3), position);
        AssertClose(turns, keyed, 1e-3f);
    }

    private static void AssertClose(vec3 expected, vec3 actual, float within = 1e-4f)
    {
        Assert.True((expected - actual).Length < within, $"{actual} is not {expected}");
    }

    // An actor of a character's first model takes the character over, a character of a linked chunk too; any other OGI is a copy
    [Fact]
    public void AnActorOfACharactersFirstModelTakesItOver()
    {
        var other = AddOgi("Prop");
        var crash = AddObject("CRASH", 0x40, ITwinObject.ObjectType.Character, _ogi.URI);
        var prop = AddObject("PROP", 0x41, ITwinObject.ObjectType.GenericObject, other.URI);
        var cortex = AddOgi("Cortex");
        var linkedCharacter = AddObject("CORTEX", 0x42, ITwinObject.ObjectType.Character, cortex.URI);
        var linked = AddChunk("levels/linked", AddInstance("Cortex", "levels/linked", linkedCharacter));
        var links = _project.Add(new ChunkLinks(), "Links", 0, _project.Project.Ps2Package);
        links.SetData(new ChunkLinksData(links) { Links = [new ChunkLink { Path = linked.URI }] });
        var crashInstance = AddInstance("Crash", "levels/beach", crash);
        var chunk = AddChunk("levels/beach", crashInstance, AddInstance("Prop", "levels/beach", prop), links);

        var takenOver = CutsceneActors.TakenOverIn(chunk);

        Assert.Equal(crashInstance.URI, takenOver[_ogi.URI]);
        Assert.True(CutsceneActors.TakesOver(cortex.URI, chunk));
        Assert.False(CutsceneActors.TakesOver(other.URI, chunk));
        Assert.False(CutsceneActors.TakesOver(_ogi.URI, null));
    }

    private GameObject AddObject(string name, uint id, ITwinObject.ObjectType type, LabURI ogi)
    {
        var gameObject = _project.Add(new GameObject(), name, id, _project.Project.Ps2Package);
        gameObject.SetData(new GameObjectData(gameObject) { Type = type, ModelSlots = [new ModelSlot { Ogi = ogi }] });
        return gameObject;
    }

    private ObjectInstance AddInstance(string name, string chunk, GameObject gameObject)
    {
        var instance = _project.Add(new ObjectInstance { Chunk = chunk, AdditionalPath = chunk, LayoutID = 0 }, name, 0, _project.Project.Ps2Package);
        instance.SetData(new ObjectInstanceData(instance) { ObjectId = gameObject.URI });
        return instance;
    }

    private LevelChunk AddChunk(string path, params IAsset[] resources)
    {
        var chunk = new LevelChunk(_project.Project.Ps2Package.URI, path.Split('/').Last()) { AdditionalPath = path, ChunkResources = resources.Select(resource => resource.URI).ToList() };
        chunk.RegenerateUri();
        AssetManager.Get().AddAsset(chunk);
        return chunk;
    }

    // The template the queuing object gets compiles against the version's commands, naming the cutscene
    [Fact]
    public void TheQueuingObjectsTemplateCompiles()
    {
        _cutscene.SetData(NewCutscene(300));
        var script = CutsceneTemplate.Script("COM_CUT_PLAYS", "CUT", 300);

        var status = AgentLabCompiler.Check(script, "ActionDefinitionsPs2.lab", new LabReferenceResolver(_queuing));

        Assert.False(status.IsError, status.Message);
        Assert.Contains("Delay = 22.0;", script);
        Assert.Contains("QueueObjectVideo(CUT);", script);
    }

    // An unpacked cutscene still as it was plays its kept parts, which the build writes whatever a bake would give; edited it's baked again
    [Fact]
    public void AnUneditedUnpackedCutscenePlaysItsKeptParts()
    {
        var data = NewCutscene(200);
        var kept = CutsceneBaker.Bake(data, 3);
        // The disc's parts: the actor somewhere a bake of the data wouldn't put it
        kept[0].InstanceTracks[0].Values = TwinCutsceneFloats.OfFrames(Enumerable.Range(0, 151).Select(frame => new float[] { 7, 0, 0, 0, 0, 0, 1 }).ToList());
        data.Kept = new CutsceneKeptFile { Parts = kept.Select(part => part.ToBytes()).ToList(), DataHash = data.FilesHashOf(3) };

        var preview = CutsceneBaker.BakeForPreview(data, Slots(data), number: 3);

        Assert.Equal(7, new CutscenePlayback(preview).At(10).Actors[0].Position.x);
        Assert.Null(preview.Refusal);
        data.Actors[0].X.Keys.Add(new CutsceneKey { Frame = 0, Value = 1 });
        var edited = new CutscenePlayback(CutsceneBaker.BakeForPreview(data, Slots(data), number: 3)).At(10).Actors[0].Position.x;
        Assert.Equal(data.Actors[0].X.ValueAt(10, 0), edited, 3);
    }

    // What the editor lists of why a cutscene won't build: a PS2 project of NTSC 1.00 takes none
    [Fact]
    public void TheEditorListsWhatTheBuildRefuses()
    {
        var data = NewCutscene(200);
        _cutscene.SetData(data);
        Assert.Empty(CutsceneFiles.Refusals(_project.Project, _cutscene, data));

        _project.Project.RecordRelease(new ReleaseRecord("PS2", DiscRelease.Ps2Ntsc100, "PS2 NTSC 1.00", "SLUS_209.09", new string('e', 64), new string('f', 64)));

        Assert.Equal([CutsceneFiles.WhyNoCutscenes(_project.Project, TT_Lab.Project.Project.GamePlatform.PS2)!], CutsceneFiles.Refusals(_project.Project, _cutscene, data));
    }

    // Playing once through its instance's persistent flag in the saved store (bits 6 and 7) shifts the flag slots of the chunk's instances
    // made after it that keep theirs in that store, which games save; a flag of the other store is cleared whenever the chunk loads
    [Fact]
    public void APlayedOnceCutsceneWarnsAboutTheFlagSlotsItShifts()
    {
        var queued = AddObject("QUEUED", 0x50, ITwinObject.ObjectType.GenericObject, LabURI.Empty);
        var instance = AddInstance("Queuing", "levels/beach", queued);
        var before = AddInstance("Before", "levels/beach", queued);
        var after = AddInstance("After", "levels/beach", queued);
        (instance.ID, before.ID, after.ID) = (5, 2, 9);
        var flagged = CutsceneFiles.PlaysOnceFlags;
        ((IAsset)instance).GetData<ObjectInstanceData>().StateFlags = flagged;
        ((IAsset)before).GetData<ObjectInstanceData>().StateFlags = flagged;
        var chunk = AddChunk("levels/beach", instance, before, after);
        var data = NewCutscene(100);
        data.PreviewChunk = chunk.URI;
        data.PreviewInstance = instance.URI;
        data.PlaysOnce = true;

        Assert.Null(CutsceneFiles.FlagSlotWarning(data, "CUT"));
        ((IAsset)after).GetData<ObjectInstanceData>().StateFlags = Twinsanity.TwinsanityInterchange.Enumerations.Enums.InstanceState.PersistentFlag;
        Assert.Null(CutsceneFiles.FlagSlotWarning(data, "CUT"));
        ((IAsset)after).GetData<ObjectInstanceData>().StateFlags = flagged;
        Assert.Contains("1 instances made after it keeping a flag in the saved store", CutsceneFiles.FlagSlotWarning(data, "CUT"));
        data.PlaysOnce = false;
        Assert.Null(CutsceneFiles.FlagSlotWarning(data, "CUT"));
    }

    // The template's timeout is the cutscene's length when it was made: a cutscene grown past it less the margin is warned about while the
    // queuing object runs the template made for it and that still waits with its Timeout packet
    [Fact]
    public void ACutsceneLongerThanItsTemplatesTimeoutIsWarnedAbout()
    {
        var data = NewCutscene(100);
        _cutscene.SetData(data);
        var graph = _project.Add(new BehaviourGraph(), CutsceneTemplate.BehaviourName(_cutscene), 0x41, _project.Project.Ps2Package);
        var script = CutsceneTemplate.Script(graph.Name, "CUT", 100);
        graph.SetData(new TT_Lab.AssetData.Code.Behaviour.BehaviourGraphData(graph) { Graph = script });
        ((IAsset)_queuing).GetData<GameObjectData>().TriggerBehaviours.Add(new TT_Lab.AssetData.Code.Object.ObjectTriggerBehaviourData { TriggerBehaviour = graph.URI, MessageID = 1 });

        Assert.Equal(14.0, CutsceneTemplate.TimeoutOf(script));
        Assert.Null(CutsceneTemplate.TimeoutWarning(_cutscene, data));
        data.Frames = 250;
        Assert.Contains("COM_CTS_CUT's Timeout packet cancels it after 14.0 s: give the packet's Delay 20.0 s", CutsceneTemplate.TimeoutWarning(_cutscene, data));

        // The user's own waiting, or another graph running it, is theirs
        ((IAsset)graph).GetData<TT_Lab.AssetData.Code.Behaviour.BehaviourGraphData>().Graph = script.Replace("packet Timeout", "packet Wait").Replace("ControlPacket(Timeout)", "ControlPacket(Wait)");
        Assert.Null(CutsceneTemplate.TimeoutWarning(_cutscene, data));
        ((IAsset)graph).GetData<TT_Lab.AssetData.Code.Behaviour.BehaviourGraphData>().Graph = script;
        ((IAsset)_queuing).GetData<GameObjectData>().TriggerBehaviours.Clear();
        Assert.Null(CutsceneTemplate.TimeoutWarning(_cutscene, data));
    }
}
