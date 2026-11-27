using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using GlmSharp;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Controls;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Cutscenes;
using Twinsanity.AgentLab;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.Animation;
using Enums = Twinsanity.TwinsanityInterchange.Enumerations.Enums;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// The cutscene's editor: the timeline's edits as the document's steps (keys, clips, shots, actors with their model slots), the gizmo's keys
// at the playhead, and the queuing object's flow (the instance and its trigger placed in the preview chunk, the template behaviour)
[Collection(ProjectCollection.Name)]
public sealed class CutsceneEditorTests : IDisposable
{
    private const uint WalkId = 0x10;
    private const int Joints = 3;

    private readonly TestProject _project = new();
    private readonly Package _package;
    private readonly OGI _ogi;
    private readonly GameObject _queuing;
    private readonly Cutscene _cutscene;

    public CutsceneEditorTests()
    {
        _package = _project.Project.GlobalPackagePS2;
        _project.BuildProjectTree(Path.Combine(_package.Name, "levels"), Path.Combine(_package.Name, "Code"));
        _ogi = AddOgi("Actor");
        _queuing = _project.Add(new GameObject(), "QUEUER", 0x30);
        _queuing.SetData(new GameObjectData(_queuing) { ModelSlots = [new ModelSlot(), new ModelSlot { Ogi = _ogi.URI }] });
        _cutscene = _project.Add(new Cutscene(), "CUT", 0);
        _cutscene.SetData(new CutsceneData(_cutscene)
        {
            Frames = 200,
            QueuingObject = _queuing.URI,
            Actors = [new CutsceneActor { Name = "Crash", Ogi = _ogi.URI, ModelSlot = 1, Clips = [new CutsceneClip { Animation = WalkId, Start = 0, Length = 40 }] }],
            Camera = new CutsceneCamera { Shots = [new CutsceneShot { Name = "Wide", X = CutsceneChannel.Of(2), FieldOfView = CutsceneChannel.Of(45) }] }
        });
        _project.GetFolder(_package, "Code").AddChild(_cutscene);
        // A new chunk has Crash, its ground stands on a surface
        var crash = _project.Add(new GameObject(), "Crash", 0x0);
        crash.SetData(new GameObjectData(crash) { Name = "Crash" });
        var surface = new CollisionSurface { Chunk = "default" };
        surface.Parameters.Add(CollisionSurface.EditorColorParameter, CollisionSurface.DefaultColors[0]);
        _project.Add(surface, "Surface", 0x0);
    }

    public void Dispose()
    {
        CutsceneDialogues.Reset();
        _project.Dispose();
    }

    private OGI AddOgi(string name)
    {
        var ogi = _project.Add(new OGI(), name, 0x5);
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

    private (DocumentViewModel Document, CutsceneEditorViewModel Editor) Open(ViewportViewModel? viewport = null)
    {
        var document = new DocumentViewModel(_cutscene, viewport);
        document.Initialize();
        viewport?.Init(document);
        return (document, new CutsceneEditorViewModel(document, viewport));
    }

    private CutsceneData Data => ((IAsset)_cutscene).GetData<CutsceneData>();

    private static int LaneOf(CutsceneEditorViewModel editor, TimelineLaneKind kind, int actor = 0) =>
        editor.Lanes.Select((lane, index) => (lane, index)).First(entry => entry.lane.Kind == kind && (entry.lane.Actor == actor || entry.lane.Actor < 0)).index;

    private static void WaitForBake(CutsceneEditorViewModel editor)
    {
        var started = DateTime.UtcNow;
        while (editor.Playback == null && DateTime.UtcNow - started < TimeSpan.FromSeconds(10))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }

        Assert.NotNull(editor.Playback);
    }

