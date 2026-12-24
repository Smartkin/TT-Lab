using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Threading;
using GlmSharp;
using Newtonsoft.Json;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Rendering.Providers;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.ViewModels.Editors.Cutscenes;

/// <summary>
/// A cutscene's editor: its settings next to its viewport in its tab, the timeline in the Cutscene Timeline panel (what's selected on it
/// inspected in the Inspector panel), the playhead and its playback at 25 frames a second, and what the viewport shows
/// of the frame there, which is what the build writes (the cutscene baked again in the background whenever it changes, played the way the
/// game plays it). Every edit goes through the document's nodes, a drag being one step of its history
/// </summary>
internal sealed partial class CutsceneEditorViewModel : ReactiveObject, IDisposable
{
    // The frames shown before the cutscene's are zoomed to fit
    private const double MinPixelsPerFrame = 0.05;
    private const double MaxPixelsPerFrame = 40;
    private static readonly Color[] AxisColors = [Color.FromRgb(0xE0, 0x5A, 0x5A), Color.FromRgb(0x5A, 0xC0, 0x5A), Color.FromRgb(0x5A, 0x8A, 0xE8)];
    private static readonly Color SingleColor = Color.FromRgb(0xE0, 0xC0, 0x50);

    private readonly CompositeDisposable _disposables = new();
    private readonly Stopwatch _clock = new();
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _bakeTimer;
    private readonly CutsceneJointCache _jointCache = new();
    private int _bakeVersion;
    private bool _showOnceBaked;
    private IDisposable? _drag;
    private readonly List<PropertyNode> _draggedKeys = [];
    private IReadOnlyDictionary<LabURI, LabURI> _takenOver = new Dictionary<LabURI, LabURI>();

    [Reactive] private double _frame;
    [Reactive] private bool _isPlaying;
    [Reactive] private bool _loops = true;
    [Reactive] private double _pixelsPerFrame = 4;
    [Reactive] private double _firstFrame;
    [Reactive(SetModifier = AccessModifier.Private)] private IReadOnlyList<TimelineLane> _lanes = [];
    [Reactive] private TimelineSelection? _selection;
    [Reactive(SetModifier = AccessModifier.Private)] private string? _refusal;
    [Reactive(SetModifier = AccessModifier.Private)] private IReadOnlyList<string> _refusals = [];
    [Reactive(SetModifier = AccessModifier.Private)] private string? _warning;
    [Reactive] private bool _looksThroughCamera;
    [Reactive(SetModifier = AccessModifier.Private)] private int _length;

    public CutsceneEditorViewModel(DocumentViewModel document, ViewportViewModel? viewport)
    {
        Document = document;
        Viewport = viewport;
        Cutscene = (Cutscene)document.DocumentModel;
        DataNode = document.PropertyGraph.Root.FindChild($".{nameof(SerializableAsset.AssetData)}")!;
        Music = new CutsceneMusicViewModel(this);
        // Made stopped: the constructor taking a handler starts the timer, which played the cutscene as soon as its editor opened
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromSeconds(1.0 / 60) };
        _timer.Tick += (_, _) => Advance();
        _bakeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
        _bakeTimer.Tick += (_, _) =>
        {
            _bakeTimer.Stop();
            Bake();
        };
        if (viewport != null)
        {
            Preview = new CutscenePreview(this, viewport);
            viewport.SceneReady += OnSceneReady;
            Disposable.Create(() => viewport.SceneReady -= OnSceneReady).DisposeWith(_disposables);
            // A chunk's objects made again (Blender writing a model, an object's model changing) hide again what the cutscene takes over
            viewport.ObjectsRebuilt += OnObjectsRebuilt;
            Disposable.Create(() => viewport.ObjectsRebuilt -= OnObjectsRebuilt).DisposeWith(_disposables);
            viewport.WhenAnyValue(x => x.SelectedObject).Subscribe(OnViewportSelection).DisposeWith(_disposables);
            if (viewport.IsSceneReady)
            {
                OnSceneReady();
            }
        }

