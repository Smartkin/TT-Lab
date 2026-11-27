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
    // The chunk's objects the preview hid, shown again once their instance isn't taken over
    private readonly HashSet<ViewportObject> _hidden = new(ReferenceEqualityComparer.Instance);

    // An actor's object and the OGI it's of
    private sealed class ActorObject(int actor, LabURI ogi, ViewportObject viewportObject, OGI? render)
    {
        public int Actor { get; } = actor;
        public LabURI Ogi { get; } = ogi;
        public ViewportObject Object { get; } = viewportObject;
        public OGI? Render { get; } = render;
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
    /// Shows the moment: actors where the tracks put them in the queuing instance's space, posed, shown or hidden; the camera where its shot is.
    /// All of it on the UI thread, which hands transforms, bones and blend weights to the render thread through its context's queue
    /// (<c>Renderable.QueueRenderTransform</c>): posing on the render thread read the model's transform while the UI thread moved it
    /// </summary>
    public void Show(CutsceneMoment moment, mat4 origin, bool hidesCamera)
    {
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
            if (Dragged?.Actor != actor.Actor)
            {
                actor.Object.Render.SetLocalTransform(world);
            }

            actor.Object.Render.IsVisible = actorMoment.Visible;
            if (actor.Render == null || !AssetManager.Get().DoesAssetExist(actor.Ogi))
            {
                continue;
            }

            var pose = CutscenePlayback.PoseOf(actorMoment, AssetManager.Get().GetAssetData<OGIData>(actor.Ogi));
            var render = actor.Render;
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
        }

        // Actors the bake left out (an OGI the game can't play) stand at the instance at rest
        foreach (var actor in _actors.Where(actor => !shown.Contains(actor.Actor)))
        {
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

    /// <summary>
    /// The chunk's instances the actors take over hidden while the cutscene shows, the others shown again. The objects the viewport has now: a
    /// chunk's object made again (Blender writing its model, its object's model changing) came back shown when they were the ones the stage
    /// was built with
    /// </summary>
    public void HideTakenOver(IEnumerable<LabURI> instances) => HideTakenOver(instances, _viewport.GetViewportObjects());

    internal void HideTakenOver(IEnumerable<LabURI> instances, IEnumerable<ViewportObject> objects)
    {
        var hide = instances.ToHashSet();
        var current = new HashSet<ViewportObject>(ReferenceEqualityComparer.Instance);
        foreach (var (uri, viewportObject) in ChunkInstanceObjects(objects))
        {
            current.Add(viewportObject);
            var hidden = hide.Contains(uri);
            if (hidden == _hidden.Contains(viewportObject))
            {
                continue;
            }

            viewportObject.Render.IsVisible = !hidden;
            if (hidden)
            {
                _hidden.Add(viewportObject);
            }
            else
            {
                _hidden.Remove(viewportObject);
            }
        }

        _hidden.IntersectWith(current);
    }

    // The viewport's objects of the chunk's object instances, by their instances: not the editor's own (the actors, the camera)
    private static IEnumerable<(LabURI Instance, ViewportObject Object)> ChunkInstanceObjects(IEnumerable<ViewportObject> objects)
    {
        foreach (var viewportObject in objects)
        {
            if (!viewportObject.IsKeptByItsEditor && viewportObject.Property.Find("[data]")?.GetValue() is Assets.Instance.ObjectInstance instance)
            {
                yield return (instance.URI, viewportObject);
            }
        }
    }

    /// <summary>
    /// An instance of the chunk moved in its own scene goes where it is now
    /// </summary>
    public void Follow(IAsset instance)
    {
        if (Stage == null || instance is not Assets.Instance.ObjectInstance || instance.GetData<AssetData.Instance.ObjectInstanceData>() is not { } data)
        {
            return;
        }

        foreach (var viewportObject in ChunkInstanceObjects(_viewport.GetViewportObjects()).Where(entry => entry.Instance == instance.URI).Select(entry => entry.Object))
        {
            viewportObject.Render.SetPosition(new vec3(data.Position.X, data.Position.Y, data.Position.Z));
            viewportObject.Render.SetRotation(new quat(new vec3(glm.Radians(data.Rotation.X), glm.Radians(data.Rotation.Y), glm.Radians(data.Rotation.Z))));
        }
    }

    /// <summary>
    /// Keys a gizmo's drag of an actor (none for the camera) at the playhead's whole frame once it's let go of: its place and turn there moved
    /// as far as the drag went, in the queuing instance's space, each turn nearest the one it had. The keys go into the drag's step of the
    /// history (the viewport's); given up on (Escape) nothing is keyed, so no step is left and the keys there keep their values. It keyed as
    /// it went, from the pose shown (between two frames after a pause mid-playback), and Escape only took out the keys it had put in
    /// </summary>
    internal sealed class KeyTarget(CutsceneEditorViewModel editor, CutscenePreview preview, int? actor) : IViewportTransformTarget
    {
        private bool _dragging;
        private int _frame;
        private mat4 _start;
        private mat4 _transform = mat4.Identity;

        public int? Actor => actor;

        public void Preview(mat4 transform)
        {
            if (!_dragging)
            {
                _dragging = true;
                preview.Dragged = this;
                if (editor.IsPlaying)
                {
                    editor.Pause();
                }

                _frame = editor.KeyFrame;
                _start = editor.PlaceAt(actor, _frame);
            }

            // The gizmo moves the object itself meanwhile
            _transform = transform;
        }

        public void Commit()
        {
            if (!_dragging)
            {
                return;
            }

            var transform = _transform;
            End();
            if (editor.ChannelsOf(actor, _frame) is not { } channels)
            {
                return;
            }

            var startTurns = editor.TurnsAt(actor, _frame);
            var (startPosition, _) = CutsceneView.ValuesOf(editor.Origin, _start, startTurns);
            var (position, turns) = CutsceneView.ValuesOf(editor.Origin, transform * _start, startTurns);
            var moved = (position - startPosition).Length > 1e-5f;
            if (moved)
            {
                CutsceneEdits.SetKey(channels[0], _frame, position.x);
                CutsceneEdits.SetKey(channels[1], _frame, position.y);
                CutsceneEdits.SetKey(channels[2], _frame, position.z);
            }

            var turned = (turns - startTurns).Length > 1e-4f;
            if (turned)
            {
                CutsceneEdits.SetKey(channels[3], _frame, turns.x);
                CutsceneEdits.SetKey(channels[4], _frame, turns.y);
                CutsceneEdits.SetKey(channels[5], _frame, turns.z);
            }

            if (!moved && !turned)
            {
                preview.Dragged = null;
                editor.ShowFrame();
                return;
            }

            // The object stays where the drag left it until the cutscene is baked again with its keys
            editor.ShowFrameOnceBaked();
        }

        public void Cancel()
        {
            if (!_dragging)
            {
                return;
            }

            End();
            preview.Dragged = null;
            editor.ShowFrame();
        }

        private void End()
        {
            _dragging = false;
            _transform = mat4.Identity;
        }
    }
}