    [AvaloniaFact]
    public void KeyingALaneKeysItsChannelsInOneStep()
    {
        Data.Actors[0].X.Keys.Add(new CutsceneKey { Frame = 0, Value = 3 });
        var (document, editor) = Open();
        var position = LaneOf(editor, TimelineLaneKind.Position);
        editor.Frame = 10;

        editor.AddKey(position);

        var actor = Data.Actors[0];
        Assert.Equal(3, actor.X.Keys.Single(key => key.Frame == 10).Value);
        Assert.Single(actor.Y.Keys, key => key.Frame == 10);
        Assert.Single(actor.Z.Keys, key => key.Frame == 10);
        Assert.Contains(editor.Lanes[position].Keys, key => key.Frame == 10);
        document.History.Undo();
        Assert.DoesNotContain(actor.X.Keys, key => key.Frame == 10);
        Assert.DoesNotContain(actor.Z.Keys, key => key.Frame == 10);
        editor.Dispose();
    }

    // A drag of a key is one step: every channel's key of the frame moves along, dropped on another key it takes its place
    [AvaloniaFact]
    public void DraggingAKeyIsOneStep()
    {
        var (document, editor) = Open();
        var position = LaneOf(editor, TimelineLaneKind.Position);
        editor.AddKey(position, 20);
        editor.AddKey(position, 40);
        var actor = Data.Actors[0];

        editor.BeginDrag("Moved a key");
        editor.MoveKeys(position, 20, -1, 25);
        editor.MoveKeys(position, 25, -1, 40);
        editor.EndDrag();

        Assert.Equal([40], actor.X.Keys.Select(key => key.Frame));
        Assert.Equal([40], actor.Z.Keys.Select(key => key.Frame));
        document.History.Undo();
        Assert.Equal([20, 40], actor.X.Keys.Select(key => key.Frame).Order());
        editor.Dispose();
    }

    [AvaloniaFact]
    public void KeysGetAnInterpolationAndGo()
    {
        var (document, editor) = Open();
        var turn = LaneOf(editor, TimelineLaneKind.Turn);
        editor.AddKey(turn, 5);
        editor.Selection = new TimelineSelection(turn, 5);

        editor.SetInterpolation(CutsceneInterpolation.Constant);

        Assert.All([Data.Actors[0].TurnX, Data.Actors[0].TurnY, Data.Actors[0].TurnZ], channel => Assert.Equal(CutsceneInterpolation.Constant, channel.Keys.Single().Interpolation));
        editor.DeleteSelection();
        Assert.Empty(Data.Actors[0].TurnY.Keys);
        document.History.Undo();
        Assert.Single(Data.Actors[0].TurnY.Keys);
        editor.Dispose();
    }

    // The curve view drags a channel's key up and down, the visibility always 0 or 1
    [AvaloniaFact]
    public void TheCurveViewSetsAKeysValue()
    {
        var (_, editor) = Open();
        var position = LaneOf(editor, TimelineLaneKind.Position);
        var visible = LaneOf(editor, TimelineLaneKind.Visible);
        editor.AddKey(position, 12);
        editor.AddKey(visible, 30);

        editor.SetKeyValue(position, 1, 12, -1, 4.5f);
        editor.SetKeyValue(visible, 0, 30, -1, 0.2f);

        Assert.Equal(4.5f, Data.Actors[0].Y.Keys.Single(key => key.Frame == 12).Value);
        Assert.Equal(0, Data.Actors[0].Visible.Keys.Single(key => key.Frame == 30).Value);
        Assert.Equal(CutsceneInterpolation.Constant, Data.Actors[0].Visible.Keys.Single(key => key.Frame == 30).Interpolation);
        editor.Dispose();
    }

