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
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.Tools.Blender;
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

    // Shown once its project closed too, it looked for the project's assets and threw
    [AvaloniaFact]
    public void ABakeDoneAfterItsEditorClosedIsntShown()
    {
        var (_, closed) = Open();
        closed.Dispose();
        var (_, open) = Open();
        WaitForBake(open);

        Assert.Null(closed.Playback);
        open.Dispose();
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

    // The queuing instance and its trigger go into the preview chunk as one step of its scene, which the user saves: the chunk's tab opened
    // when it has none. The object's trigger message runs the template, the cutscene plays at the instance, and with Plays once the instance
    // keeps a persistent flag in the chunk's saved store
    [AvaloniaFact]
    public async Task TheQueuingInstanceIsPlacedWithATriggerStartingIt()
    {
        var chunk = CreateChunk("beach");
        Data.PreviewChunk = chunk.URI;
        Data.PlaysOnce = true;
        var (document, editor) = Open();
        var answers = new Queue<int?>([0]);
        CutsceneDialogues.Ask = (_, _, _) => Task.FromResult(answers.Dequeue());
        var opened = new List<LevelChunk>();
        CutsceneDialogues.OpenChunk = opening =>
        {
            opened.Add(opening);
            return Task.CompletedTask;
        };

        await CutsceneQueuing.PlaceInstanceAsync(editor);

        var instance = AssetManager.Get().GetAsset<ObjectInstance>(Data.PreviewInstance);
        var instanceData = ((IAsset)instance).GetData<ObjectInstanceData>();
        Assert.Equal(_queuing.URI, instanceData.ObjectId);
        Assert.Equal(CutsceneFiles.PlaysOnceFlags, instanceData.StateFlags & CutsceneFiles.PlaysOnceFlags);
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
        // A step of the chunk's scene, not saved, a step of the cutscene's document for the rest
        Assert.Equal([chunk], opened);
        Assert.Contains(instance.URI, chunk.ChunkResources);
        Assert.True(((SerializableAsset)instance).IsUnsaved);
        var scene = LinkedDocuments.Find(chunk)!.Document;
        Assert.True(scene.IsDirty);
        Assert.True(document.IsDirty);
        scene.History.Undo();
        Assert.DoesNotContain(instance.URI, chunk.ChunkResources);
        Assert.DoesNotContain(trigger.URI, chunk.ChunkResources);
        scene.History.Redo();
        Assert.Contains(trigger.URI, chunk.ChunkResources);

        // Again, the template made before is the one run, the level's start runs it as the instance's spawn behaviour
        answers = new Queue<int?>([1]);
        await CutsceneQueuing.PlaceInstanceAsync(editor);
        Assert.NotEqual(instance.URI, Data.PreviewInstance);
        var second = ((IAsset)AssetManager.Get().GetAsset(Data.PreviewInstance)).GetData<ObjectInstanceData>();
        Assert.Equal(graph.URI, second.SpawnScript);
        Assert.Single(chunk.ChunkResources.Select(uri => AssetManager.Get().GetAsset(uri)).OfType<Trigger>());
        editor.Dispose();
        LinkedDocuments.Forget(chunk.URI);
    }

    private IAsset MakeLayoutInstance(LevelChunk chunk, Type type, string name, Enums.Layouts layout, bool listed = true)
    {
        var asset = AssetFactory.CreateAsset(type, chunk.GetChunkFolder(), name, string.Empty,
            TwinIdGeneratorServiceProvider.GetGeneratorForChunk(type, chunk.AdditionalPath!, chunk.Package, layout), made =>
            {
                ((SerializableInstance)made).Chunk = chunk.AdditionalPath!;
                made.AdditionalPath = chunk.AdditionalPath;
                ((SerializableInstance)made).RegenerateLinks();
                if (type == typeof(ObjectInstance))
                {
                    made.SetData(new ObjectInstanceData(made) { ObjectId = _queuing.URI });
                    return AssetCreationStatus.Success;
                }

                return AssetDataFactory.CreateTriggerData(made);
            }, layout)!;
        if (listed)
        {
            chunk.ChunkResources.Add(asset.URI);
        }

        return asset;
    }

    // The trigger finds the instance among its own layout's instances: both go into the trigger's layout, wherever the chunk keeps most of its
    // object instances (the beach's crates)
    [AvaloniaFact]
    public async Task TheInstanceGoesIntoItsTriggersLayout()
    {
        var chunk = CreateChunk("beach");
        MakeLayoutInstance(chunk, typeof(ObjectInstance), "CrateA", Enums.Layouts.LAYER_6);
        MakeLayoutInstance(chunk, typeof(ObjectInstance), "CrateB", Enums.Layouts.LAYER_6);
        MakeLayoutInstance(chunk, typeof(Trigger), "Trig", Enums.Layouts.LAYER_2);
        Data.PreviewChunk = chunk.URI;
        var (_, editor) = Open();
        CutsceneDialogues.Ask = (_, _, _) => Task.FromResult<int?>(0);
        CutsceneDialogues.OpenChunk = _ => Task.CompletedTask;

        await CutsceneQueuing.PlaceInstanceAsync(editor);

        var instance = AssetManager.Get().GetAsset(Data.PreviewInstance);
        var trigger = chunk.ChunkResources.Select(uri => AssetManager.Get().GetAsset(uri)).OfType<Trigger>().Single(each => each.Name != "Trig");
        Assert.Equal((int)Enums.Layouts.LAYER_2, trigger.LayoutID);
        Assert.Equal(trigger.LayoutID, instance.LayoutID);
        var indexes = new LayoutIndexes(chunk.AdditionalPath!, chunk.ChunkResources.Select(uri => AssetManager.Get().GetAsset(uri)));
        Assert.Null(Xunit.Record.Exception(() => indexes.InstanceReference(trigger.LayoutID ?? 0, instance)));
        editor.Dispose();
        LinkedDocuments.Forget(chunk.URI);
    }

    // Started by the level's start, the queuing instance goes where the chunk keeps its object instances, but not into the crates' layout
    // (the beach's most): the build brings neither the object nor the spawn script of an instance there into the chunk, the queuing object
    // and the template weren't built and the cutscene never played. The game's global objects still go there
    [AvaloniaFact]
    public async Task TheQueuingInstanceStaysOutOfTheCratesLayout()
    {
        var chunk = CreateChunk("beach");
        MakeLayoutInstance(chunk, typeof(ObjectInstance), "CrateA", Enums.Layouts.LAYER_6);
        MakeLayoutInstance(chunk, typeof(ObjectInstance), "CrateB", Enums.Layouts.LAYER_6);
        var levelObject = _project.Add(new GameObject(), "LEVEL_QUEUER", 0x31, _project.Project.Ps2Package);
        levelObject.SetData(new GameObjectData(levelObject) { ModelSlots = [new ModelSlot()] });
        Data.QueuingObject = levelObject.URI;
        Data.PreviewChunk = chunk.URI;
        Assert.Equal((int)Enums.Layouts.LAYER_1, ViewportViewModel.ObjectInstanceLayoutFor(levelObject, chunk));
        Assert.Equal((int)Enums.Layouts.LAYER_6, ViewportViewModel.ObjectInstanceLayoutFor(_queuing, chunk));
        var (_, editor) = Open();
        CutsceneDialogues.Ask = (_, _, _) => Task.FromResult<int?>(1);
        CutsceneDialogues.OpenChunk = _ => Task.CompletedTask;

        await CutsceneQueuing.PlaceInstanceAsync(editor);

        Assert.Equal((int)Enums.Layouts.LAYER_1, AssetManager.Get().GetAsset(Data.PreviewInstance).LayoutID);
        editor.Dispose();
        LinkedDocuments.Forget(chunk.URI);
    }

    // Plays once follows onto the queuing instance in its own step: a persistent flag the template tests, kept in the chunk's saved store the
    // cutscene's end writes it into
    [AvaloniaFact]
    public void PlaysOnceGivesTheQueuingInstanceItsFlagsInTheSameStep()
    {
        var chunk = CreateChunk("beach");
        var instance = MakeLayoutInstance(chunk, typeof(ObjectInstance), "Queued", Enums.Layouts.LAYER_1, listed: false);
        Data.PreviewInstance = instance.URI;
        var (document, editor) = Open();
        var before = document.History.Current;
        var flags = () => instance.GetData<ObjectInstanceData>().StateFlags & CutsceneFiles.PlaysOnceFlags;
        Assert.Equal((Enums.InstanceState)0, flags());

        document.PropertyGraph.Find("Root.AssetData.PlaysOnce")!.SetValue(true);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(CutsceneFiles.PlaysOnceFlags, flags());
        Assert.Same(before, document.History.Current.Parent);
        document.History.Undo();
        Assert.False(Data.PlaysOnce);
        Assert.Equal((Enums.InstanceState)0, flags());
        document.History.Redo();
        Assert.Equal(CutsceneFiles.PlaysOnceFlags, flags());
        editor.Dispose();
    }

    // Plays once ticked after the queuing instance was placed gives it its flags in the cutscene's step, which the chunk's scene shows (its
    // inspector kept showing the flags it had), and saving the cutscene leaves the instance to the scene, whose placement isn't saved yet:
    // it wrote the instance into the chunk's file
    [AvaloniaFact]
    public async Task SavingTheCutsceneLeavesItsUnsavedQueuingInstanceToTheChunk()
    {
        var chunk = CreateChunk("beach");
        Data.PreviewChunk = chunk.URI;
        var (document, editor) = Open();
        CutsceneDialogues.Ask = (_, _, _) => Task.FromResult<int?>(1);
        CutsceneDialogues.OpenChunk = _ => Task.CompletedTask;
        await CutsceneQueuing.PlaceInstanceAsync(editor);
        var instance = (SerializableAsset)AssetManager.Get().GetAsset(Data.PreviewInstance);
        var scene = LinkedDocuments.Find(chunk)!.Document;
        var sceneFlags = scene.FindChunkResource(instance.URI)!.FindChild($".{nameof(SerializableAsset.AssetData)}")!.FindChild($".{nameof(ObjectInstanceData.StateFlags)}")!;
        var shown = 0;
        sceneFlags.Changed += () => shown++;

        document.PropertyGraph.Find("Root.AssetData.PlaysOnce")!.SetValue(true);
        Dispatcher.UIThread.RunJobs();
        Assert.True(shown > 0);
        shown = 0;
        document.History.Undo();
        Assert.True(shown > 0);
        document.History.Redo();
        document.Save();

        Assert.Equal(CutsceneFiles.PlaysOnceFlags, ((IAsset)instance).GetData<ObjectInstanceData>().StateFlags & CutsceneFiles.PlaysOnceFlags);
        Assert.True(instance.IsUnsaved);
        Assert.False(AssetFiles.HasMetadata(instance));
        Assert.True(scene.IsDirty);
        scene.Save();
        Assert.False(instance.IsUnsaved);
        Assert.True(AssetFiles.HasMetadata(instance));
        editor.Dispose();
        LinkedDocuments.Forget(chunk.URI);
    }

    // Actors added before the cutscene has a queuing object have no slot; given one, it gets their models in its slots and they their slots,
    // in the step giving it
    [AvaloniaFact]
    public void AQueuingObjectGivenLaterGetsTheActorsModels()
    {
        Data.QueuingObject = LabURI.Empty;
        Data.Actors.Clear();
        var fresh = _project.Add(new GameObject(), "LATER", 0x31);
        fresh.SetData(new GameObjectData(fresh));
        var other = AddOgi("Other");
        var (document, editor) = Open();
        editor.AddActor(_ogi.URI);
        editor.AddActor(other.URI);
        Assert.Equal([CutsceneEdits.NoSlot, CutsceneEdits.NoSlot], Data.Actors.Select(actor => actor.ModelSlot));

        document.History.CloseStep();
        using (document.History.BeginGroup("Picked the queuing object"))
        {
            document.PropertyGraph.Find("Root.AssetData.QueuingObject")!.SetValue(fresh.URI);
        }

        document.History.CloseStep();
        var slots = ((IAsset)fresh).GetData<GameObjectData>().ModelSlots;
        Assert.Equal([LabURI.Empty, _ogi.URI, other.URI], slots.Select(slot => slot.Ogi));
        Assert.Equal([1, 2], Data.Actors.Select(actor => actor.ModelSlot));
        Assert.Null(CutsceneBaker.WhyRefused(Data));
        document.History.Undo();
        Assert.Equal([CutsceneEdits.NoSlot, CutsceneEdits.NoSlot], Data.Actors.Select(actor => actor.ModelSlot));
        Assert.Empty(slots);
        editor.Dispose();
    }

    private sealed class CountingAudio : TT_Lab.Services.IAudioService
    {
        public int Made { get; private set; }

        public SoundFlow.Components.SoundPlayer CreateSoundPlayer(MemoryStream audio)
        {
            Made++;
            return null!;
        }
    }

    // A track still being read when the editor closes (or a hot reload makes it again) plays nothing: it played on with nothing to stop it
    [AvaloniaFact]
    public void MusicReadAfterTheEditorClosedDoesntPlay()
    {
        var disc = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
        TestMusicBanks.Write(Path.Combine(disc, "CRASH6"), "MUSIC", TestMusicBanks.Mono("BEACH", TestMusicBanks.Samples(2800)));
        _project.Project.DiscContentPathPS2 = disc;
        Data.Music.HasTrack = true;
        Data.Music.Track = 0;
        var audio = new CountingAudio();
        Splat.Locator.CurrentMutable.Register(() => audio, typeof(TT_Lab.Services.IAudioService));
        try
        {
            var (_, closed) = Open();
            closed.Play();
            closed.Dispose();
            var (_, open) = Open();
            open.Play();

            var started = DateTime.UtcNow;
            while (audio.Made == 0 && DateTime.UtcNow - started < TimeSpan.FromSeconds(10))
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }

            for (var wait = 0; wait < 30; wait++)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }

            Assert.Equal(1, audio.Made);
            Assert.False(closed.IsPlaying);
            open.Dispose();
        }
        finally
        {
            Splat.Locator.CurrentMutable.UnregisterCurrent(typeof(TT_Lab.Services.IAudioService));
            Directory.Delete(disc, true);
        }
    }

    // A gizmo's drag keys the playhead's whole frame from what its keys are there, the pose shown between two frames left out; given up on,
    // the keys there keep their values and no step is left
    [AvaloniaFact]
    public void AGizmoDragKeysTheWholeFrameAndEscapeLeavesNoStep()
    {
        var actor = Data.Actors[0];
        actor.X.Keys.Add(new CutsceneKey { Frame = 0, Value = 0, Interpolation = CutsceneInterpolation.Linear });
        actor.X.Keys.Add(new CutsceneKey { Frame = 100, Value = 10, Interpolation = CutsceneInterpolation.Linear });
        actor.Y.Keys.Add(new CutsceneKey { Frame = 60, Value = 5 });
        var viewport = new ViewportViewModel();
        var (document, editor) = Open(viewport);
        // Where a pause mid-playback left the playhead before pausing stopped on whole frames
        editor.Frame = 30.4;

        var target = new CutscenePreview.KeyTarget(editor, editor.Preview!, 0);
        using (document.History.BeginGroup("Moved Crash"))
        {
            target.Preview(mat4.Translate(1, 0, 0));
            target.Commit();
        }

        Assert.Equal(4, actor.X.Keys.Single(key => key.Frame == 30).Value, 4);
        Assert.Equal(5, actor.Y.Keys.Single(key => key.Frame == 30).Value, 4);
        editor.Frame = 60;
        var keyed = document.History.Current;
        using (document.History.BeginGroup("Moved Crash"))
        {
            target.Preview(mat4.Translate(0, 2, 3));
            target.Cancel();
        }

        Assert.Same(keyed, document.History.Current);
        Assert.Equal(5, actor.Y.Keys.Single(key => key.Frame == 60).Value);
        Assert.DoesNotContain(actor.Z.Keys, key => key.Frame == 60);

        editor.Frame = 41.6;
        editor.Pause();
        Assert.Equal(42, editor.Frame);
        editor.Dispose();
        viewport.Close();
    }

    // A new shot goes at the frame nearest the playhead the build takes a cut at, the reason given when there's none
    [AvaloniaFact]
    public void AddedShotsCutWhereTheBuildTakesThem()
    {
        var (_, editor) = Open();
        editor.Frame = 0;
        Assert.Null(editor.AddShot());
        editor.Frame = 2;
        Assert.Null(editor.AddShot());
        editor.Frame = 120;
        Assert.Null(editor.AddShot());

        Assert.Equal([0, 1, 4, 120], Data.Camera.Shots.Select(shot => shot.Start));
        Assert.Equal(120, editor.Frame);
        Assert.DoesNotContain("frame", CutsceneBaker.WhyRefused(Data) ?? string.Empty);
        editor.Dispose();

        Data.Frames = 3;
        Data.Camera.Shots.RemoveRange(1, 3);
        var (_, brief) = Open();
        brief.Frame = 2;
        Assert.Null(brief.AddShot());
        Assert.NotNull(brief.AddShot());
        Assert.Equal(2, Data.Camera.Shots.Count);
        brief.Dispose();
    }

    // The chunk's instances the cutscene takes over stay hidden whatever objects the viewport made of them since (made again when Blender
    // wrote their model), and show once they aren't taken over
    [AvaloniaFact]
    public void TakenOverInstancesStayHiddenThroughRebuilds()
    {
        var chunk = CreateChunk("beach");
        var instance = MakeLayoutInstance(chunk, typeof(ObjectInstance), "Taken", Enums.Layouts.LAYER_1);
        ((IAsset)chunk).GetData<TT_Lab.AssetData.AbstractAssetData>();
        var graph = TT_Lab.ViewModels.Editors.PropertyGraph.PropertyGraphBuilder.Build(chunk);
        var link = graph.Root.FindChild($".{nameof(LevelChunk.ChunkResources)}")!.Children.Single(node => node.GetValue() is LabURI uri && uri == instance.URI);
        var viewport = new ViewportViewModel();
        var (_, editor) = Open(viewport);
        var built = new ViewportObject(new TT_Lab.Rendering.Objects.EditableObject(null!, null, "built"), "built", link);
        var again = new ViewportObject(new TT_Lab.Rendering.Objects.EditableObject(null!, null, "again"), "again", link);

        editor.Preview!.HideTakenOver([instance.URI], [built]);
        Assert.False(built.Render.IsVisible);
        editor.Preview.HideTakenOver([instance.URI], [again]);
        Assert.False(again.Render.IsVisible);
        editor.Preview.HideTakenOver([], [again]);
        Assert.True(again.Render.IsVisible);
        editor.Dispose();
        viewport.Close();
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