        document.PropertyGraph.Changed += OnGraphChanged;
        Disposable.Create(() => document.PropertyGraph.Changed -= OnGraphChanged).DisposeWith(_disposables);
        DocumentViewModel.AssetChanged += OnAssetChanged;
        Disposable.Create(() => DocumentViewModel.AssetChanged -= OnAssetChanged).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.Frame).Skip(1).Subscribe(_ =>
        {
            this.RaisePropertyChanged(nameof(FrameText));
            ShowFrame();
            Music.Follow();
        }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.LooksThroughCamera).Skip(1).Subscribe(looking =>
        {
            if (!looking)
            {
                Viewport?.StopLookingThrough();
            }

            ShowFrame();
        }).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.Selection).Skip(1).Subscribe(selection =>
        {
            InspectSelection(selection);
            this.RaisePropertyChanged(nameof(ClipChoices));
        }).DisposeWith(_disposables);
        PlayCommand = ReactiveCommand.Create(TogglePlay);
        StopCommand = ReactiveCommand.Create(Stop);
        AddActorCommand = ReactiveCommand.CreateFromTask(PickActorAsync);
        AddClipCommand = ReactiveCommand.Create(() =>
        {
            if (SelectedActor is { } actor && ClipAnimation is { } animation)
            {
                AddClip(actor, animation);
            }
        });
        AddShotCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (AddShot() is { } why)
            {
                await CutsceneDialogues.Ask("Add shot", why, []);
            }
        });
        AddKeyCommand = ReactiveCommand.Create(() => AddKey());
        ConstantCommand = ReactiveCommand.Create(() => SetInterpolation(CutsceneInterpolation.Constant));
        LinearCommand = ReactiveCommand.Create(() => SetInterpolation(CutsceneInterpolation.Linear));
        SmoothCommand = ReactiveCommand.Create(() => SetInterpolation(CutsceneInterpolation.Smooth));
        DeleteCommand = ReactiveCommand.Create(DeleteSelection);
        KeyFromViewCommand = ReactiveCommand.Create(KeyFromView);
        PlaceQueuingInstanceCommand = ReactiveCommand.CreateFromTask(() => CutsceneQueuing.PlaceInstanceAsync(this));
        RebuildLanes();
        Music.Refresh();
        Bake();
    }

    public DocumentViewModel Document { get; }

    public ReactiveCommand<Unit, Unit> PlayCommand { get; }
    public ReactiveCommand<Unit, Unit> StopCommand { get; }
    public ReactiveCommand<Unit, Unit> AddActorCommand { get; }
    public ReactiveCommand<Unit, Unit> AddClipCommand { get; }
    public ReactiveCommand<Unit, Unit> AddShotCommand { get; }
    public ReactiveCommand<Unit, Unit> AddKeyCommand { get; }
    public ReactiveCommand<Unit, Unit> ConstantCommand { get; }
    public ReactiveCommand<Unit, Unit> LinearCommand { get; }
    public ReactiveCommand<Unit, Unit> SmoothCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }
    public ReactiveCommand<Unit, Unit> KeyFromViewCommand { get; }
    public ReactiveCommand<Unit, Unit> PlaceQueuingInstanceCommand { get; }

    /// <summary>
    /// The actor of the selected lane
    /// </summary>
    internal int? SelectedActor => Selection is { } selection && selection.Lane >= 0 && selection.Lane < Lanes.Count && Lanes[selection.Lane].Actor >= 0 ? Lanes[selection.Lane].Actor : null;

    /// <summary>
    /// The animations of the selected actor's model a new clip can play
    /// </summary>
    public IReadOnlyList<AnimationData> ClipChoices => SelectedActor is { } actor ? AnimationsOf(actor) : [];

    [Reactive] private AnimationData? _clipAnimation;

    public ViewportViewModel? Viewport { get; }

    public Cutscene Cutscene { get; }

    public CutsceneMusicViewModel Music { get; }

    internal CutscenePreview? Preview { get; }

    internal PropertyNode DataNode { get; }

    internal CutsceneData Data => (CutsceneData)DataNode.GetValue()!;

    internal PropertyNode ActorsNode => DataNode.FindChild($".{nameof(CutsceneData.Actors)}")!;

    internal PropertyNode ShotsNode => DataNode.FindChild($".{nameof(CutsceneData.Camera)}")!.FindChild($".{nameof(CutsceneCamera.Shots)}")!;

    // The queuing object's data under the link, edited with the cutscene in its steps
    internal PropertyNode? QueuingDataNode => DataNode.FindChild($".{nameof(CutsceneData.QueuingObject)}")?.FindChild("[data]")?.FindChild($".{nameof(SerializableAsset.AssetData)}");

    internal CutscenePlayback? Playback { get; private set; }

    /// <summary>
    /// The frame keys are put at: the playhead's, within the cutscene
    /// </summary>
    internal int KeyFrame => Math.Clamp((int)Math.Round(Frame), 0, Math.Max(Data.Frames - 1, 0));

    public string FrameText => $"{KeyFrame} / {Data.Frames}  ({(Frame / CutsceneData.FramesPerSecond).ToString("0.00", CultureInfo.CurrentCulture)} s)";

    public string LookThroughHint => "Look through the cutscene's camera with the game's lens (the shot's field of view on the game's 4:3 frame)";

    /// <summary>
    /// The queuing instance's matrix in the preview chunk, everything of the cutscene is in its space; the world's origin without one
    /// </summary>
    internal mat4 Origin
    {
        get
        {
            var instance = Data.PreviewInstance;
            if (instance == LabURI.Empty || !AssetManager.Get().DoesAssetExist(instance) || AssetManager.Get().GetAsset(instance) is not Assets.Instance.ObjectInstance)
            {
                return mat4.Identity;
            }

            var data = AssetManager.Get().GetAssetData<ObjectInstanceData>(instance);
            return CutsceneView.OriginOf(data.Position, data.Rotation);
        }
    }

    // ---- The bake and what the viewport shows ----

    private void OnGraphChanged(PropertyChange change)
    {
        RebuildLanes();
        if (IsWithin(change.Node, DataNode.FindChild($".{nameof(CutsceneData.Music)}")))
        {
            Music.Refresh();
        }

        ShowInTheChunksScene(change.Node);
        _bakeTimer.Stop();
        _bakeTimer.Start();
        if (change.Node == DataNode.FindChild($".{nameof(CutsceneData.PreviewChunk)}") && Viewport != null)
        {
            Viewport.RebuildScene(OnSceneReady);
            return;
        }

        if (Preview != null && !Preview.IsOf(Data))
        {
            Preview.MakeObjects();
        }
    }

    // The queuing instance is its chunk's, which the chunk's scene shows: what the cutscene changes of it (Plays once's flags, their undo and
    // redo) the scene's nodes show again, its inspector kept showing the flags it had
    private void ShowInTheChunksScene(PropertyNode changed)
    {
        if (DataNode.FindChild($".{nameof(CutsceneData.PreviewInstance)}")?.FindChild("[data]") is not { Target: IAsset instance } instanceData ||
            changed == instanceData || !IsWithin(changed, instanceData) || LevelChunk.Owning(instance) is not { } chunk ||
            Tools.Blender.LinkedDocuments.Find(chunk)?.Document is not { } scene || scene == Document)
        {
            return;
        }

        scene.PropertyGraph.Follow(instance, [changed.Path[instanceData.Path.Length..]]);
    }

    /// <summary>
    /// The scene made again (the queuing instance placed in it): what it shows of the cutscene is made again too
    /// </summary>
    internal void SceneRebuilt() => OnSceneReady();

    // The chunk's own scene moved one of its instances (the queuing instance among them): the preview follows. A behaviour changed elsewhere
    // (the template's timeout) is looked at again with the cutscene
    private void OnAssetChanged(IAsset asset)
    {
        if (asset is Assets.Code.BehaviourGraph)
        {
            Dispatcher.UIThread.Post(() =>
            {
                _bakeTimer.Stop();
                _bakeTimer.Start();
            }, DispatcherPriority.Background);
        }

        if (Preview == null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            Preview.Follow(asset);
            if (asset.URI == Data.PreviewInstance)
            {
                ShowFrame();
            }
        }, DispatcherPriority.Background);
    }

    private void OnObjectsRebuilt(PropertyNode rebuilt) => ShowFrame();

    private void OnSceneReady()
    {
        if (Preview == null)
        {
            return;
        }

        Preview.FindStage();
        _takenOver = CutsceneActors.TakenOverIn(Preview.Stage?.Chunk);
        RebuildLanes();
        Preview.MakeObjects();
    }

    // The queuing instance draws its object's first model slot in the game, which a queuing object made for its cutscenes keeps empty: TT Lab
    // draws an instance's first model it has, an actor's
    private IEnumerable<LabURI> QueuingInstanceIfUnseen()
    {
        if (Data.PreviewInstance == LabURI.Empty || QueuingDataNode?.GetValue() is not GameObjectData queuing || queuing.ModelSlots.FirstOrDefault()?.Ogi is { } first && first != LabURI.Empty)
        {
            return [];
        }

        return [Data.PreviewInstance];
    }

    /// <summary>
    /// The instance of the preview chunk the actor of the OGI takes over, none when it's a copy
    /// </summary>
    internal LabURI? TakenOverBy(LabURI ogi) => _takenOver.TryGetValue(ogi, out var instance) ? instance : null;

    // The cutscene baked again in the background of a copy of it, the newest bake shown
    private void Bake()
    {
        var version = ++_bakeVersion;
        var copy = new CutsceneData();
        copy.PopulateFrom(JsonConvert.SerializeObject(Data));
        var slots = QueuingDataNode?.GetValue() is GameObjectData queuing ? queuing.ModelSlots.Select(slot => slot.Ogi).ToList() : null;
        var project = TT_Lab.Project.ProjectContext.Current as TT_Lab.Project.Project;
        var number = project == null ? null : CutsceneNumbers.NumberOf(Cutscene);
        Task.Run(() =>
        {
            try
            {
                var bake = CutsceneBaker.BakeForPreview(copy, slots, _jointCache, number);
                // What the build refuses of it, the same list it would give
                var refusals = project == null ? (bake.Refusal == null ? [] : [bake.Refusal]) : CutsceneFiles.Refusals(project, Cutscene, copy, slots, slotsGiven: true);
                return (Bake: bake, Refusals: refusals);
            }
            catch (Exception exception)
            {
                Log.WriteLine($"{Cutscene.Name} couldn't be baked for its preview: {exception.Message}", Log.LogType.Warning);
                return ((CutscenePreviewBake Bake, IReadOnlyList<string> Refusals)?)null;
            }
        }).ContinueWith(task =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (version != _bakeVersion || task.Result is not { } result)
                {
                    return;
                }

                Playback = new CutscenePlayback(result.Bake);
                Refusals = result.Refusals;
                Refusal = result.Refusals.Count == 0 ? null : string.Join("; ", result.Refusals);
                // What the build warns of, read here: the queuing object's messages change on this thread
                Warning = CutsceneTemplate.TimeoutWarning(Cutscene, Data);
                Length = Playback.Frames;
                if (_showOnceBaked && Preview != null)
                {
                    _showOnceBaked = false;
                    Preview.Dragged = null;
                }

                ShowFrame();
            });
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// What's dragged stays where the drag left it until the cutscene with its keys is baked
    /// </summary>
    internal void ShowFrameOnceBaked() => _showOnceBaked = true;

    /// <summary>
    /// Shows the playhead's frame of what the build writes in the viewport
    /// </summary>
    internal void ShowFrame()
    {
        if (Playback == null || Preview == null || Viewport == null)
        {
            return;
        }

        var moment = Playback.At(Frame);
        Preview.Show(moment, Origin, LooksThroughCamera);
        Preview.HideTakenOver(Data.Actors.Select(actor => TakenOverBy(actor.Ogi)).OfType<LabURI>().Concat(QueuingInstanceIfUnseen()));
        if (LooksThroughCamera && moment.Camera is { } camera)
        {
            var world = CutsceneView.PlaceOf(Origin, camera.Position, camera.Turns);
            var (fieldOfView, frame) = CutsceneView.LensOf(camera.FieldOfView, Viewport.ViewportPixels);
            var size = Viewport.ViewportPixels;
            Viewport.LookThrough(CutsceneView.ViewOf(world), fieldOfView, new Avalonia.Rect(frame.x / size.x, frame.y / size.y, frame.z / size.x, frame.w / size.y));
        }
        else if (LooksThroughCamera)
        {
            Viewport.StopLookingThrough();
        }
    }

    private void OnViewportSelection(Interfaces.ViewportObject? selected)
    {
        Preview?.Highlight(selected?.UserData is Rendering.Objects.CutsceneCameraVisual);
        if (selected == null)
        {
            return;
        }

        // The camera is the shot playing at the playhead, once the viewport opened its own inspector of the shots
        if (selected.UserData is Rendering.Objects.CutsceneCameraVisual)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (Viewport?.SelectedObject == selected && ShotNodeAt(KeyFrame) is { } shot)
                {
                    Document.OpenInspector(shot);
                }
            });
        }
    }

    private static bool IsWithin(PropertyNode? node, PropertyNode? ancestor)
    {
        for (var each = node; each != null; each = each.Parent)
        {
            if (each == ancestor)
            {
                return true;
            }
        }

        return false;
    }

    // An actor of a model picked among the version's OGIs the cutscene's package can use
    private async Task PickActorAsync()
    {
        var candidates = AssetManager.Get().GetRelatedAssetsOf<Assets.Code.OGI>(Cutscene.Package).Select(ogi => ogi.URI).ToList();
        if (await CutsceneDialogues.PickAsset(typeof(Assets.Code.OGI), candidates) is { } picked)
        {
            AddActor(picked);
        }
    }

    // ---- Playback ----

    public void Play()
    {
        if (Data.Frames <= 0)
        {
            return;
        }

        if (Frame >= Data.Frames - 1)
        {
            Frame = 0;
        }

        _clock.Restart();
        _timer.Start();
        IsPlaying = true;
        Music.Play();
    }

    // Stopped on a whole frame, the one keys are put at: paused mid-frame, the viewport showed a pose between two frames and a gizmo's drag
    // keyed the frame it rounds to from there
    public void Pause()
    {
        _timer.Stop();
        _clock.Reset();
        IsPlaying = false;
        Music.Pause();
        Frame = KeyFrame;
    }

    public void Stop()
    {
        Pause();
        Frame = 0;
    }

    public void TogglePlay()
    {
        if (IsPlaying)
        {
            Pause();
        }
        else
        {
            Play();
        }
    }

    private void Advance()
    {
        var elapsed = _clock.Elapsed.TotalSeconds;
        _clock.Restart();
        Advance(elapsed);
    }

    // Plays on by the seconds since the last frame at 25 frames a second, back to the start at the end while looping
    internal void Advance(double seconds)
    {
        var frames = Math.Max(Data.Frames, 1);
        var frame = Frame + seconds * CutsceneData.FramesPerSecond;
        if (frame >= frames)
        {
            if (Loops)
            {
                Frame = frame % frames;
                Music.Restart();
                return;
            }

            Frame = frames - 1;
            Pause();
            return;
        }

        Frame = frame;
    }

    /// <summary>
    /// Moves the playhead, stopping on a whole frame
    /// </summary>
    public void Scrub(double frame)
    {
        Frame = Math.Clamp(Math.Round(frame), 0, Math.Max(Data.Frames - 1, 0));
    }

    public void StepFrame(int by) => Scrub(KeyFrame + by);

    public void ZoomToFit(double width)
    {
        PixelsPerFrame = Math.Clamp(width / Math.Max(Data.Frames + 10, 1), MinPixelsPerFrame, MaxPixelsPerFrame);
        FirstFrame = 0;
    }

    public void Zoom(double factor, double aroundFrame)
    {
        var pixels = Math.Clamp(PixelsPerFrame * factor, MinPixelsPerFrame, MaxPixelsPerFrame);
        var offset = (aroundFrame - FirstFrame) * PixelsPerFrame;
        PixelsPerFrame = pixels;
        FirstFrame = Math.Max(0, aroundFrame - offset / pixels);
    }

    // ---- The lanes ----

    private void RebuildLanes()
    {
        var data = Data;
        var lanes = new List<TimelineLane>();
        for (var actor = 0; actor < data.Actors.Count; actor++)
        {
            var each = data.Actors[actor];
            var takesOver = TakenOverBy(each.Ogi) != null;
            var name = string.IsNullOrEmpty(each.Name) ? $"Actor {actor}" : each.Name;
            lanes.Add(new TimelineLane(name, TimelineLaneKind.Actor, actor)
            {
                Note = takesOver ? "Takes over" : "Copy",
                Hint = takesOver
                    ? "The preview chunk has a character of this model: the cutscene takes it over (frozen, moved, given back where its track ends), the chunk's instance is hidden while it shows"
                    : "No character of the preview chunk has this model: the game makes a copy of it for the cutscene and leaves the level's own instances where they are, hide them from the script if they shouldn't show"
            });
            lanes.Add(KeyLane("Position", TimelineLaneKind.Position, actor, [("X", each.X), ("Y", each.Y), ("Z", each.Z)], 0));
            lanes.Add(KeyLane("Turn", TimelineLaneKind.Turn, actor, [("Turn X", each.TurnX), ("Turn Y", each.TurnY), ("Turn Z", each.TurnZ)], 0));
            lanes.Add(KeyLane("Visible", TimelineLaneKind.Visible, actor, [("Visible", each.Visible)], 1, steps: true));
            lanes.Add(new TimelineLane("Clips", TimelineLaneKind.Clips, actor) { Clips = ClipsOf(each) });
        }

        var shots = data.Camera.InOrder();
        var segments = shots.Select((entry, index) => new TimelineShot(data.Camera.Shots.IndexOf(entry.Shot), ShotName(entry.Shot), entry.Start,
            index + 1 < shots.Count ? shots[index + 1].Start : Math.Max(data.Frames, entry.Start + 1))).ToList();
        lanes.Add(new TimelineLane("Shots", TimelineLaneKind.Shots, -1) { Shots = segments });
        lanes.Add(CameraLane("Camera position", TimelineLaneKind.CameraPosition, segments, shot => [("X", shot.X, 0f), ("Y", shot.Y, 0f), ("Z", shot.Z, 0f)]));
        lanes.Add(CameraLane("Camera turn", TimelineLaneKind.CameraTurn, segments, shot => [("Turn X", shot.TurnX, 0f), ("Turn Y", shot.TurnY, 0f), ("Turn Z", shot.TurnZ, 0f)]));
        lanes.Add(CameraLane("Field of view", TimelineLaneKind.FieldOfView, segments, shot => [("Field of view", shot.FieldOfView, CutsceneData.DefaultFieldOfView)]));
        lanes.Add(new TimelineLane("Music", TimelineLaneKind.Music, -1) { Note = Music.LaneNote });
        Lanes = lanes;
        Length = Math.Max(Length, 0);
        this.RaisePropertyChanged(nameof(FrameText));
    }

    private string ShotName(CutsceneShot shot)
    {
        var index = Data.Camera.Shots.IndexOf(shot);
        return string.IsNullOrEmpty(shot.Name) ? $"Shot {index}" : shot.Name;
    }

    private static TimelineLane KeyLane(string name, TimelineLaneKind kind, int actor, IReadOnlyList<(string Name, CutsceneChannel Channel)> channels, float none, bool steps = false)
    {
        var keys = channels.SelectMany(channel => channel.Channel.Keys).GroupBy(key => key.Frame).OrderBy(group => group.Key)
            .Select(group => new TimelineKey(group.Key, -1, steps ? CutsceneInterpolation.Constant : group.Last().Interpolation)).ToList();
        var curves = channels.Select((channel, index) => new TimelineCurve(channel.Name, channels.Count == 1 ? SingleColor : AxisColors[index % AxisColors.Length],
            channel.Channel.Keys.Select(key => (key.Frame, key.Value)).ToList(), frame => channel.Channel.ValueAt(frame, none, steps), int.MinValue, int.MaxValue, -1)).ToList();
        return new TimelineLane(name, kind, actor) { Keys = keys, Curves = curves };
    }

    private TimelineLane CameraLane(string name, TimelineLaneKind kind, IReadOnlyList<TimelineShot> segments, Func<CutsceneShot, (string Name, CutsceneChannel Channel, float None)[]> channelsOf)
    {
        var keys = new List<TimelineKey>();
        var curves = new List<TimelineCurve>();
        foreach (var segment in segments)
        {
            var shot = Data.Camera.Shots[segment.Index];
            var channels = channelsOf(shot);
            keys.AddRange(channels.SelectMany(channel => channel.Channel.Keys).Where(key => key.Frame >= segment.Start && key.Frame < segment.End).GroupBy(key => key.Frame)
                .OrderBy(group => group.Key).Select(group => new TimelineKey(group.Key, segment.Index, group.Last().Interpolation)));
            curves.AddRange(channels.Select((channel, index) => new TimelineCurve(channel.Name, channels.Length == 1 ? SingleColor : AxisColors[index % AxisColors.Length],
                channel.Channel.Keys.Select(key => (key.Frame, key.Value)).ToList(), frame => channel.Channel.ValueAt(frame, channel.None), segment.Start, segment.End, segment.Index)));
        }

        return new TimelineLane(name, kind, -1) { Keys = keys, Curves = curves };
    }

    private IReadOnlyList<TimelineClip> ClipsOf(CutsceneActor actor)
    {
        var ogi = actor.Ogi != LabURI.Empty && AssetManager.Get().DoesAssetExist(actor.Ogi) ? AssetManager.Get().GetAssetData<OGIData>(actor.Ogi) : null;
        return actor.Clips.Select((clip, index) =>
        {
            var animation = clip.KeptAnimation() ?? ogi?.Animations.FirstOrDefault(candidate => candidate.ID == clip.Animation);
            var name = animation == null ? $"0x{clip.Animation:X} (missing)" : string.IsNullOrEmpty(animation.Name) ? $"0x{clip.Animation:X}" : animation.Name;
            return new TimelineClip(index, name, clip.Start, clip.Length, CutsceneEdits.CycleOf(animation, clip.TrimStart, clip.TrimEnd, clip.Kept != null), animation == null);
        }).ToList();
    }

    // ---- Nodes of the lanes ----

    internal PropertyNode? ActorNode(int actor) => ActorsNode.Children.ElementAtOrDefault(actor);

    internal PropertyNode? ShotNode(int shot) => ShotsNode.Children.ElementAtOrDefault(shot);

    /// <summary>
    /// The node of the shot playing at the frame
    /// </summary>
    internal PropertyNode? ShotNodeAt(int frame)
    {
        var shots = Data.Camera.InOrder();
        var playing = shots.LastOrDefault(entry => entry.Start <= frame).Shot ?? shots.FirstOrDefault().Shot;
        return playing == null ? null : ShotNode(Data.Camera.Shots.IndexOf(playing));
    }

    /// <summary>
    /// The channels of a lane: an actor's, or the shot's (the one playing at the frame without one)
    /// </summary>
    internal IReadOnlyList<PropertyNode> ChannelsOf(TimelineLane lane, int shot = -1, int frame = 0)
    {
        string[] names = lane.Kind switch
        {
            TimelineLaneKind.Position or TimelineLaneKind.CameraPosition => [nameof(CutsceneActor.X), nameof(CutsceneActor.Y), nameof(CutsceneActor.Z)],
            TimelineLaneKind.Turn or TimelineLaneKind.CameraTurn => [nameof(CutsceneActor.TurnX), nameof(CutsceneActor.TurnY), nameof(CutsceneActor.TurnZ)],
            TimelineLaneKind.Visible => [nameof(CutsceneActor.Visible)],
            TimelineLaneKind.FieldOfView => [nameof(CutsceneShot.FieldOfView)],
            _ => [],
        };
        var owner = lane.Actor >= 0 ? ActorNode(lane.Actor) : shot >= 0 ? ShotNode(shot) : ShotNodeAt(frame);
        return owner == null ? [] : names.Select(name => owner.FindChild($".{name}")).OfType<PropertyNode>().ToList();
    }

    /// <summary>
    /// The position and turn channels of an actor, or of the shot playing at the frame (none for the camera)
    /// </summary>
    internal PropertyNode[]? ChannelsOf(int? actor, int frame)
    {
        var owner = actor is { } index ? ActorNode(index) : ShotNodeAt(frame);
        if (owner == null)
        {
            return null;
        }

        return new[] { nameof(CutsceneActor.X), nameof(CutsceneActor.Y), nameof(CutsceneActor.Z), nameof(CutsceneActor.TurnX), nameof(CutsceneActor.TurnY), nameof(CutsceneActor.TurnZ) }
            .Select(name => owner.FindChild($".{name}")!).ToArray();
    }

    /// <summary>
    /// An actor's turns (the shot's playing at the frame for none) at the frame, in degrees
    /// </summary>
    internal vec3 TurnsAt(int? actor, int frame)
    {
        if (ChannelsOf(actor, frame) is not { } channels)
        {
            return vec3.Zero;
        }

        return new vec3(CutsceneEdits.ChannelOf(channels[3]).ValueAt(frame, 0), CutsceneEdits.ChannelOf(channels[4]).ValueAt(frame, 0), CutsceneEdits.ChannelOf(channels[5]).ValueAt(frame, 0));
    }

    /// <summary>
    /// Where an actor (the shot playing at the frame for none) is at the frame by its keys, in the world
    /// </summary>
    internal mat4 PlaceAt(int? actor, int frame)
    {
        if (ChannelsOf(actor, frame) is not { } channels)
        {
            return Origin;
        }

        var position = new vec3(CutsceneEdits.ChannelOf(channels[0]).ValueAt(frame, 0), CutsceneEdits.ChannelOf(channels[1]).ValueAt(frame, 0), CutsceneEdits.ChannelOf(channels[2]).ValueAt(frame, 0));
        var turns = TurnsAt(actor, frame);
        return CutsceneView.PlaceOf(Origin, position, new vec3(glm.Radians(turns.x), glm.Radians(turns.y), glm.Radians(turns.z)));
    }

    private bool Steps(TimelineLane lane) => lane.Kind == TimelineLaneKind.Visible;

    private float NoneOf(TimelineLane lane) => lane.Kind switch
    {
        TimelineLaneKind.Visible => 1,
        TimelineLaneKind.FieldOfView => CutsceneData.DefaultFieldOfView,
        _ => 0,
    };

    // ---- Selection ----

    private void InspectSelection(TimelineSelection? selection)
    {
        if (selection == null || selection.Lane < 0 || selection.Lane >= Lanes.Count)
        {
            return;
        }

        var lane = Lanes[selection.Lane];
        if (selection.Shot is { } shot && ShotNode(shot) is { } shotNode)
        {
            Document.OpenInspector(shotNode);
            return;
        }

        if (lane.Actor >= 0 && ActorNode(lane.Actor) is { } actorNode)
        {
            var focus = selection.Clip is { } clip ? actorNode.FindChild($".{nameof(CutsceneActor.Clips)}")?.Children.ElementAtOrDefault(clip)
                : selection.KeyFrame is { } frame ? ChannelsOf(lane).Select(channel => CutsceneEdits.KeyAt(channel, frame)).OfType<PropertyNode>().FirstOrDefault()
                : null;
            Document.OpenInspector(actorNode, focus);
            return;
        }

        if (selection.KeyFrame is { } keyFrame && ShotNode(selection.KeyShot) is { } keyShot)
        {
            Document.OpenInspector(keyShot, ChannelsOf(lane, selection.KeyShot).Select(channel => CutsceneEdits.KeyAt(channel, keyFrame)).OfType<PropertyNode>().FirstOrDefault());
        }
    }

    // ---- Edits ----

    /// <summary>
    /// Every edit of a drag one step of the history, apart from what came before it
    /// </summary>
    public void BeginDrag(string description)
    {
        _drag?.Dispose();
        Document.History.CloseStep();
        _drag = Document.History.BeginGroup(description);
        _draggedKeys.Clear();
        if (IsPlaying)
        {
            Pause();
        }
    }

    public void EndDrag()
    {
        // A key dropped on another of its channel takes its place
        foreach (var key in _draggedKeys.Where(key => key.Parent?.Parent != null).ToList())
        {
            if (key.GetValue() is CutsceneKey value && key.Parent!.Parent is { } channel)
            {
                CutsceneEdits.RemoveOthersAt(channel, value.Frame, _draggedKeys);
            }
        }

        _draggedKeys.Clear();
        _drag?.Dispose();
        _drag = null;
        Document.History.CloseStep();
    }

    /// <summary>
    /// The lane's keys of a frame (the shot's of a camera lane) moved to another frame, within the cutscene
    /// </summary>
    public int MoveKeys(int laneIndex, int from, int shot, int to)
    {
        if (laneIndex < 0 || laneIndex >= Lanes.Count)
        {
            return from;
        }

        to = Math.Clamp(to, 0, Math.Max(Data.Frames - 1, 0));
        var lane = Lanes[laneIndex];
        foreach (var channel in ChannelsOf(lane, shot, from))
        {
            var key = _draggedKeys.FirstOrDefault(dragged => dragged.Parent?.Parent == channel) ?? CutsceneEdits.KeyAt(channel, from);
            if (key == null)
            {
                continue;
            }

            if (!_draggedKeys.Contains(key))
            {
                _draggedKeys.Add(key);
            }

            CutsceneEdits.SetFrame(key, to);
        }

        Selection = new TimelineSelection(laneIndex, to, shot);
        return to;
    }

    /// <summary>
    /// A channel's key of a frame dragged up and down in the curve view
    /// </summary>
    public void SetKeyValue(int laneIndex, int curve, int frame, int shot, float value)
    {
        if (laneIndex < 0 || laneIndex >= Lanes.Count)
        {
            return;
        }

        var lane = Lanes[laneIndex];
        var channels = ChannelsOf(lane, shot, frame);
        if (curve < 0 || curve >= channels.Count || CutsceneEdits.KeyAt(channels[curve], frame) is not { } key)
        {
            return;
        }

        CutsceneEdits.SetValue(key, lane.Kind == TimelineLaneKind.Visible ? (value > 0.5f ? 1 : 0) : value);
    }

    /// <summary>
    /// A key at the frame on every channel of the lane, of the value it has there: the selected lane at the playhead by default
    /// </summary>
    public void AddKey(int? laneIndex = null, int? frame = null)
    {
        var index = laneIndex ?? Selection?.Lane ?? -1;
        if (index < 0 || index >= Lanes.Count || !Lanes[index].HasKeys)
        {
            return;
        }

        var lane = Lanes[index];
        var at = Math.Clamp(frame ?? KeyFrame, 0, Math.Max(Data.Frames - 1, 0));
        var shot = lane.Actor < 0 ? Data.Camera.Shots.IndexOf(Data.Camera.InOrder().LastOrDefault(entry => entry.Start <= at).Shot ?? Data.Camera.Shots.FirstOrDefault()!) : -1;
        Document.History.CloseStep();
        using (Document.History.BeginGroup($"Keyed {lane.Name} at frame {at}"))
        {
            foreach (var channel in ChannelsOf(lane, shot, at))
            {
                CutsceneEdits.SetKey(channel, at, CutsceneEdits.ChannelOf(channel).ValueAt(at, NoneOf(lane), Steps(lane)), Steps(lane));
            }
        }

        Document.History.CloseStep();
        Selection = new TimelineSelection(index, at, shot);
    }

    /// <summary>
    /// The selected key, clip or shot taken out
    /// </summary>
    public void DeleteSelection()
    {
        if (Selection is not { } selection || selection.Lane < 0 || selection.Lane >= Lanes.Count)
        {
            return;
        }

        var lane = Lanes[selection.Lane];
        Document.History.CloseStep();
        if (selection.KeyFrame is { } frame)
        {
            using (Document.History.BeginGroup($"Deleted the {lane.Name} key at frame {frame}"))
            {
                foreach (var channel in ChannelsOf(lane, selection.KeyShot, frame))
                {
                    CutsceneEdits.RemoveKey(channel, frame);
                }
            }
        }
        else if (selection.Clip is { } clip && ActorNode(lane.Actor)?.FindChild($".{nameof(CutsceneActor.Clips)}") is { } clips && clips.Children.ElementAtOrDefault(clip) is { } clipNode)
        {
            using (Document.History.BeginGroup("Deleted a clip"))
            {
                clips.RemoveElement(clipNode);
            }
        }
        else if (selection.Shot is { } shot && ShotNode(shot) is { } shotNode && Data.Camera.Shots.Count > 1)
        {
            using (Document.History.BeginGroup($"Deleted {ShotName(Data.Camera.Shots[shot])}"))
            {
                ShotsNode.RemoveElement(shotNode);
            }
        }
        else if (lane.Kind == TimelineLaneKind.Actor && ActorNode(lane.Actor) is { } actorNode)
        {
            using (Document.History.BeginGroup($"Deleted {lane.Name}"))
            {
                ActorsNode.RemoveElement(actorNode);
            }
        }

        Document.History.CloseStep();
        Selection = null;
    }

    /// <summary>
    /// The selected key's channels go from it to the next key that way
    /// </summary>
    public void SetInterpolation(CutsceneInterpolation interpolation)
    {
        if (Selection is not { KeyFrame: { } frame } selection || selection.Lane >= Lanes.Count)
        {
            return;
        }

        var lane = Lanes[selection.Lane];
        if (lane.Kind == TimelineLaneKind.Visible)
        {
            return;
        }

        Document.History.CloseStep();
        using (Document.History.BeginGroup($"Made the {lane.Name} key at frame {frame} {interpolation.ToString().ToLowerInvariant()}"))
        {
            foreach (var channel in ChannelsOf(lane, selection.KeyShot, frame))
            {
                CutsceneEdits.SetInterpolation(channel, frame, interpolation);
            }
        }

        Document.History.CloseStep();
        RebuildLanes();
    }

    public void MoveClip(int actor, int clip, int start)
    {
        if (ClipNode(actor, clip) is { } node)
        {
            CutsceneEdits.SetInt(node, nameof(CutsceneClip.Start), Math.Clamp(start, 0, Math.Max(Data.Frames - 1, 0)));
        }
    }

    /// <summary>
    /// The clip's start dragged: what it leaves out of its animation's start goes with it, its end stays
    /// </summary>
    public void TrimClipStart(int actor, int clip, int start, int originalStart, int originalLength, int originalTrim)
    {
        if (ClipNode(actor, clip) is not { } node || node.GetValue() is not CutsceneClip value)
        {
            return;
        }

        var animation = AnimationOf(actor, value);
        var fps = CutsceneEdits.FramesPerSecondOf(animation, value.Kept != null);
        var end = originalStart + originalLength;
        start = Math.Clamp(start, Math.Max(0, originalStart - (int)Math.Floor(originalTrim * (double)CutsceneData.FramesPerSecond / fps)), end - 1);
        var trim = Math.Max(0, originalTrim + (int)Math.Round((start - originalStart) * (double)fps / CutsceneData.FramesPerSecond));
        var total = animation?.TotalFrames ?? 1;
        trim = Math.Min(trim, Math.Max(total - 1 - Math.Max(value.TrimEnd, 0), 0));
        CutsceneEdits.SetInt(node, nameof(CutsceneClip.Start), start);
        CutsceneEdits.SetInt(node, nameof(CutsceneClip.Length), end - start);
        CutsceneEdits.SetInt(node, nameof(CutsceneClip.TrimStart), trim);
    }

    /// <summary>
    /// The clip's end dragged: shorter cuts its animation short, past a cycle of it it loops
    /// </summary>
    public void SetClipLength(int actor, int clip, int length)
    {
        if (ClipNode(actor, clip) is { } node)
        {
            CutsceneEdits.SetInt(node, nameof(CutsceneClip.Length), Math.Max(1, length));
        }
    }

    private PropertyNode? ClipNode(int actor, int clip) => ActorNode(actor)?.FindChild($".{nameof(CutsceneActor.Clips)}")?.Children.ElementAtOrDefault(clip);

    internal AnimationData? AnimationOf(int actor, CutsceneClip clip)
    {
        var ogi = Data.Actors.ElementAtOrDefault(actor)?.Ogi;
        if (ogi == null || ogi == LabURI.Empty || !AssetManager.Get().DoesAssetExist(ogi))
        {
            return clip.KeptAnimation();
        }

        return clip.KeptAnimation() ?? AssetManager.Get().GetAssetData<OGIData>(ogi).Animations.FirstOrDefault(candidate => candidate.ID == clip.Animation);
    }

    /// <summary>
    /// The animations of the actor's OGI a clip can play
    /// </summary>
    internal IReadOnlyList<AnimationData> AnimationsOf(int actor)
    {
        var ogi = Data.Actors.ElementAtOrDefault(actor)?.Ogi;
        return ogi == null || ogi == LabURI.Empty || !AssetManager.Get().DoesAssetExist(ogi) ? [] : AssetManager.Get().GetAssetData<OGIData>(ogi).Animations;
    }

    /// <summary>
    /// A clip of the animation at the playhead on the actor's lane
    /// </summary>
    public void AddClip(int actor, AnimationData animation)
    {
        if (ActorNode(actor)?.FindChild($".{nameof(CutsceneActor.Clips)}") is not { } clips)
        {
            return;
        }

        Document.History.CloseStep();
        using (Document.History.BeginGroup($"Added a clip of {animation.Name}"))
        {
            clips.InsertElement(clips.Children.Count, CutsceneEdits.NewClip(animation, KeyFrame, Data.Frames));
        }

        Document.History.CloseStep();
    }

    /// <summary>
    /// The shot's cut moved to another frame, past the cut before it and before the one after it
    /// </summary>
    public void MoveCut(int shot, int start)
    {
        if (ShotNode(shot) is { } node)
        {
            CutsceneEdits.SetInt(node, nameof(CutsceneShot.Start), Math.Clamp(start, 1, Math.Max(Data.Frames - 1, 1)));
        }
    }

    /// <summary>
    /// The cutscene's length dragged at the ruler's end
    /// </summary>
    public void SetLength(int frames)
    {
        CutsceneEdits.SetInt(DataNode, nameof(CutsceneData.Frames), Math.Clamp(frames, 1, CutsceneData.MostFrames - 1));
    }

    /// <summary>
    /// A shot cut to at the playhead, keyed where the camera is there, the playhead moved to it: at the frame nearest the playhead the build
    /// takes a cut at (within the cutscene past its first frame, a frame of its own <see cref="CutsceneBaker.LeastFramesBetweenCuts"/> from
    /// every other cut), the first shot from the start. Why it can't be cut to anywhere otherwise, nothing added
    /// </summary>
    public string? AddShot()
    {
        var frames = Data.Frames;
        var shots = Data.Camera.InOrder();
        int at;
        if (shots.Count == 0)
        {
            at = 0;
        }
        else if (CutFrameNear(KeyFrame) is { } free)
        {
            at = free;
        }
        else
        {
            return frames < 2
                ? $"{Cutscene.Name} is {frames} frame long: a shot after the first one cuts to it past its first frame"
                : $"Every frame of {Cutscene.Name} past its first is less than {CutsceneBaker.LeastFramesBetweenCuts} frames from another cut: make it longer or move a cut";
        }

        var camera = Playback?.At(at).Camera;
        var name = $"Shot {Data.Camera.Shots.Count + 1}";
        if (IsPlaying)
        {
            Pause();
        }

        Document.History.CloseStep();
        using (Document.History.BeginGroup($"Cut to {name} at frame {at}"))
        {
            ShotsNode.InsertElement(ShotsNode.Children.Count, CutsceneEdits.NewShot(name, at, camera));
        }

        Document.History.CloseStep();
        Scrub(at);
        return null;
    }

    // The frame nearest the one given that a new cut can go at: past the first frame (the first shot plays from it), apart from the first shot's
    // own frame and the cuts' by the least frames the game takes between two
    private int? CutFrameNear(int frame)
    {
        var shots = Data.Camera.InOrder();
        var first = shots[0].Shot.Start;
        var cuts = shots.Skip(1).Select(shot => shot.Start).ToList();
        bool Takes(int candidate) => candidate >= 1 && candidate < Data.Frames && candidate != first &&
                                     cuts.All(cut => Math.Abs(candidate - cut) >= CutsceneBaker.LeastFramesBetweenCuts);
        for (var distance = 0; distance < Data.Frames; distance++)
        {
            if (Takes(frame - distance))
            {
                return frame - distance;
            }

            if (Takes(frame + distance))
            {
                return frame + distance;
            }
        }

        return null;
    }

    /// <summary>
    /// An actor of the OGI, the queuing object given the OGI in a model slot in the same step (an empty slot 0 kept for itself)
    /// </summary>
    public void AddActor(LabURI ogi)
    {
        if (ogi == LabURI.Empty || !AssetManager.Get().DoesAssetExist(ogi))
        {
            return;
        }

        var asset = AssetManager.Get().GetAsset(ogi);
        // An idle to start from where the model has one
        var animations = asset.GetData<OGIData>().Animations;
        var animation = animations.FirstOrDefault(each => each.Name?.Contains("Idle", StringComparison.OrdinalIgnoreCase) == true) ?? animations.FirstOrDefault();
        Document.History.CloseStep();
        using (Document.History.BeginGroup($"Added the actor {asset.Alias}"))
        {
            var slot = CutsceneEdits.SlotFor(QueuingDataNode, ogi);
            ActorsNode.InsertElement(ActorsNode.Children.Count, CutsceneEdits.NewActor(asset.Alias, ogi, slot, Data.Frames, animation));
        }

        Document.History.CloseStep();
    }

    /// <summary>
    /// Keys the shot at the playhead where the viewport's camera is: its place and turn in the queuing instance's space
    /// </summary>
    public void KeyFromView()
    {
        if (Viewport?.FlyingCamera is not { } view || ChannelsOf(null, KeyFrame) is not { } channels)
        {
            return;
        }

        var (position, turns) = CutsceneView.ValuesOf(Origin, CutsceneView.GameCameraOf(view), TurnsAt(null, KeyFrame));
        Document.History.CloseStep();
        using (Document.History.BeginGroup($"Keyed the camera from the view at frame {KeyFrame}"))
        {
            CutsceneEdits.SetKey(channels[0], KeyFrame, position.x);
            CutsceneEdits.SetKey(channels[1], KeyFrame, position.y);
            CutsceneEdits.SetKey(channels[2], KeyFrame, position.z);
            CutsceneEdits.SetKey(channels[3], KeyFrame, turns.x);
            CutsceneEdits.SetKey(channels[4], KeyFrame, turns.y);
            CutsceneEdits.SetKey(channels[5], KeyFrame, turns.z);
        }

        Document.History.CloseStep();
    }

    public void Dispose()
    {
        // Not playing any more: a music track still being read would start playing once it's read
        _timer.Stop();
        IsPlaying = false;
        _bakeTimer.Stop();
        // A bake still running isn't shown any more: its project can be closed by the time it's done
        _bakeVersion++;
        Music.Dispose();
        Viewport?.StopLookingThrough();
        _disposables.Dispose();
    }
}