    // Clips move, trim their animation's start keeping their end, and loop past a cycle of it
    [AvaloniaFact]
    public void ClipsMoveTrimAndLoop()
    {
        var (document, editor) = Open();
        var clip = Data.Actors[0].Clips[0];

        editor.BeginDrag("Moved the clip");
        editor.MoveClip(0, 0, 10);
        editor.EndDrag();
        Assert.Equal(10, clip.Start);

        editor.BeginDrag("Trimmed the clip");
        editor.TrimClipStart(0, 0, 18, 10, 40, 0);
        editor.EndDrag();
        Assert.Equal((18, 32, 8), (clip.Start, clip.Length, clip.TrimStart));

        editor.SetClipLength(0, 0, 100);
        Assert.Equal(100, clip.Length);
        var lane = editor.Lanes[LaneOf(editor, TimelineLaneKind.Clips)];
        Assert.Equal(32, lane.Clips[0].Cycle);

        document.History.Undo();
        document.History.Undo();
        Assert.Equal((10, 40, 0), (clip.Start, clip.Length, clip.TrimStart));
        editor.Frame = 50;
        editor.Selection = new TimelineSelection(LaneOf(editor, TimelineLaneKind.Clips));
        editor.AddClip(0, editor.ClipChoices.Single());
        Assert.Equal(50, Data.Actors[0].Clips[1].Start);
        editor.Dispose();
    }

    // A new shot is cut to at the playhead where the camera is there, its cut moves
    [AvaloniaFact]
    public void ShotsAreCutToAtThePlayhead()
    {
        var (document, editor) = Open();
        WaitForBake(editor);
        editor.Frame = 60;

        editor.AddShot();

        var shot = Data.Camera.Shots[1];
        Assert.Equal(60, shot.Start);
        Assert.Equal(2, shot.X.ValueAt(60, 0), 3);
        Assert.Equal(45, shot.FieldOfView.ValueAt(60, 0), 3);
        editor.BeginDrag("Moved the cut");
        editor.MoveCut(1, 80);
        editor.EndDrag();
        Assert.Equal(80, shot.Start);
        var shots = editor.Lanes[LaneOf(editor, TimelineLaneKind.Shots)].Shots;
        Assert.Equal([(0, 80), (80, 200)], shots.Select(each => (each.Start, each.End)));
        document.History.Undo();
        document.History.Undo();
        Assert.Single(Data.Camera.Shots);
        editor.Dispose();
    }

    // An actor's model goes into the queuing object's model slots in the same step, a model it has already is played through its slot
    [AvaloniaFact]
    public void AnActorPutsItsModelIntoTheQueuingObjectsSlots()
    {
        var (document, editor) = Open();
        var other = AddOgi("Other");

        editor.AddActor(other.URI);
        editor.AddActor(_ogi.URI);

        var slots = ((IAsset)_queuing).GetData<GameObjectData>().ModelSlots;
        Assert.Equal([LabURI.Empty, _ogi.URI, other.URI], slots.Select(slot => slot.Ogi));
        Assert.Equal([1, 2, 1], Data.Actors.Select(actor => actor.ModelSlot));
        Assert.Equal(WalkId, Data.Actors[1].Clips.Single().Animation);
        document.History.Undo();
        document.History.Undo();
        Assert.Single(Data.Actors);
        Assert.Equal(2, slots.Count);
        editor.Dispose();
    }

    // A gizmo drag of an actor keys its place at the playhead in the queuing instance's space; given up on, the keys it put in go
    [AvaloniaFact]
    public void DraggingAnActorKeysItAtThePlayhead()
    {
        var viewport = new ViewportViewModel();
        var (document, editor) = Open(viewport);
        WaitForBake(editor);
        editor.Frame = 30;
        var target = new CutscenePreview.KeyTarget(editor, editor.Preview!, 0);

        using (document.History.BeginGroup("Moved Crash"))
        {
            target.Preview(mat4.Translate(1, 0, 2));
            target.Preview(mat4.Translate(2, 0, 3));
            target.Commit();
        }

        var actor = Data.Actors[0];
        Assert.Equal(2, actor.X.Keys.Single(key => key.Frame == 30).Value, 4);
        Assert.Equal(3, actor.Z.Keys.Single(key => key.Frame == 30).Value, 4);
        Assert.Empty(actor.TurnY.Keys);
        document.History.Undo();
        Assert.Empty(actor.X.Keys);

        editor.Frame = 60;
        target.Preview(mat4.Translate(0, 5, 0));
        target.Cancel();
        Assert.Empty(actor.Y.Keys);

        var turn = new CutscenePreview.KeyTarget(editor, editor.Preview!, 0);
        turn.Preview(quat.FromAxisAngle(glm.Radians(30.0f), vec3.UnitY).ToMat4);
        turn.Commit();
        Assert.Equal(30, actor.TurnY.Keys.Single(key => key.Frame == 60).Value, 2);
        editor.Dispose();
        viewport.Close();
    }

