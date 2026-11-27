using System;
using System.Collections.Generic;
using System.Linq;
using GlmSharp;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Assets;
using TT_Lab.Rendering.Objects;
using TT_Lab.Rendering.Providers;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.ViewModels.Editors.Cutscenes;

/// <summary>
/// What the cutscene's viewport shows of it at the playhead: every actor posed where its track puts it (an object of the editor's, its OGI
/// posed the way the game plays the part's joints), the characters the actors take over hidden, and the camera's frustum. The gizmo's drags
/// of an actor or the camera key them at the playhead (<see cref="KeyTarget"/>)
/// </summary>
internal sealed class CutscenePreview
{
    private readonly CutsceneEditorViewModel _editor;
    private readonly ViewportViewModel _viewport;
    private readonly List<ActorObject> _actors = [];
    private ViewportObject? _camera;
    private CutsceneCameraVisual? _cameraVisual;
    private bool _isMaking;
    private bool _needsMakingAgain;
    private readonly HashSet<LabURI> _hidden = [];

    // An actor's object, the OGI it's of and where it was shown last
    private sealed class ActorObject(int actor, LabURI ogi, ViewportObject viewportObject, OGI? render)
    {
        public int Actor { get; } = actor;
        public LabURI Ogi { get; } = ogi;
        public ViewportObject Object { get; } = viewportObject;
        public OGI? Render { get; } = render;
        public mat4 Shown { get; set; } = mat4.Identity;
    }

    public CutscenePreview(CutsceneEditorViewModel editor, ViewportViewModel viewport)
    {
        _editor = editor;
        _viewport = viewport;
    }

    /// <summary>
    /// The stage the viewport's provider made, none until the scene is built
    /// </summary>
    public CutsceneStage? Stage { get; private set; }

    /// <summary>
    /// The scene got built (again): the stage its provider made is the one shown
    /// </summary>
    public void FindStage()
    {
        Stage = _viewport.GetViewportObjects().Select(viewportObject => viewportObject.UserData).OfType<CutsceneStage>().FirstOrDefault();
        _hidden.Clear();
    }

    /// <summary>
    /// The transform target being dragged, whose object the playhead doesn't move meanwhile
    /// </summary>
    internal KeyTarget? Dragged { get; set; }

    internal mat4 CameraShown { get; private set; } = mat4.Identity;

    /// <summary>
    /// The actors' and the camera's objects made again for the cutscene's actors as they are
    /// </summary>
    public void MakeObjects()
    {
        if (_isMaking)
        {
            _needsMakingAgain = true;
            return;
        }

        _isMaking = true;
        var old = _actors.Select(actor => actor.Object).Concat(_camera == null ? [] : [_camera]).ToList();
        _actors.Clear();
        _camera = null;
        _cameraVisual = null;
        _viewport.RemoveKeptObjects(old);
        var data = _editor.Data;
        var actorsNode = _editor.ActorsNode;
        var wanted = data.Actors.Select((actor, index) => (Index: index, actor.Ogi, actor.Name, Node: actorsNode.Children.ElementAtOrDefault(index))).ToList();
        var shotsNode = _editor.ShotsNode;
        _viewport.AddKeptObjects(context =>
        {
            var objects = new List<ViewportObject>();
            foreach (var (index, ogi, name, node) in wanted)
            {
                if (node == null)
                {
                    continue;
                }

                var visual = ObjectInstanceDataObjects.CreateVisual(context.RenderContext, IsModel(ogi) ? ogi : LabURI.Empty, $"CUTSCENE_ACTOR_{index}");
                objects.Add(new ViewportObject(visual, $"CUTSCENE_ACTOR_{index}", node, new ActorUserData(index, ogi, visual.Children.OfType<OGI>().FirstOrDefault()))
                {
                    IsKeptByItsEditor = true,
                    InspectorRoot = node,
                    Category = ViewportObjectCategory.Instances,
                    StepName = string.IsNullOrEmpty(name) ? $"actor {index}" : name,
                    TransformTarget = new KeyTarget(_editor, this, index),
                });
            }

            var cameraVisual = new CutsceneCameraVisual(context.RenderContext, "CUTSCENE_CAMERA");
            var camera = new EditableObject(context.RenderContext, cameraVisual, "CUTSCENE_CAMERA", new vec3(-0.3f, -0.3f, -0.6f), new vec3(0.6f, 0.6f, 0.9f));
            camera.Init();
            objects.Add(new ViewportObject(camera, "CUTSCENE_CAMERA", shotsNode, cameraVisual)
            {
                IsKeptByItsEditor = true,
                InspectorRoot = shotsNode,
                Category = ViewportObjectCategory.Cameras,
                StepName = "the camera",
                TransformTarget = new KeyTarget(_editor, this, null),
            });
            return objects;
        }, made =>
        {
            _isMaking = false;
            foreach (var viewportObject in made)
            {
                if (viewportObject.UserData is ActorUserData actor)
                {
                    _actors.Add(new ActorObject(actor.Index, actor.Ogi, viewportObject, actor.Render));
                }
                else if (viewportObject.UserData is CutsceneCameraVisual visual)
                {
                    _camera = viewportObject;
                    _cameraVisual = visual;
                }
            }

            if (_needsMakingAgain)
            {
                _needsMakingAgain = false;
                MakeObjects();
                return;
            }

            _editor.ShowFrame();
        });
    }