    private LevelChunk CreateChunk(string name)
    {
        var folder = _project.GetFolder(_package, "levels");
        return (LevelChunk)AssetFactory.CreateAsset(typeof(LevelChunk), folder, name, string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator<LevelChunk>(), asset => AssetDataFactory.CreateChunkData(folder, asset))!;
    }

    // The queuing instance and its trigger go into the preview chunk as one step of its document, saved; the object's trigger message runs
    // the template, the cutscene plays at the instance, and with Plays once the instance has a persistent flag
    [AvaloniaFact]
    public async Task TheQueuingInstanceIsPlacedWithATriggerStartingIt()
    {
        var chunk = CreateChunk("beach");
        Data.PreviewChunk = chunk.URI;
        Data.PlaysOnce = true;
        var (document, editor) = Open();
        var answers = new Queue<int?>([0]);
        CutsceneDialogues.Ask = (_, _, _) => Task.FromResult(answers.Dequeue());

        await CutsceneQueuing.PlaceInstanceAsync(editor);

        var instance = AssetManager.Get().GetAsset<ObjectInstance>(Data.PreviewInstance);
        var instanceData = ((IAsset)instance).GetData<ObjectInstanceData>();
        Assert.Equal(_queuing.URI, instanceData.ObjectId);
        Assert.True(instanceData.StateFlags.HasFlag(Enums.InstanceState.PersistentFlag));
        var trigger = chunk.ChunkResources.Select(uri => AssetManager.Get().GetAsset(uri)).OfType<Trigger>().Single();
        var triggerData = ((IAsset)trigger).GetData<TriggerData>();
        Assert.Equal([instance.URI], triggerData.Instances);
        Assert.True(triggerData.OnEnterOnceEnabled);
        var message = ((IAsset)_queuing).GetData<GameObjectData>().TriggerBehaviours.Single();
        Assert.Equal(triggerData.OnEnterOnce, message.MessageID);
        var graph = AssetManager.Get().GetAsset(message.TriggerBehaviour);
        Assert.Equal("COM_CTS_CUT", graph.Name);
        var script = graph.GetData<BehaviourGraphData>().Graph;
        Assert.Contains("QueueObjectVideo(CUT);", script);
        Assert.False(AgentLabCompiler.Check(script, "ActionDefinitionsPs2.lab", new TT_Lab.Assets.Code.Resolvers.LabReferenceResolver(graph)).IsError);
        // Saved with the chunk, a step of the cutscene's document for the rest
        Assert.Contains(instance.URI, chunk.ChunkResources);
        Assert.False(((SerializableAsset)instance).IsUnsaved);
        Assert.True(document.IsDirty);

        // Again, the template made before is the one run, the level's start runs it as the instance's spawn behaviour
        answers = new Queue<int?>([1]);
        await CutsceneQueuing.PlaceInstanceAsync(editor);
        Assert.NotEqual(instance.URI, Data.PreviewInstance);
        var second = ((IAsset)AssetManager.Get().GetAsset(Data.PreviewInstance)).GetData<ObjectInstanceData>();
        Assert.Equal(graph.URI, second.SpawnScript);
        Assert.Single(chunk.ChunkResources.Select(uri => AssetManager.Get().GetAsset(uri)).OfType<Trigger>());
        editor.Dispose();
    }