    private sealed record ActorUserData(int Index, LabURI Ogi, OGI? Render);

    private static bool IsModel(LabURI ogi) => ogi != LabURI.Empty && AssetManager.Get().DoesAssetExist(ogi) && AssetManager.Get().GetAsset(ogi) is Assets.Code.OGI;

    /// <summary>
    /// Whether the objects are of the actors as they are, else they're made again
    /// </summary>
    public bool IsOf(CutsceneData data)
    {
        return !_isMaking && _actors.Count == data.Actors.Count && _actors.All(actor => actor.Actor < data.Actors.Count && data.Actors[actor.Actor].Ogi == actor.Ogi);
    }

    /// <summary>
    /// Shows the moment: actors where the tracks put them in the queuing instance's space, posed, shown or hidden; the camera where its shot is
    /// </summary>
    public void Show(CutsceneMoment moment, mat4 origin, bool hidesCamera)
    {
        var context = _viewport.GetRenderContext();
        var shown = new HashSet<int>();
        foreach (var actorMoment in moment.Actors)
        {
            var actor = _actors.FirstOrDefault(each => each.Actor == actorMoment.Actor);
            if (actor == null)
            {
                continue;
            }

            shown.Add(actor.Actor);
            var world = CutsceneView.PlaceOf(origin, actorMoment.Position, actorMoment.Turns);
            actor.Shown = world;
            if (Dragged?.Actor != actor.Actor)
            {
                actor.Object.Render.SetLocalTransform(world);
            }

            actor.Object.Render.IsVisible = actorMoment.Visible;
            if (actor.Render == null || context == null || !AssetManager.Get().DoesAssetExist(actor.Ogi))
            {
                continue;
            }

            var pose = CutscenePlayback.PoseOf(actorMoment, AssetManager.Get().GetAssetData<OGIData>(actor.Ogi));
            var render = actor.Render;
            context.QueueRenderAction(() =>
            {
                render.ResetPose();
                foreach (var joint in pose.Joints)
                {
                    render.SetInheritScaleForJoint(joint.Index, joint.InheritScale);
                    render.ApplyTransformToJoint(joint.Index, joint.Translation, joint.Scale, joint.Rotation);
                }

                if (pose.Weights != null)
                {
                    render.ApplyWeightsToBlendSkin(pose.Weights);
                }
            });
        }

        // Actors the bake left out (an OGI the game can't play) stand at the instance at rest
        foreach (var actor in _actors.Where(actor => !shown.Contains(actor.Actor)))
        {
            actor.Shown = origin;
            if (Dragged?.Actor != actor.Actor)
            {
                actor.Object.Render.SetLocalTransform(origin);
            }
        }

        if (_camera == null)
        {
            return;
        }

        if (moment.Camera is { } camera)
        {
            var world = CutsceneView.PlaceOf(origin, camera.Position, camera.Turns);
            CameraShown = world;
            if (Dragged is not { Actor: null })
            {
                _camera.Render.SetLocalTransform(world);
            }

            _cameraVisual!.FieldOfView = camera.FieldOfView;
            _camera.Render.IsVisible = !hidesCamera;
        }
        else
        {
            _camera.Render.IsVisible = false;
        }
    }

    public void Highlight(bool cameraSelected)
    {
        if (_cameraVisual != null)
        {
            _cameraVisual.IsHighlighted = cameraSelected;
        }
    }

    internal mat4 ShownOf(int actor) => _actors.FirstOrDefault(each => each.Actor == actor)?.Shown ?? mat4.Identity;

    /// <summary>
    /// The chunk's instances the actors take over hidden while the cutscene shows, the others shown again; moved in the chunk's own scene, an
    /// instance goes where it is now
    /// </summary>
    public void HideTakenOver(IEnumerable<LabURI> instances)
    {
        var stage = Stage;
        if (stage == null)
        {
            return;
        }

        var hide = instances.ToHashSet();
        foreach (var (uri, objects) in stage.Instances)
        {
            var hidden = hide.Contains(uri);
            if (hidden == _hidden.Contains(uri))
            {
                continue;
            }

            foreach (var viewportObject in objects)
            {
                viewportObject.Render.IsVisible = !hidden;
            }

            if (hidden)
            {
                _hidden.Add(uri);
            }
            else
            {
                _hidden.Remove(uri);
            }
        }
    }

    /// <summary>
    /// An instance of the chunk moved in its own scene goes where it is now
    /// </summary>
    public void Follow(IAsset instance)
    {
        if (Stage is not { } stage || !stage.Instances.TryGetValue(instance.URI, out var objects) || instance.GetData<AssetData.Instance.ObjectInstanceData>() is not { } data)
        {
            return;
        }

        foreach (var viewportObject in objects)
        {
            viewportObject.Render.SetPosition(new vec3(data.Position.X, data.Position.Y, data.Position.Z));
            viewportObject.Render.SetRotation(new quat(new vec3(glm.Radians(data.Rotation.X), glm.Radians(data.Rotation.Y), glm.Radians(data.Rotation.Z))));
        }
    }

    /// <summary>
    /// Keys a gizmo's drag of an actor (none for the camera) at the playhead: its place and turn where the drag has got to, in the queuing
    /// instance's space, each turn nearest the one it had. The drag is one step of the history (the viewport's), given up on the keys it put
    /// in go
    /// </summary>
    internal sealed class KeyTarget(CutsceneEditorViewModel editor, CutscenePreview preview, int? actor) : IViewportTransformTarget
    {
        private mat4 _start;
        private bool _dragging;
        private int _frame;
        private vec3 _startPosition;
        private vec3 _startTurns;
        private bool _moved;
        private bool _turned;
        private readonly List<(PropertyNode Channel, PropertyNode Key)> _made = [];

        public int? Actor => actor;

        public void Preview(mat4 transform)
        {
            if (!_dragging)
            {
                _dragging = true;
                _moved = false;
                _turned = false;
                _made.Clear();
                preview.Dragged = this;
                _start = actor is { } index ? preview.ShownOf(index) : preview.CameraShown;
                _frame = editor.KeyFrame;
                (_startPosition, _startTurns) = CutsceneView.ValuesOf(editor.Origin, _start, editor.TurnsAt(actor, _frame));
            }

            var world = transform * _start;
            var (position, turns) = CutsceneView.ValuesOf(editor.Origin, world, _startTurns);
            var channels = editor.ChannelsOf(actor, _frame);
            if (channels == null)
            {
                return;
            }

            // Once keyed the drag keys them to the end, back where they were when it's given up on
            _moved |= (position - _startPosition).Length > 1e-5f;
            _turned |= (turns - _startTurns).Length > 1e-4f;
            if (_moved)
            {
                Key(channels[0], position.x);
                Key(channels[1], position.y);
                Key(channels[2], position.z);
            }

            if (_turned)
            {
                Key(channels[3], turns.x);
                Key(channels[4], turns.y);
                Key(channels[5], turns.z);
            }
        }

        private void Key(PropertyNode channel, float value)
        {
            var had = CutsceneEdits.KeyAt(channel, _frame);
            var key = CutsceneEdits.SetKey(channel, _frame, value);
            if (had == null)
            {
                _made.Add((channel, key));
            }
        }

        public void Commit()
        {
            End();
        }

        public void Cancel()
        {
            foreach (var (channel, key) in _made)
            {
                CutsceneEdits.KeysOf(channel).RemoveElement(key);
            }

            End();
        }

        // The object stays where the drag left it until the cutscene is baked again with its keys
        private void End()
        {
            _dragging = false;
            _made.Clear();
            editor.ShowFrameOnceBaked();
        }
    }
}