    // Plays once follows onto the queuing instance: its persistent flag the template tests
    [AvaloniaFact]
    public void PlaysOnceGivesTheQueuingInstanceItsFlag()
    {
        var chunk = CreateChunk("beach");
        var instance = (ObjectInstance)AssetFactory.CreateAsset(typeof(ObjectInstance), chunk.GetChunkFolder(), "Queued", string.Empty,
            TwinIdGeneratorServiceProvider.GetGeneratorForChunk(typeof(ObjectInstance), chunk.AdditionalPath!, chunk.Package, Enums.Layouts.LAYER_1), asset =>
            {
                ((SerializableInstance)asset).Chunk = chunk.AdditionalPath!;
                asset.AdditionalPath = chunk.AdditionalPath;
                ((SerializableInstance)asset).RegenerateLinks();
                asset.SetData(new ObjectInstanceData(asset) { ObjectId = _queuing.URI });
                return AssetCreationStatus.Success;
            }, Enums.Layouts.LAYER_1)!;
        Data.PreviewInstance = instance.URI;
        var (document, editor) = Open();

        document.PropertyGraph.Find("Root.AssetData.PlaysOnce")!.SetValue(true);
        Dispatcher.UIThread.RunJobs();

        Assert.True(((IAsset)instance).GetData<ObjectInstanceData>().StateFlags.HasFlag(Enums.InstanceState.PersistentFlag));
        editor.Dispose();
    }

    private static void Render()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    // The timeline driven with the mouse: a key dragged along its lane is one step, the ruler moves the playhead, Ctrl and the wheel zooms
    [AvaloniaFact]
    public void TheTimelineDragsKeysAndScrubs()
    {
        var (document, editor) = Open();
        var position = LaneOf(editor, TimelineLaneKind.Position);
        editor.AddKey(position, 20);
        var timeline = new CutsceneTimeline
        {
            Editor = editor, [!CutsceneTimeline.LanesProperty] = new Avalonia.Data.Binding(nameof(editor.Lanes)) { Source = editor },
            [!CutsceneTimeline.SelectionProperty] = new Avalonia.Data.Binding(nameof(editor.Selection)) { Source = editor },
            [!CutsceneTimeline.FrameProperty] = new Avalonia.Data.Binding(nameof(editor.Frame)) { Source = editor },
            [!CutsceneTimeline.PixelsPerFrameProperty] = new Avalonia.Data.Binding(nameof(editor.PixelsPerFrame)) { Source = editor },
            [!CutsceneTimeline.FirstFrameProperty] = new Avalonia.Data.Binding(nameof(editor.FirstFrame)) { Source = editor },
        };
        var window = new Window { Content = timeline, Width = 1000, Height = 500 };
        window.Show();
        Render();
        var lane = 26 + position * 22 + 11;

        window.MouseMove(new Point(timeline.FrameX(20), lane));
        window.MouseDown(new Point(timeline.FrameX(20), lane), MouseButton.Left);
        window.MouseMove(new Point(timeline.FrameX(25), lane));
        window.MouseMove(new Point(timeline.FrameX(32), lane));
        window.MouseUp(new Point(timeline.FrameX(32), lane), MouseButton.Left);

        Assert.Equal([32], Data.Actors[0].X.Keys.Select(key => key.Frame));
        Assert.Equal(new TimelineSelection(position, 32), editor.Selection);
        document.History.Undo();
        Assert.Equal([20], Data.Actors[0].X.Keys.Select(key => key.Frame));

        window.MouseDown(new Point(timeline.FrameX(50), 10), MouseButton.Left);
        window.MouseUp(new Point(timeline.FrameX(50), 10), MouseButton.Left);
        Assert.Equal(50, editor.Frame);
        var pixels = editor.PixelsPerFrame;
        window.MouseWheel(new Point(timeline.FrameX(50), lane), new Vector(0, 1), RawInputModifiers.Control);
        Assert.True(editor.PixelsPerFrame > pixels);
        window.Close();
        editor.Dispose();
    }
}
